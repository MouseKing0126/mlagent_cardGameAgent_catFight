using System;
using System.Collections;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

/// <summary>
/// 图片版战斗 UI：刷新 HP、意图、破绽、格挡、手牌与胜负。
/// 卡牌直接使用原图，不在卡面上叠加费用/名称/数值文字。
/// 若 Inspector 引用缺失，自动创建完整的 uGUI 层级；全部素材缺失时仍可用纯色兜底。
/// </summary>
public class CardGameUI : MonoBehaviour
{
    private const int SlotCount = 10;

    [Serializable]
    private class CardSlotRefs
    {
        public GameObject root;
        public Image background;
        // 保留字段用于兼容旧场景；图片版默认不会创建或显示这些文字。
        public Text costText;
        public Text nameText;
        public Text valueText;
    }

    [Header("核心引用")]
    [SerializeField] private CardGameManager manager;
    [SerializeField] private Canvas canvas;

    [Header("可替换图片素材")]
    public Sprite backgroundSpriteA;
    public Sprite backgroundSpriteB;
    public Sprite enemySprite;
    public Sprite playerSprite;
    public Sprite enemyIntentSprite;
    public Sprite enemyDefendIntentSprite;
    public Sprite blockIconSprite;
    public Sprite vulnerableIconSprite;
    public Sprite hpBarBackgroundSprite;
    public Sprite hpBarFillSprite;
    public Sprite victorySprite;
    public Sprite defeatSprite;
    public Sprite[] cardSprites = new Sprite[7];

    [Header("场景引用（自动生成时自动填充）")]
    [SerializeField] private Image backgroundA;
    [SerializeField] private Image backgroundB;
    [SerializeField] private Image enemyImage;
    [SerializeField] private Image playerImage;

    [SerializeField] private Image enemyHpBarBackground;
    [SerializeField] private Image enemyHpFill;
    [SerializeField] private Text enemyHpText;
    [SerializeField] private Image intentIcon;
    [SerializeField] private Text intentValueText;
    [SerializeField] private GameObject vulnerableBadge;
    [SerializeField] private Image vulnerableIcon;
    [SerializeField] private Text vulnerableText;

    [SerializeField] private Image blockBadge;
    [SerializeField] private Text blockValueText;
    [SerializeField] private Image playerHpBarBackground;
    [SerializeField] private Image playerHpFill;
    [SerializeField] private Text playerHpText;
    [SerializeField] private Text manaText;

    [SerializeField] private Transform handArea;
    [SerializeField] private CardSlotRefs[] cardSlots = new CardSlotRefs[SlotCount];
    [SerializeField] private Image endTurnButton;
    [SerializeField] private Text endTurnHintText;
    [SerializeField] private Image resultImage;
    [SerializeField] private Text resultText;

    [Header("动画与背景")]
    [SerializeField, Min(0.05f)] private float backgroundSwapSeconds = 0.5f;
    [SerializeField, Min(0.05f)] private float cardPlayAnimationSeconds = 0.65f;
    [SerializeField, Min(0f)] private float cardPlayArcHeight = 140f;
    [SerializeField] private bool buildFallbackWhenMissing = true;

    private static Font s_Font;
    private bool m_Subscribed;
    private int m_BackgroundIndex = -1;

    private static readonly Color BackdropColor = new Color(0.025f, 0.035f, 0.06f, 1f);
    private static readonly Color AttackFallbackColor = new Color(0.64f, 0.24f, 0.18f, 1f);
    private static readonly Color SkillFallbackColor = new Color(0.16f, 0.42f, 0.68f, 1f);
    private static readonly Color DisabledCardColor = new Color(0.28f, 0.29f, 0.32f, 1f);
    private static readonly Color BlockFallbackColor = new Color(0.38f, 0.62f, 0.90f, 1f);
    private static readonly Color EndTurnColor = new Color(0.88f, 0.55f, 0.16f, 0.92f);
    private static readonly Color TextColor = new Color(0.98f, 0.98f, 0.98f, 1f);

    private void Awake()
    {
        ResolveManager();

        if (!buildFallbackWhenMissing || TryBindExistingHierarchy())
        {
            return;
        }

        // 无图形训练环境无需创建任何可见 UI。
        if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
        {
            return;
        }

        canvas = null;
        BuildImageUI();
    }

    private void OnEnable()
    {
        ResolveManager();
        Subscribe();
    }

    private void Start()
    {
        ResolveManager();
        Subscribe();
        Refresh();
    }

