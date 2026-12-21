using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 单场卡牌战斗的唯一规则状态源。
/// 负责牌堆、手牌、费用、HP、意图循环、破绽、格挡、回合流转、洗牌与胜负判断。
/// </summary>
public class CardGameManager : MonoBehaviour
{
    public const int InitialPlayerHp = 50;
    public const int InitialEnemyHp = 60;
    public const int MaxMana = 3;
    public const int DrawPerTurn = 5;
    public const int MaxHandSize = 10;
    public const int DeckSize = 12;
    public const int MaxVulnerableForObs = 2;

    [Header("确定性模式")]
    [SerializeField] private int shuffleSeed = 12345;
    [Tooltip("默认开启：固定牌序 + 固定种子 LCG 洗牌，先跑通 BC。")]
    [SerializeField] private bool deterministicShuffle = true;

    [Header("可选奖励")]
    [Tooltip("关闭时只有胜+1/败-1；开启时每回合实际净伤害再乘0.01。")]
    [SerializeField] private bool enableDenseTurnDamageReward = false;

    public bool EnableDenseTurnDamageReward => enableDenseTurnDamageReward;

    private readonly List<Card> m_DrawPile = new List<Card>(DeckSize);
    private readonly List<Card> m_Hand = new List<Card>(MaxHandSize);
    private readonly List<Card> m_DiscardPile = new List<Card>(DeckSize);
    private uint m_LcgState;
    private int m_ShuffleCounter;

    public event Action StateChanged;
    public event Action<int, Card> CardPlayed;

    public int PlayerHp { get; private set; }
    public int EnemyHp { get; private set; }
    public int MaxPlayerHp => InitialPlayerHp;
    public int MaxEnemyHp => InitialEnemyHp;
    public int Mana { get; private set; }
    public int PlayerBlock { get; private set; }
    public int EnemyVulnerability { get; private set; }
    public int TurnNumber { get; private set; }
    public int EnemyTurnIndex { get; private set; }
    public int TurnNetDamage { get; private set; }
    public bool IsBattleOver { get; private set; }
    public bool PlayerWon { get; private set; }

    public int DrawPileCount => m_DrawPile.Count;
    public int DiscardPileCount => m_DiscardPile.Count;
    public int HandCount => m_Hand.Count;
    public int EnemyIntentDamage => GetEnemyIntentDamage(EnemyTurnIndex);
    public IReadOnlyList<Card> Hand => m_Hand;

    public readonly struct TurnResolution
    {
        public int NetDamage { get; }
        public bool BattleEnded { get; }
        public bool PlayerWon { get; }

        public TurnResolution(int netDamage, bool battleEnded, bool playerWon)
        {
            NetDamage = netDamage;
            BattleEnded = battleEnded;
            PlayerWon = playerWon;
        }
    }

    /// <summary>意图循环：8 → 8 → 16。</summary>
    public static int GetEnemyIntentDamage(int enemyTurnIndex)
    {
        return enemyTurnIndex % 3 == 2 ? 16 : 8;
    }

    /// <summary>
    /// 只做整局级状态重置；清格挡、回法力、抽新牌由 StartPlayerTurn 完成。
    /// </summary>
    public void ResetBattle()
    {
        IsBattleOver = false;
        PlayerWon = false;
        PlayerHp = InitialPlayerHp;
        EnemyHp = InitialEnemyHp;
        PlayerBlock = 0;
        Mana = 0;
        EnemyVulnerability = 0;
        EnemyTurnIndex = 0;
        TurnNumber = 0;
        TurnNetDamage = 0;

        m_DrawPile.Clear();
        m_Hand.Clear();
        m_DiscardPile.Clear();
        m_LcgState = unchecked((uint)shuffleSeed);
        m_ShuffleCounter = 0;

        foreach (int cardId in Card.FixedDeckOrder)
        {
            m_DrawPile.Add(Card.Get(cardId));
        }

        StartPlayerTurn();
    }

    public bool CanPlayCard(Card card)
    {
        return !IsBattleOver && card != null && Mana >= card.Cost;
    }

    public bool CanPlaySlot(int handIndex)
    {
        return handIndex >= 0
            && handIndex < m_Hand.Count
            && CanPlayCard(m_Hand[handIndex]);
    }

