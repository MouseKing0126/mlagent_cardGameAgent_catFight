using System;
using System.IO;
using Unity.InferenceEngine;
using Unity.MLAgents;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Demonstrations;
using Unity.MLAgents.Policies;
using Unity.MLAgents.Sensors;
using UnityEngine;

/// <summary>
/// ML-Agents 适配层：只负责观察、动作、奖励与教师策略，不复制战斗规则。
/// 不挂 DecisionRequester，所有玩家决策点都手动 RequestDecision。
/// </summary>
[RequireComponent(typeof(CardGameManager))]
public class CardGameAgent : Agent
{
    public const int ObservationSize = 57;
    public const int HandSlotCount = 10;
    public const int ActionPlayCard = 0;
    public const int ActionEndTurn = 1;
    public const int ActionBranch = 0;
    public const int SlotBranch = 1;

    [Header("场景引用")]
    [SerializeField] private CardGameManager manager;

    [Header("奖励 / 演示")]
    [Tooltip("可选：每回合实际净伤害 × 0.01；默认关闭，保持奖励稀疏。")]
    [SerializeField] private bool addTurnDamageReward = false;
    [Tooltip("Heuristic/Inference 下每次决策的间隔，便于逐张看清出牌；训练时为0。")]
    [SerializeField, Min(0f)] private float decisionIntervalSeconds = 0.85f;
    [Tooltip("Heuristic/Inference 下终局停留时间；训练时自动为0。")]
    [SerializeField, Min(0f)] private float resultDisplaySeconds = 2.0f;

    private BehaviorParameters m_BehaviorParameters;
    private bool m_EpisodeTerminated;
    private bool m_WaitingToEndEpisode;
    private float m_EndEpisodeAt;
    private bool m_DecisionScheduled;
    private float m_NextDecisionAt;
    private bool m_IsInferenceEval;
    private int m_InferenceEvalTarget;
    private int m_InferenceEvalCompleted;
    private int m_InferenceEvalWins;
    private int m_InferenceEvalTotalTurns;

    protected override void Awake()
    {
        base.Awake();
        manager = GetComponent<CardGameManager>();
        if (manager == null)
        {
            manager = FindFirstObjectByType<CardGameManager>();
        }

        m_BehaviorParameters = GetComponent<BehaviorParameters>();
        ApplyStandaloneCommandLineMode();
    }

    private void ApplyStandaloneCommandLineMode()
    {
#if !UNITY_EDITOR
        if (m_BehaviorParameters == null)
        {
            return;
        }

        string[] args = Environment.GetCommandLineArgs();
        if (Array.IndexOf(args, "--record-demo") >= 0)
        {
            m_BehaviorParameters.BehaviorType = BehaviorType.HeuristicOnly;
            decisionIntervalSeconds = 0.05f;
            resultDisplaySeconds = 0f;

            DemonstrationRecorder recorder = GetComponent<DemonstrationRecorder>();
            if (recorder != null)
            {
                recorder.Record = true;
                recorder.DemonstrationName = "CardBattle";
                recorder.NumStepsToRecord = GetIntArg(args, "--demo-steps", 660);
                recorder.DemonstrationDirectory =
                    GetArgValue(args, "--demo-dir")
                    ?? Path.Combine(Application.dataPath, "..", "Demonstrations");
            }

            return;
        }

        if (Array.IndexOf(args, "--inference-eval") >= 0)
        {
            m_BehaviorParameters.BehaviorType = BehaviorType.InferenceOnly;
            m_BehaviorParameters.DeterministicInference = true;
            m_BehaviorParameters.Model = Resources.Load<ModelAsset>("CardBattle");

            decisionIntervalSeconds = 0f;
            resultDisplaySeconds = 0f;
            m_IsInferenceEval = true;
            m_InferenceEvalTarget = GetIntArg(args, "--eval-episodes", 100);
            return;
        }

        // 训练播放器由 mlagents-learn 启动：无录制参数时连接训练器。
        m_BehaviorParameters.BehaviorType = BehaviorType.Default;
#endif
    }