    private void OnDisable()
    {
        if (m_Subscribed && manager != null)
        {
            manager.StateChanged -= Refresh;
            manager.CardPlayed -= OnCardPlayed;
        }

        m_Subscribed = false;
    }

    private void Update()
    {
        RefreshBackground();
    }

    private void ResolveManager()
    {
        if (manager != null)
        {
            return;
        }

        manager = GetComponent<CardGameManager>();
        if (manager == null)
        {
            manager = FindFirstObjectByType<CardGameManager>();
        }
    }

    private void Subscribe()
    {
        if (m_Subscribed || manager == null)
        {
            return;
        }

        manager.StateChanged += Refresh;
        manager.CardPlayed += OnCardPlayed;
        m_Subscribed = true;
    }

    /// <summary>只刷新显示；任何规则状态都由 CardGameManager 提供。</summary>
    public void Refresh()
    {
        if (manager == null || enemyHpFill == null)
        {
            return;
        }

        RefreshBackground();

        enemyHpFill.fillAmount = Mathf.Clamp01(
            (float)manager.EnemyHp / manager.MaxEnemyHp
        );
        enemyHpText.text = $"敌人 HP  {manager.EnemyHp}/{manager.MaxEnemyHp}";

        int intent = manager.EnemyIntentDamage;
        bool heavyIntent = intent >= 12;
        if (enemyIntentSprite != null)
        {
            intentIcon.sprite = enemyIntentSprite;
            intentIcon.color = heavyIntent
                ? new Color(1f, 0.82f, 0.66f, 1f)
                : Color.white;
        }
        else
        {
            intentIcon.sprite = null;
            intentIcon.color = heavyIntent
                ? new Color(1f, 0.42f, 0.12f, 1f)
                : new Color(0.88f, 0.18f, 0.18f, 1f);
        }
        intentIcon.rectTransform.localScale = Vector3.one * (heavyIntent ? 1.16f : 1f);
        intentValueText.text = intent.ToString();
        intentValueText.color = heavyIntent
            ? new Color(1f, 0.76f, 0.38f, 1f)
            : TextColor;

        bool hasVulnerable = manager.EnemyVulnerability > 0;
        if (vulnerableBadge != null)
        {
            vulnerableBadge.SetActive(hasVulnerable);
        }
        if (hasVulnerable)
        {
            vulnerableText.text = $"×{manager.EnemyVulnerability}";
            if (vulnerableIconSprite != null)
            {
                vulnerableIcon.sprite = vulnerableIconSprite;
                vulnerableIcon.color = Color.white;
            }
            else
            {
                vulnerableIcon.sprite = null;
                vulnerableIcon.color = new Color(1f, 0.45f, 0.85f, 1f);
            }
        }

        playerHpFill.fillAmount = Mathf.Clamp01(
            (float)manager.PlayerHp / manager.MaxPlayerHp
        );
        playerHpText.text = $"玩家 HP  {manager.PlayerHp}/{manager.MaxPlayerHp}";

        // 白色格挡数字压在护盾图上，护盾整体紧贴玩家血条左侧。
        blockValueText.text = manager.PlayerBlock.ToString();
        blockValueText.color = Color.white;
        if (blockIconSprite != null)
        {
            blockBadge.sprite = blockIconSprite;
            blockBadge.color = manager.PlayerBlock > 0
                ? Color.white
                : new Color(0.72f, 0.72f, 0.72f, 0.9f);
        }
        else
        {
            blockBadge.sprite = null;
            blockBadge.color = BlockFallbackColor;
        }

        manaText.text = $"法力  {manager.Mana}/{CardGameManager.MaxMana}";
        manaText.color = manager.Mana > 0
            ? new Color(0.50f, 0.82f, 1f, 1f)
            : new Color(0.62f, 0.62f, 0.66f, 1f);

        RefreshHand();

        bool canPlay = manager.HasAnyPlayableCard();
        endTurnHintText.text = canPlay ? "结束回合" : "无可出牌\n结束回合";
        endTurnButton.color = canPlay
            ? EndTurnColor
            : new Color(0.42f, 0.34f, 0.24f, 0.9f);

        RefreshResult();
    }