    public bool HasAnyPlayableCard()
    {
        for (int i = 0; i < m_Hand.Count; i++)
        {
            if (CanPlayCard(m_Hand[i]))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 打出一张手牌。结算顺序为：扣费/移出手牌 → 卡牌效果 → 进入弃牌堆。
    /// </summary>
    public bool PlayCard(int handIndex)
    {
        if (!CanPlaySlot(handIndex))
        {
            return false;
        }

        Card card = m_Hand[handIndex];
        // 先通知 UI 抓取仍在槽位中的卡牌做飞出动画，再更新手牌显示。
        CardPlayed?.Invoke(handIndex, card);
        m_Hand.RemoveAt(handIndex);
        Mana -= card.Cost;

        switch (card.Effect)
        {
            case CardEffect.NormalAttack:
                DealDamageToEnemy(card.DamagePerHit);
                break;

            case CardEffect.PureBlock:
                PlayerBlock += card.BlockGain;
                break;

            case CardEffect.Vulnerable:
                // 先结算本次伤害，再施加破绽；因此哈气破绽自身伤害不吃新施加的层数。
                DealDamageToEnemy(card.DamagePerHit);
                if (!IsBattleOver)
                {
                    EnemyVulnerability += card.VulnerableStacks;
                }
                break;

            case CardEffect.MultiHit:
                // 每段分别计算破绽增伤并向下取整；敌人提前死亡则停止后续段数。
                for (int hit = 0; hit < card.HitCount && EnemyHp > 0; hit++)
                {
                    DealDamageToEnemy(card.DamagePerHit);
                }
                break;

            case CardEffect.BlockAndDraw:
                PlayerBlock += card.BlockGain;
                // 此时当前牌仍在“结算中”，尚未进入弃牌堆，避免抽回自己。
                DrawCards(card.DrawCount);
                break;

            case CardEffect.AttackAndBlock:
                DealDamageToEnemy(card.DamagePerHit);
                PlayerBlock += card.BlockGain;
                break;
        }

        m_DiscardPile.Add(card);
        NotifyStateChanged();
        return true;
    }

    /// <summary>
    /// 结束玩家回合：弃手牌 → 敌人按当前意图行动 → 破绽减层 → 检查死亡 → 开启下一玩家回合。
    /// </summary>
    public TurnResolution EndPlayerTurn()
    {
        if (IsBattleOver)
        {
            return new TurnResolution(0, true, PlayerWon);
        }

        int netDamage = TurnNetDamage;
        DiscardHand();

        int incomingDamage = EnemyIntentDamage;
        int blocked = Mathf.Min(PlayerBlock, incomingDamage);
        PlayerBlock -= blocked;
        int hpDamage = incomingDamage - blocked;
        PlayerHp = Mathf.Max(0, PlayerHp - hpDamage);

        if (EnemyVulnerability > 0)
        {
            EnemyVulnerability--;
        }

        EnemyTurnIndex++;

        if (PlayerHp <= 0)
        {
            IsBattleOver = true;
            PlayerWon = false;
            NotifyStateChanged();
            return new TurnResolution(netDamage, true, false);
        }

        StartPlayerTurn();
        return new TurnResolution(netDamage, false, false);
    }

    /// <summary>
    /// 回合切换逻辑：弃旧手牌、清格挡、回满法力、抽5张。
    /// </summary>
    private void StartPlayerTurn()
    {
        DiscardHand();
        PlayerBlock = 0;
        Mana = MaxMana;
        TurnNumber++;
        TurnNetDamage = 0;
        DrawCards(DrawPerTurn);
        NotifyStateChanged();
    }

    private void DiscardHand()
    {
        if (m_Hand.Count == 0)
        {
            return;
        }

        m_DiscardPile.AddRange(m_Hand);
        m_Hand.Clear();
    }

    private void DrawCards(int count)
    {
        int drawn = 0;
        while (drawn < count && m_Hand.Count < MaxHandSize)
        {
            if (m_DrawPile.Count == 0)
            {
                if (!ReshuffleDiscardIntoDraw())
                {
                    break;
                }
            }

            Card next = m_DrawPile[0];
            m_DrawPile.RemoveAt(0);
            m_Hand.Add(next);
            drawn++;
        }
    }

    private bool ReshuffleDiscardIntoDraw()
    {
        if (m_DiscardPile.Count == 0)
        {
            return false;
        }

        m_DrawPile.AddRange(m_DiscardPile);
        m_DiscardPile.Clear();

        if (deterministicShuffle)
        {
            DeterministicFisherYates(m_DrawPile);
        }
        else
        {
            // 随机洗牌只作为后续扩展；默认工程不走该分支。
            var rng = new System.Random(unchecked(shuffleSeed + m_ShuffleCounter * 7919));
            m_ShuffleCounter++;
            for (int i = m_DrawPile.Count - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                (m_DrawPile[i], m_DrawPile[j]) = (m_DrawPile[j], m_DrawPile[i]);
            }
        }

        return true;
    }

    /// <summary>
    /// 固定 LCG + Fisher-Yates；不依赖 UnityEngine.Random 或运行时版本。
    /// </summary>
    private void DeterministicFisherYates(List<Card> cards)
    {
        for (int i = cards.Count - 1; i > 0; i--)
        {
            m_LcgState = unchecked(m_LcgState * 1103515245u + 12345u);
            int j = (int)((m_LcgState & 0x7fffffffu) % (uint)(i + 1));
            (cards[i], cards[j]) = (cards[j], cards[i]);
        }
    }

    private int DealDamageToEnemy(int baseDamage)
    {
        if (IsBattleOver)
        {
            return 0;
        }

        int damage = EnemyVulnerability > 0
            ? Mathf.FloorToInt(baseDamage * 1.5f)
            : baseDamage;

        int actualDamage = Mathf.Min(EnemyHp, damage);
        EnemyHp -= actualDamage;
        TurnNetDamage += actualDamage;

        if (EnemyHp <= 0)
        {
            EnemyHp = 0;
            IsBattleOver = true;
            PlayerWon = true;
        }

        return actualDamage;
    }

    private void NotifyStateChanged()
    {
        StateChanged?.Invoke();
    }
}