    private static string GetArgValue(string[] args, string name)
    {
        string prefix = name + "=";
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i].StartsWith(prefix, StringComparison.Ordinal))
            {
                return args[i].Substring(prefix.Length);
            }
            if (args[i] == name && i + 1 < args.Length)
            {
                return args[i + 1];
            }
        }
        return null;
    }

    private static int GetIntArg(string[] args, string name, int fallback)
    {
        string value = GetArgValue(args, name);
        return int.TryParse(value, out int parsed) ? parsed : fallback;
    }

    private void Update()
    {
        float now = Time.unscaledTime;

        // 只在可见的 Heuristic/Inference 演示中停留；训练时直接结束。
        if (m_EpisodeTerminated
            && m_WaitingToEndEpisode
            && now >= m_EndEpisodeAt)
        {
            m_WaitingToEndEpisode = false;
            EndEpisode();
            return;
        }

        // 可见演示按真实时间逐次请求决策；Default 训练路径不经过此延迟。
        if (!m_EpisodeTerminated
            && m_DecisionScheduled
            && now >= m_NextDecisionAt)
        {
            m_DecisionScheduled = false;
            RequestDecision();
        }
    }

    /// <summary>Agent 方法 1：整局重置，然后请求第一个决策。</summary>
    public override void OnEpisodeBegin()
    {
        m_EpisodeTerminated = false;
        m_WaitingToEndEpisode = false;
        m_DecisionScheduled = false;
        manager.ResetBattle();
        ScheduleNextDecision(decisionIntervalSeconds);
    }

    /// <summary>Agent 方法 2：固定10槽手牌50维 + 全局7维，共57维。</summary>
    public override void CollectObservations(VectorSensor sensor)
    {
        var hand = manager.Hand;

        for (int slot = 0; slot < HandSlotCount; slot++)
        {
            if (slot < hand.Count)
            {
                Card card = hand[slot];
                sensor.AddObservation(Mathf.Clamp01(card.Id / 6f));
                sensor.AddObservation(Mathf.Clamp01(card.Cost / 3f));
                sensor.AddObservation(Mathf.Clamp01(card.ObservationValue / 15f));
                sensor.AddObservation(manager.CanPlayCard(card) ? 1f : 0f);
                sensor.AddObservation(Mathf.Clamp01((int)card.Effect / 5f));
            }
            else
            {
                // 空槽固定占位：(-1, 0, 0, 0, 0)
                sensor.AddObservation(-1f);
                sensor.AddObservation(0f);
                sensor.AddObservation(0f);
                sensor.AddObservation(0f);
                sensor.AddObservation(0f);
            }
        }

        sensor.AddObservation(Mathf.Clamp01(manager.Mana / 3f));
        sensor.AddObservation(Mathf.Clamp01(manager.PlayerHp / 50f));
        sensor.AddObservation(Mathf.Clamp01(manager.EnemyHp / 60f));
        sensor.AddObservation(Mathf.Clamp01(manager.EnemyIntentDamage / 16f));
        sensor.AddObservation(Mathf.Clamp01(manager.DrawPileCount / 12f));
        sensor.AddObservation(Mathf.Clamp01(manager.EnemyVulnerability / 2f));
        sensor.AddObservation(manager.EnemyVulnerability > 0 ? 1f : 0f);
    }

    /// <summary>
    /// Agent 方法 3：禁用空槽与费用不足牌。
    /// 当没有任何可出牌时，禁用“打牌”分支动作、只允许“结束回合”；
    /// 同时保留一个无害槽位满足 ML-Agents“每个离散分支至少一个动作”的 DEBUG 断言。
    /// </summary>
    public override void WriteDiscreteActionMask(IDiscreteActionMask actionMask)
    {
        bool anyPlayable = false;
        for (int slot = 0; slot < HandSlotCount; slot++)
        {
            bool playable = manager.CanPlaySlot(slot);
            anyPlayable |= playable;
            actionMask.SetActionEnabled(SlotBranch, slot, playable);
        }

        if (anyPlayable)
        {
            actionMask.SetActionEnabled(ActionBranch, ActionPlayCard, true);
            actionMask.SetActionEnabled(ActionBranch, ActionEndTurn, true);
        }
        else
        {
            // 没有合法出牌动作时，从策略层面强制结束回合。
            actionMask.SetActionEnabled(ActionBranch, ActionPlayCard, false);
            actionMask.SetActionEnabled(ActionBranch, ActionEndTurn, true);

            // 槽位0仅用于满足引擎对 Branch1 非空掩码的断言；
            // 此时 Branch0=Play 已禁用，且 Branch0=EndTurn 会忽略 Branch1。
            actionMask.SetActionEnabled(SlotBranch, 0, true);
        }
    }

    /// <summary>Agent 方法 4：解释 [打牌/结束回合, 槽位] 并推进战斗。</summary>
    public override void OnActionReceived(ActionBuffers actions)
    {
        if (m_EpisodeTerminated || manager.IsBattleOver)
        {
            return;
        }

        var discrete = actions.DiscreteActions;
        if (discrete.Length < 2)
        {
            return;
        }

        int mode = discrete[ActionBranch];
        int slot = discrete[SlotBranch];

        // Branch0=1 直接结束回合，忽略 Branch1。
        if (mode == ActionEndTurn)
        {
            ResolveEndTurn();
            return;
        }

        if (mode != ActionPlayCard || !manager.CanPlaySlot(slot))
        {
            // 正常训练/推理应被动作掩码阻止；作为掩码失效时的防御式兜底。
            ResolveEndTurn();
            return;
        }

        if (!manager.PlayCard(slot))
        {
            ResolveEndTurn();
            return;
        }

        if (manager.IsBattleOver)
        {
            ApplyDenseTurnReward(manager.TurnNetDamage);
            CompleteEpisode(manager.PlayerWon);
            return;
        }

        ScheduleNextDecision(decisionIntervalSeconds);
    }

    /// <summary>
    /// Agent 方法 5：确定性教师策略。
    /// 每次只选一张牌，选完后由 OnActionReceived 再请求下一次决策，直至余费不足或无目标牌。
    /// </summary>
    public override void Heuristic(in ActionBuffers actionsOut)
    {
        var discrete = actionsOut.DiscreteActions;
        discrete[ActionBranch] = ActionEndTurn;
        discrete[SlotBranch] = 0;

        if (SelectHeuristicAction(manager, out int mode, out int slot))
        {
            discrete[ActionBranch] = mode;
            discrete[SlotBranch] = slot;
        }
    }

    /// <summary>
    /// 教师策略的纯决策入口，供 Agent.Heuristic 与 Editor 规则验证共用。
    /// 返回 true 表示应打出一张牌；false 表示结束回合。
    /// </summary>
    public static bool SelectHeuristicAction(
        CardGameManager game,
        out int mode,
        out int slot)
    {
        mode = ActionEndTurn;
        slot = 0;

        if (game == null || game.IsBattleOver)
        {
            return false;
        }

        // 1. 敌方重击意图：优先舔毛淡定 > 连挠带挡 > 炸毛护身；余费进入后续优先级。
        if (game.EnemyIntentDamage >= 12)
        {
            int defensiveSlot = FindFirstPlayable(game, 5, 6, 1);
            if (defensiveSlot >= 0)
            {
                mode = ActionPlayCard;
                slot = defensiveSlot;
                return true;
            }
        }

        // 2. 敌方无破绽且哈气破绽可打：先上破绽。
        if (game.EnemyVulnerability <= 0)
        {
            int bashSlot = FindFirstPlayable(game, 2);
            if (bashSlot >= 0)
            {
                mode = ActionPlayCard;
                slot = bashSlot;
                return true;
            }
        }

        // 3/4. 有/无破绽都按蓄力猛抓 > 连环猫抓 > 猫抓 > 连挠带挡选择最高收益者。
        int offensiveSlot = FindFirstPlayable(game, 3, 4, 0, 6);
        if (offensiveSlot >= 0)
        {
            mode = ActionPlayCard;
            slot = offensiveSlot;
            return true;
        }

        // 5. 否则结束回合。
        return false;
    }

    private void ResolveEndTurn()
    {
        CardGameManager.TurnResolution resolution = manager.EndPlayerTurn();
        ApplyDenseTurnReward(resolution.NetDamage);

        if (resolution.BattleEnded)
        {
            CompleteEpisode(resolution.PlayerWon);
            return;
        }

        ScheduleNextDecision(decisionIntervalSeconds);
    }

    private void ApplyDenseTurnReward(int netDamage)
    {
        if (addTurnDamageReward && netDamage > 0)
        {
            AddReward(netDamage * 0.01f);
        }
    }

    private void CompleteEpisode(bool playerWon)
    {
        m_EpisodeTerminated = true;
        m_DecisionScheduled = false;
        AddReward(playerWon ? 1f : -1f);

        if (m_IsInferenceEval)
        {
            m_InferenceEvalCompleted++;
            if (playerWon)
            {
                m_InferenceEvalWins++;
            }
            m_InferenceEvalTotalTurns += manager.TurnNumber;

            Debug.Log(
                $"CARD_BATTLE_EVAL episode={m_InferenceEvalCompleted} " +
                $"won={playerWon} turn={manager.TurnNumber} " +
                $"playerHp={manager.PlayerHp} enemyHp={manager.EnemyHp}"
            );

            if (m_InferenceEvalCompleted >= m_InferenceEvalTarget)
            {
                float winRate = (float)m_InferenceEvalWins / m_InferenceEvalCompleted;
                float avgTurns = (float)m_InferenceEvalTotalTurns / m_InferenceEvalCompleted;
                Debug.Log(
                    $"CARD_BATTLE_EVAL_SUMMARY episodes={m_InferenceEvalCompleted} " +
                    $"wins={m_InferenceEvalWins} winRate={winRate:F4} " +
                    $"avgTurns={avgTurns:F3}"
                );
                Application.Quit(0);
                return;
            }
        }

        bool holdResult = m_BehaviorParameters != null
            && m_BehaviorParameters.BehaviorType != BehaviorType.Default
            && resultDisplaySeconds > 0f;

        if (holdResult)
        {
            // 兼容旧场景序列化的 1 秒值，演示至少停留 1.8 秒看清胜负。
            float holdSeconds = Mathf.Max(resultDisplaySeconds, 1.8f);
            m_WaitingToEndEpisode = true;
            m_EndEpisodeAt = Time.unscaledTime + holdSeconds;
        }
        else
        {
            EndEpisode();
        }
    }

    /// <summary>
    /// 可见演示延迟下一次 RequestDecision；Default 训练时保持即时请求。
    /// </summary>
    private void ScheduleNextDecision(float delaySeconds)
    {
        bool visibleDemo = m_BehaviorParameters != null
            && m_BehaviorParameters.BehaviorType != BehaviorType.Default;
        float delay = visibleDemo ? Mathf.Max(0f, delaySeconds) : 0f;

        if (delay <= 0f)
        {
            m_DecisionScheduled = false;
            RequestDecision();
            return;
        }

        m_DecisionScheduled = true;
        m_NextDecisionAt = Time.unscaledTime + delay;
    }

    /// <summary>按牌种优先级查找手牌槽位，返回值用于 Branch1；-1 表示没有可打出的目标。</summary>
    private static int FindFirstPlayable(
        CardGameManager game,
        params int[] cardIdsByPriority)
    {
        foreach (int cardId in cardIdsByPriority)
        {
            for (int slot = 0; slot < game.HandCount; slot++)
            {
                Card card = game.Hand[slot];
                if (card.Id == cardId && game.CanPlayCard(card))
                {
                    return slot;
                }
            }
        }

        return -1;
    }
}