    private void RefreshBackground()
    {
        if (backgroundA == null || backgroundB == null)
        {
            return;
        }

        bool hasA = backgroundSpriteA != null;
        bool hasB = backgroundSpriteB != null;
        int index;
        if (hasA && hasB)
        {
            float interval = Mathf.Max(0.05f, backgroundSwapSeconds);
            index = Mathf.FloorToInt(Time.unscaledTime / interval) & 1;
        }
        else
        {
            index = hasB ? 1 : 0;
        }

        if (index == m_BackgroundIndex)
        {
            return;
        }

        m_BackgroundIndex = index;
        backgroundA.sprite = backgroundSpriteA;
        backgroundB.sprite = backgroundSpriteB;
        backgroundA.color = hasA ? Color.white : BackdropColor;
        backgroundB.color = hasB ? Color.white : BackdropColor;
        if (hasA && hasB)
        {
            backgroundA.gameObject.SetActive(index == 0);
            backgroundB.gameObject.SetActive(index == 1);
        }
        else
        {
            backgroundA.gameObject.SetActive(hasA);
            backgroundB.gameObject.SetActive(hasB);
        }
    }

    private void RefreshHand()
    {
        int handCount = manager.HandCount;
        const float baseSpacing = 250f;
        float spacing = handCount <= 1
            ? baseSpacing
            : Mathf.Min(baseSpacing, 1660f / (handCount - 1));
        float startX = -((handCount - 1) * spacing) * 0.5f;

        for (int i = 0; i < SlotCount; i++)
        {
            CardSlotRefs slot = cardSlots != null && i < cardSlots.Length
                ? cardSlots[i]
                : null;
            if (slot == null || slot.root == null)
            {
                continue;
            }

            HideLegacyCardText(slot);

            if (i >= handCount)
            {
                slot.root.SetActive(false);
                continue;
            }

            slot.root.SetActive(true);
            var rect = (RectTransform)slot.root.transform;
            rect.anchoredPosition = new Vector2(startX + i * spacing, rect.anchoredPosition.y);

            Card card = manager.Hand[i];
            bool playable = manager.CanPlayCard(card);
            Sprite cardSprite = cardSprites != null
                && card.Id >= 0
                && card.Id < cardSprites.Length
                ? cardSprites[card.Id]
                : null;

            if (cardSprite != null)
            {
                slot.background.sprite = cardSprite;
                slot.background.color = playable
                    ? Color.white
                    : new Color(0.52f, 0.52f, 0.52f, 0.82f);
            }
            else
            {
                slot.background.sprite = null;
                slot.background.color = playable
                    ? (card.Type == CardType.Attack ? AttackFallbackColor : SkillFallbackColor)
                    : DisabledCardColor;
            }
        }
    }

    private static void HideLegacyCardText(CardSlotRefs slot)
    {
        if (slot.costText != null && slot.costText.gameObject.activeSelf)
        {
            slot.costText.gameObject.SetActive(false);
        }
        if (slot.nameText != null && slot.nameText.gameObject.activeSelf)
        {
            slot.nameText.gameObject.SetActive(false);
        }
        if (slot.valueText != null && slot.valueText.gameObject.activeSelf)
        {
            slot.valueText.gameObject.SetActive(false);
        }
    }

    private void RefreshResult()
    {
        bool ended = manager.IsBattleOver;
        Sprite sprite = ended
            ? (manager.PlayerWon ? victorySprite : defeatSprite)
            : null;

        if (sprite != null)
        {
            resultImage.sprite = sprite;
            resultImage.color = Color.white;
            resultImage.gameObject.SetActive(ended);
            resultText.gameObject.SetActive(false);
            return;
        }

        resultImage.gameObject.SetActive(false);
        resultText.gameObject.SetActive(ended);
        if (ended)
        {
            resultText.text = manager.PlayerWon ? "胜利" : "失败";
            resultText.color = manager.PlayerWon
                ? new Color(1f, 0.84f, 0.25f, 1f)
                : new Color(1f, 0.28f, 0.28f, 1f);
        }
    }

    // ---------- 出牌拖拽飞出动画 ----------

    private void OnCardPlayed(int slotIndex, Card card)
    {
        if (!isActiveAndEnabled
            || card == null
            || canvas == null
            || cardSlots == null
            || slotIndex < 0
            || slotIndex >= cardSlots.Length)
        {
            return;
        }

        CardSlotRefs slot = cardSlots[slotIndex];
        if (slot == null || slot.root == null || !slot.root.activeInHierarchy)
        {
            return;
        }

        StartCoroutine(AnimateCardPlay(slot.root, card));
    }

