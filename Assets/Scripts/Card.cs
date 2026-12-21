using UnityEngine;

/// <summary>卡牌类型，仅用于规则与 UI 占位色区分。</summary>
public enum CardType
{
    Attack,
    Skill
}

/// <summary>写入观察向量的效果码，数值必须与作业规格一致。</summary>
public enum CardEffect
{
    NormalAttack = 0,
    PureBlock = 1,
    Vulnerable = 2,
    MultiHit = 3,
    BlockAndDraw = 4,
    AttackAndBlock = 5
}

/// <summary>
/// 固定牌库中的不可变卡牌定义。
/// 同一张定义可被多个牌堆引用，因为卡牌本身不保存战斗中的可变状态。
/// </summary>
public sealed class Card
{
    public int Id { get; }
    public string DisplayName { get; }
    public CardType Type { get; }
    public int Cost { get; }
    public int ObservationValue { get; }
    public CardEffect Effect { get; }
    public int DamagePerHit { get; }
    public int HitCount { get; }
    public int BlockGain { get; }
    public int VulnerableStacks { get; }
    public int DrawCount { get; }

    private Card(
        int id,
        string displayName,
        CardType type,
        int cost,
        int observationValue,
        CardEffect effect,
        int damagePerHit = 0,
        int hitCount = 1,
        int blockGain = 0,
        int vulnerableStacks = 0,
        int drawCount = 0)
    {
        Id = id;
        DisplayName = displayName;
        Type = type;
        Cost = cost;
        ObservationValue = observationValue;
        Effect = effect;
        DamagePerHit = damagePerHit;
        HitCount = hitCount;
        BlockGain = blockGain;
        VulnerableStacks = vulnerableStacks;
        DrawCount = drawCount;
    }

    private static readonly Card[] Definitions =
    {
        new Card(0, "猫抓", CardType.Attack, 1, 6, CardEffect.NormalAttack, damagePerHit: 6),
        new Card(1, "炸毛护身", CardType.Skill, 1, 5, CardEffect.PureBlock, blockGain: 5),
        new Card(2, "哈气破绽", CardType.Attack, 2, 8, CardEffect.Vulnerable,
            damagePerHit: 8, vulnerableStacks: 2),
        new Card(3, "蓄力猛抓", CardType.Attack, 2, 14, CardEffect.NormalAttack, damagePerHit: 14),
        new Card(4, "连环猫抓", CardType.Attack, 1, 10, CardEffect.MultiHit,
            damagePerHit: 5, hitCount: 2),
        new Card(5, "舔毛淡定", CardType.Skill, 1, 8, CardEffect.BlockAndDraw,
            blockGain: 8, drawCount: 1),
        new Card(6, "连挠带挡", CardType.Attack, 1, 5, CardEffect.AttackAndBlock,
            damagePerHit: 5, blockGain: 5)
    };

    /// <summary>
    /// 固定牌组 12 张；顺序经过设计，保证确定性模式先运行通再考虑随机。
    /// 2,5,6,0,3 / 0,3,1,1,4 / 0,1
    /// </summary>
    public static readonly int[] FixedDeckOrder =
    {
        2, 5, 6, 0, 3,
        0, 3, 1, 1, 4,
        0, 1
    };

    public static Card Get(int id)
    {
        return Definitions[id];
    }

    /// <summary>按当前破绽状态计算单段伤害，供 UI 预览；实际结算由 Manager 负责。</summary>
    public int PreviewDamagePerHit(bool enemyVulnerable)
    {
        return enemyVulnerable
            ? Mathf.FloorToInt(DamagePerHit * 1.5f)
            : DamagePerHit;
    }

    /// <summary>占位 UI 的价值文本，不依赖任何美术资源。</summary>
    public string GetDisplayValue(bool enemyVulnerable)
    {
        int hitDamage = PreviewDamagePerHit(enemyVulnerable);
        switch (Effect)
        {
            case CardEffect.NormalAttack:
                return hitDamage.ToString();
            case CardEffect.PureBlock:
                return $"{BlockGain}格挡";
            case CardEffect.Vulnerable:
                return $"{hitDamage}伤\n破绽{VulnerableStacks}";
            case CardEffect.MultiHit:
                return $"{hitDamage}×{HitCount}";
            case CardEffect.BlockAndDraw:
                return $"{BlockGain}格\n抽{DrawCount}";
            case CardEffect.AttackAndBlock:
                return $"{hitDamage}伤\n{BlockGain}格";
            default:
                return string.Empty;
        }
    }
}