    private IEnumerator AnimateCardPlay(GameObject sourceObject, Card card)
    {
        var sourceRect = sourceObject.transform as RectTransform;
        var canvasRect = canvas.transform as RectTransform;
        if (sourceRect == null || canvasRect == null)
        {
            yield break;
        }

        Vector3 sourceWorldCenter = sourceRect.TransformPoint(sourceRect.rect.center);
        RectTransform targetRect = enemyImage != null
            ? enemyImage.rectTransform
            : enemyHpFill.rectTransform;
        Vector3 targetWorldCenter = targetRect.TransformPoint(targetRect.rect.center);
        Vector2 startLocal = canvasRect.InverseTransformPoint(sourceWorldCenter);
        Vector2 targetLocal = canvasRect.InverseTransformPoint(targetWorldCenter);
        Vector2 controlPoint = (startLocal + targetLocal) * 0.5f
            + Vector2.up * cardPlayArcHeight;

        GameObject ghost = Instantiate(sourceObject, canvas.transform);
        ghost.name = $"PlayedCard_{card.Id}_{card.DisplayName}";
        ghost.SetActive(true);
        ghost.transform.SetAsLastSibling();

        var ghostRect = (RectTransform)ghost.transform;
        ghostRect.anchorMin = new Vector2(0.5f, 0.5f);
        ghostRect.anchorMax = new Vector2(0.5f, 0.5f);
        ghostRect.pivot = new Vector2(0.5f, 0.5f);
        ghostRect.sizeDelta = sourceRect.rect.size;
        ghostRect.anchoredPosition = startLocal;
        ghostRect.localRotation = Quaternion.identity;
        ghostRect.localScale = Vector3.one;

        CanvasGroup group = ghost.GetComponent<CanvasGroup>();
        if (group == null)
        {
            group = ghost.AddComponent<CanvasGroup>();
        }
        group.alpha = 1f;
        group.interactable = false;
        group.blocksRaycasts = false;

        foreach (Graphic graphic in ghost.GetComponentsInChildren<Graphic>(true))
        {
            graphic.raycastTarget = false;
        }

        float duration = Mathf.Max(0.05f, cardPlayAnimationSeconds);
        float elapsed = 0f;
        while (elapsed < duration && ghost != null)
        {
            elapsed += Time.unscaledDeltaTime;
            float t = Mathf.Clamp01(elapsed / duration);
            float eased = t * t * (3f - 2f * t);

            Vector2 firstHalf = Vector2.Lerp(startLocal, controlPoint, eased);
            Vector2 secondHalf = Vector2.Lerp(controlPoint, targetLocal, eased);
            ghostRect.anchoredPosition = Vector2.Lerp(firstHalf, secondHalf, eased);

            float scale = Mathf.Lerp(1f, 0.58f, eased);
            ghostRect.localScale = new Vector3(scale, scale, 1f);
            ghostRect.localRotation = Quaternion.Euler(0f, 0f, Mathf.Lerp(0f, -14f, eased));

            group.alpha = t < 0.72f
                ? 1f
                : 1f - Mathf.SmoothStep(0f, 1f, (t - 0.72f) / 0.28f);

            yield return null;
        }

        if (ghost != null)
        {
            Destroy(ghost);
        }
    }

    // ---------- 自动生成图片版 uGUI 层级 ----------

    private void BuildImageUI()
    {
        string canvasName = FindFirstObjectByType<Canvas>() == null
            ? "Canvas"
            : "Canvas_RuntimeFallback";
        var canvasGo = new GameObject(canvasName, typeof(RectTransform));
        canvas = canvasGo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;

        var scaler = canvasGo.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;
        scaler.dynamicPixelsPerUnit = 2f;
        canvasGo.AddComponent<GraphicRaycaster>();

        Transform root = canvas.transform;

        backgroundA = CreateImage(
            "BackgroundA", root,
            Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f),
            Vector2.zero, Vector2.zero,
            backgroundSpriteA, BackdropColor, fitInside: false
        );
        backgroundB = CreateImage(
            "BackgroundB", root,
            Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f),
            Vector2.zero, Vector2.zero,
            backgroundSpriteB, BackdropColor, fitInside: false
        );
        backgroundA.transform.SetAsFirstSibling();
        backgroundB.transform.SetAsFirstSibling();

        BuildEnemyArea(root);
        BuildPlayerArea(root);
        BuildHandArea(root);
        BuildEndTurnArea(root);
        BuildResultLayer(root);
    }

    private void BuildEnemyArea(Transform root)
    {
        RectTransform enemyArea = CreateRect(
            "EnemyArea", root,
            new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
            new Vector2(0.5f, 0.5f), new Vector2(400f, 150f),
            new Vector2(440f, 430f)
        );

        enemyImage = CreateImage(
            "EnemyImage", enemyArea,
            new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
            new Vector2(0.5f, 0.5f), new Vector2(0f, 0f),
            new Vector2(370f, 340f),
            enemySprite, new Color(0.82f, 0.48f, 0.12f, 1f), fitInside: true
        );

        RectTransform intentRoot = CreateRect(
            "IntentRoot", enemyArea,
            new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
            new Vector2(0.5f, 0f), new Vector2(0f, 10f),
            new Vector2(150f, 126f)
        );

        intentIcon = CreateImage(
            "IntentIcon", intentRoot,
            new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
            new Vector2(0.5f, 0.5f), new Vector2(-12f, 0f),
            new Vector2(68f, 96f),
            enemyIntentSprite, new Color(0.92f, 0.22f, 0.15f, 1f), fitInside: true
        );
        intentValueText = CreateText(
            "IntentValueText", intentRoot,
            new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
            new Vector2(50f, -8f), new Vector2(68f, 48f),
            "8", 36, TextColor, TextAnchor.MiddleCenter, FontStyle.Bold
        );

        RectTransform vulnBadge = CreateTransparentRect(
            "VulnerableBadge", enemyArea,
            new Vector2(0f, 0.69f), new Vector2(0f, 0.69f),
            new Vector2(0f, 0.5f), new Vector2(20f, 0f),
            new Vector2(132f, 64f)
        );
        vulnerableBadge = vulnBadge.gameObject;
        vulnerableIcon = CreateImage(
            "VulnerableIcon", vulnBadge,
            new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
            new Vector2(0f, 0.5f), Vector2.zero,
            new Vector2(52f, 62f),
            vulnerableIconSprite, new Color(1f, 0.45f, 0.85f, 1f), fitInside: true
        );
        vulnerableText = CreateText(
            "VulnerableText", vulnBadge,
            new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
            new Vector2(58f, 0f), new Vector2(70f, 48f),
            "×2", 32, new Color(1f, 0.70f, 0.92f, 1f),
            TextAnchor.MiddleLeft, FontStyle.Bold
        );

        RectTransform enemyHud = CreateTransparentRect(
            "EnemyHud", enemyArea,
            new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
            new Vector2(0.5f, 0f), new Vector2(0f, -5f),
            new Vector2(380f, 64f)
        );
        enemyHpBarBackground = CreateImage(
            "EnemyHpBar", enemyHud,
            Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f),
            Vector2.zero, Vector2.zero,
            hpBarBackgroundSprite, new Color(0.16f, 0.17f, 0.20f, 1f), fitInside: false
        );
        enemyHpFill = CreateFill(
            "Fill", enemyHpBarBackground.transform,
            hpBarFillSprite, new Color(0.86f, 0.22f, 0.22f, 1f)
        );
        enemyHpText = CreateText(
            "EnemyHpText", enemyHud,
            Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero,
            "敌人 HP", 28, TextColor, TextAnchor.MiddleCenter, FontStyle.Bold
        );
    }

    private void BuildPlayerArea(Transform root)
    {
        RectTransform playerArea = CreateTransparentRect(
            "PlayerArea", root,
            Vector2.zero, Vector2.zero, Vector2.zero,
            new Vector2(35f, 15f), new Vector2(580f, 360f)
        );

        playerImage = CreateImage(
            "PlayerImage", playerArea,
            new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
            new Vector2(0.5f, 0.5f), new Vector2(-140f, 110f),
            new Vector2(220f, 185f),
            playerSprite, new Color(0.28f, 0.30f, 0.34f, 1f), fitInside: true
        );

        // 防御/格挡徽章紧贴血条左侧，白色数字由 Refresh 更新。
        blockBadge = CreateImage(
            "BlockBadge", playerArea,
            Vector2.zero, Vector2.zero, Vector2.zero,
            new Vector2(0f, 10f), new Vector2(60f, 76f),
            blockIconSprite, BlockFallbackColor, fitInside: true
        );
        blockValueText = CreateText(
            "BlockValueText", blockBadge.transform,
            Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero,
            "0", 38, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold
        );
        AddTextShadow(blockValueText, new Vector2(2f, -2f));

        RectTransform playerHpBar = CreateRect(
            "PlayerHpBar", playerArea,
            Vector2.zero, Vector2.zero, Vector2.zero,
            new Vector2(68f, 10f), new Vector2(380f, 64f)
        );
        playerHpBarBackground = playerHpBar.gameObject.AddComponent<Image>();
        playerHpBarBackground.sprite = hpBarBackgroundSprite;
        playerHpBarBackground.color = hpBarBackgroundSprite != null
            ? Color.white
            : new Color(0.16f, 0.17f, 0.20f, 1f);
        playerHpBarBackground.raycastTarget = false;

        playerHpFill = CreateFill(
            "Fill", playerHpBar,
            hpBarFillSprite, new Color(0.20f, 0.75f, 0.36f, 1f)
        );
        playerHpText = CreateText(
            "PlayerHpText", playerHpBar,
            Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero,
            "玩家 HP", 28, TextColor, TextAnchor.MiddleCenter, FontStyle.Bold
        );

        manaText = CreateText(
            "ManaText", playerArea,
            Vector2.zero, Vector2.zero,
            new Vector2(72f, 78f), new Vector2(250f, 42f),
            "法力  3/3", 30, new Color(0.50f, 0.82f, 1f, 1f),
            TextAnchor.MiddleLeft, FontStyle.Bold
        );
    }

    private void BuildHandArea(Transform root)
    {
        RectTransform handPanel = CreateTransparentRect(
            "HandArea", root,
            new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
            new Vector2(0.5f, 0f), new Vector2(0f, 105f),
            new Vector2(1760f, 330f)
        );
        handArea = handPanel;
        cardSlots = new CardSlotRefs[SlotCount];

        for (int i = 0; i < SlotCount; i++)
        {
            RectTransform slotRoot = CreateRect(
                $"CardSlot_{i}", handPanel,
                new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                new Vector2(0.5f, 0f), Vector2.zero,
                new Vector2(240f, 320f)
            );

            RectTransform cardBg = CreateRect(
                "CardBg", slotRoot,
                Vector2.zero, Vector2.one,
                new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero
            );
            Image bgImage = cardBg.gameObject.AddComponent<Image>();
            bgImage.preserveAspect = false;
            bgImage.raycastTarget = false;
            bgImage.color = DisabledCardColor;

            slotRoot.gameObject.SetActive(false);
            cardSlots[i] = new CardSlotRefs
            {
                root = slotRoot.gameObject,
                background = bgImage,
                costText = null,
                nameText = null,
                valueText = null
            };
        }
    }

    private void BuildEndTurnArea(Transform root)
    {
        RectTransform area = CreateTransparentRect(
            "EndTurnArea", root,
            new Vector2(1f, 0f), new Vector2(1f, 0f),
            new Vector2(1f, 0f), new Vector2(-35f, 110f),
            new Vector2(190f, 64f)
        );

        RectTransform button = CreateRect(
            "EndTurnButton", area,
            Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f),
            Vector2.zero, Vector2.zero
        );
        endTurnButton = button.gameObject.AddComponent<Image>();
        endTurnButton.color = EndTurnColor;
        endTurnButton.raycastTarget = false;

        endTurnHintText = CreateText(
            "EndTurnHintText", area,
            Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero,
            "结束回合", 27, Color.white, TextAnchor.MiddleCenter, FontStyle.Bold
        );
        AddTextShadow(endTurnHintText, new Vector2(2f, -2f));
    }

    private void BuildResultLayer(Transform root)
    {
        resultImage = CreateImage(
            "ResultImage", root,
            new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
            new Vector2(0.5f, 0.5f), new Vector2(0f, 80f),
            new Vector2(520f, 310f),
            null, Color.white, fitInside: true
        );
        resultImage.gameObject.SetActive(false);

        resultText = CreateText(
            "ResultText", root,
            new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
            new Vector2(0f, 80f), new Vector2(760f, 150f),
            string.Empty, 64, new Color(1f, 0.84f, 0.25f, 1f),
            TextAnchor.MiddleCenter, FontStyle.Bold
        );
        resultText.gameObject.SetActive(false);
    }

    // ---------- Inspector 手动层级绑定 ----------

    private bool TryBindExistingHierarchy()
    {
        if (HasCompleteReferences())
        {
            return true;
        }

        if (canvas == null)
        {
            canvas = FindFirstObjectByType<Canvas>();
        }
        if (canvas == null)
        {
            return false;
        }

        Transform root = canvas.transform;
        backgroundA ??= FindImage(root, "BackgroundA");
        backgroundB ??= FindImage(root, "BackgroundB");
        enemyImage ??= FindImage(root, "EnemyArea/EnemyImage");
        playerImage ??= FindImage(root, "PlayerArea/PlayerImage");

        intentIcon ??= FindImage(root, "EnemyArea/IntentRoot/IntentIcon");
        intentValueText ??= FindText(root, "EnemyArea/IntentRoot/IntentValueText");
        Transform vuln = FindPath(root, "EnemyArea/VulnerableBadge");
        vulnerableBadge ??= vuln != null ? vuln.gameObject : null;
        vulnerableIcon ??= FindImage(root, "EnemyArea/VulnerableBadge/VulnerableIcon");
        vulnerableText ??= FindText(root, "EnemyArea/VulnerableBadge/VulnerableText");

        enemyHpBarBackground ??= FindImage(root, "EnemyArea/EnemyHud/EnemyHpBar");
        enemyHpFill ??= FindImage(root, "EnemyArea/EnemyHud/EnemyHpBar/Fill");
        enemyHpText ??= FindText(root, "EnemyArea/EnemyHud/EnemyHpText");

        blockBadge ??= FindImage(root, "PlayerArea/BlockBadge");
        blockValueText ??= FindText(root, "PlayerArea/BlockBadge/BlockValueText");
        playerHpBarBackground ??= FindImage(root, "PlayerArea/PlayerHpBar");
        playerHpFill ??= FindImage(root, "PlayerArea/PlayerHpBar/Fill");
        playerHpText ??= FindText(root, "PlayerArea/PlayerHpBar/PlayerHpText");
        manaText ??= FindText(root, "PlayerArea/ManaText");

        handArea ??= FindPath(root, "HandArea");
        endTurnButton ??= FindImage(root, "EndTurnArea/EndTurnButton");
        endTurnHintText ??= FindText(root, "EndTurnArea/EndTurnHintText");
        resultImage ??= FindImage(root, "ResultImage");
        resultText ??= FindText(root, "ResultText");

        if (cardSlots == null || cardSlots.Length != SlotCount)
        {
            cardSlots = new CardSlotRefs[SlotCount];
        }
        for (int i = 0; i < SlotCount; i++)
        {
            if (cardSlots[i] != null && cardSlots[i].root != null)
            {
                continue;
            }

            Transform slotRoot = FindPath(root, $"HandArea/CardSlot_{i}");
            if (slotRoot == null)
            {
                continue;
            }

            cardSlots[i] = new CardSlotRefs
            {
                root = slotRoot.gameObject,
                background = FindImage(slotRoot, "CardBg"),
                costText = FindText(slotRoot, "CostText"),
                nameText = FindText(slotRoot, "NameText"),
                valueText = FindText(slotRoot, "ValueText")
            };
        }

        return HasCompleteReferences();
    }

    private bool HasCompleteReferences()
    {
        if (enemyHpBarBackground == null
            || enemyHpFill == null
            || enemyHpText == null
            || intentIcon == null
            || intentValueText == null
            || vulnerableBadge == null
            || vulnerableIcon == null
            || vulnerableText == null
            || blockBadge == null
            || blockValueText == null
            || playerHpBarBackground == null
            || playerHpFill == null
            || playerHpText == null
            || manaText == null
            || handArea == null
            || endTurnButton == null
            || endTurnHintText == null
            || resultImage == null
            || resultText == null
            || cardSlots == null
            || cardSlots.Length < SlotCount)
        {
            return false;
        }

        for (int i = 0; i < SlotCount; i++)
        {
            if (cardSlots[i] == null
                || cardSlots[i].root == null
                || cardSlots[i].background == null)
            {
                return false;
            }
        }

        return true;
    }

    // ---------- uGUI 创建辅助 ----------

    private static Image CreateImage(
        string name,
        Transform parent,
        Vector2 anchorMin,
        Vector2 anchorMax,
        Vector2 pivot,
        Vector2 anchoredPosition,
        Vector2 sizeDelta,
        Sprite sprite,
        Color fallbackColor,
        bool fitInside)
    {
        RectTransform rect = CreateRect(
            name, parent, anchorMin, anchorMax, pivot, anchoredPosition, sizeDelta
        );
        Image image = rect.gameObject.AddComponent<Image>();
        image.sprite = sprite;
        image.color = sprite != null ? Color.white : fallbackColor;
        image.preserveAspect = fitInside;
        image.raycastTarget = false;
        return image;
    }

    private static Image CreateFill(
        string name,
        Transform parent,
        Sprite sprite,
        Color fallbackColor)
    {
        RectTransform rect = CreateRect(
            name, parent,
            Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f),
            Vector2.zero, Vector2.zero
        );
        Image image = rect.gameObject.AddComponent<Image>();
        image.sprite = sprite;
        image.color = sprite != null ? Color.white : fallbackColor;
        image.raycastTarget = false;
        image.type = Image.Type.Filled;
        image.fillMethod = Image.FillMethod.Horizontal;
        image.fillOrigin = (int)Image.OriginHorizontal.Left;
        image.fillAmount = 1f;
        return image;
    }

    private static Text CreateText(
        string name,
        Transform parent,
        Vector2 anchorMin,
        Vector2 anchorMax,
        Vector2 anchoredPosition,
        Vector2 sizeDelta,
        string content,
        int fontSize,
        Color color,
        TextAnchor alignment,
        FontStyle fontStyle)
    {
        Vector2 pivot = new Vector2(
            (anchorMin.x + anchorMax.x) * 0.5f,
            (anchorMin.y + anchorMax.y) * 0.5f
        );
        RectTransform rect = CreateRect(
            name, parent, anchorMin, anchorMax, pivot, anchoredPosition, sizeDelta
        );
        Text text = rect.gameObject.AddComponent<Text>();
        text.font = GetDefaultFont();
        text.fontSize = fontSize;
        text.fontStyle = fontStyle;
        text.color = color;
        text.alignment = alignment;
        text.text = content;
        text.raycastTarget = false;
        text.horizontalOverflow = HorizontalWrapMode.Wrap;
        text.verticalOverflow = VerticalWrapMode.Overflow;
        return text;
    }

    private static void AddTextShadow(Text text, Vector2 distance)
    {
        if (text == null)
        {
            return;
        }
        Shadow shadow = text.gameObject.AddComponent<Shadow>();
        shadow.effectColor = new Color(0f, 0f, 0f, 0.9f);
        shadow.effectDistance = distance;
        shadow.useGraphicAlpha = true;
    }

    private static RectTransform CreateTransparentRect(
        string name,
        Transform parent,
        Vector2 anchorMin,
        Vector2 anchorMax,
        Vector2 pivot,
        Vector2 anchoredPosition,
        Vector2 sizeDelta)
    {
        return CreateRect(
            name, parent, anchorMin, anchorMax, pivot, anchoredPosition, sizeDelta
        );
    }

    private static RectTransform CreateRect(
        string name,
        Transform parent,
        Vector2 anchorMin,
        Vector2 anchorMax,
        Vector2 pivot,
        Vector2 anchoredPosition,
        Vector2 sizeDelta)
    {
        var go = new GameObject(name, typeof(RectTransform));
        var rect = (RectTransform)go.transform;
        rect.SetParent(parent, false);
        rect.anchorMin = anchorMin;
        rect.anchorMax = anchorMax;
        rect.pivot = pivot;
        rect.anchoredPosition = anchoredPosition;
        rect.sizeDelta = sizeDelta;
        return rect;
    }

    private static Font GetDefaultFont()
    {
        if (s_Font != null)
        {
            return s_Font;
        }

        s_Font = Font.CreateDynamicFontFromOSFont(
            new[] { "Microsoft YaHei UI", "Microsoft YaHei", "SimHei", "Arial" },
            24
        );
        if (s_Font == null)
        {
            s_Font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        }
        return s_Font;
    }

    private static Transform FindPath(Transform root, string path)
    {
        if (root == null || string.IsNullOrEmpty(path))
        {
            return null;
        }

        Transform direct = root.Find(path);
        if (direct != null)
        {
            return direct;
        }

        Transform current = root;
        foreach (string part in path.Split('/'))
        {
            Transform next = null;
            for (int i = 0; i < current.childCount; i++)
            {
                if (current.GetChild(i).name == part)
                {
                    next = current.GetChild(i);
                    break;
                }
            }
            if (next == null)
            {
                return null;
            }
            current = next;
        }
        return current;
    }

    private static Image FindImage(Transform root, string path)
    {
        Transform target = FindPath(root, path);
        return target != null ? target.GetComponent<Image>() : null;
    }

    private static Text FindText(Transform root, string path)
    {
        Transform target = FindPath(root, path);
        return target != null ? target.GetComponent<Text>() : null;
    }
}
