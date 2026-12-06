using TMPro;
using UnityEngine;
using UnityEngine.Serialization;
using UnityEngine.UI;

/// <summary>
/// ユニット/建築物パネルUI：選択対象の情報表示 + 行動ボタン
/// ユニット: 攻撃・スキル・待機・キャンセル
/// 建築物: 攻撃(攻撃型のみ)・強化ボタン + 強化コスト表示
/// </summary>
public partial class UnitPanelUI : MonoBehaviour
{
    private Sprite ownedHPBarSprite;
    private void OnDestroy() { if (ownedHPBarSprite != null) Destroy(ownedHPBarSprite); }
    [Header("左: 基本情報")]
    [SerializeField] private TextMeshProUGUI nameText;
    [SerializeField] private TextMeshProUGUI levelText;
    [SerializeField] private TextMeshProUGUI hpText;
    [FormerlySerializedAs("defText")]
    [SerializeField] private TextMeshProUGUI barrierText;

    [Header("中央: ステータス")]
    [SerializeField] private TextMeshProUGUI atkText;
    [SerializeField] private TextMeshProUGUI kindText;
    [SerializeField] private TextMeshProUGUI passiveText;

    [Header("右: 行動ボタン")]
    [SerializeField] private Button attackButton;
    [SerializeField] private Button skillButton;
    [SerializeField] private Button waitButton;
    [SerializeField] private Button cancelButton;

    [Header("強化UI（動的生成）")]
    private Button upgradeButton;
    private TextMeshProUGUI upgradeCostText;
    private GameObject upgradeArea;

    [Header("破壊UI（動的生成）")]
    private Button destroyButton;
    private GameObject destroyArea;

    [Header("参照")]
    [FormerlySerializedAs("turnGenerater")]
    [SerializeField] private TurnGenerator turnGenerator;
    [SerializeField] private APSystem apSystem;
    private FactionState factionState;
    private UIBuilder actionMenus;

    [Header("パネル本体")]
    [SerializeField] private CanvasGroup canvasGroup;
    [SerializeField] private GameObject panelRoot;

    public static Status SelectedStatus { get; private set; }
    private Status currentUnit;
    private bool inspectionOnly;
    public void ShowInspection(Status unit) { Show(unit); inspectionOnly = true; Refresh(); }
    private bool isBuilding;
    private bool previewOnly;
    private float nextRefresh;
    private TextMeshProUGUI previewHint;
    private TextMeshProUGUI headingText;
    private Image headingAccent;
    private const float RefreshInterval = 0.15f;
    private readonly System.Collections.Generic.Dictionary<Button, TextMeshProUGUI> buttonLabels =
        new System.Collections.Generic.Dictionary<Button, TextMeshProUGUI>();
    private void LateUpdate()
    {
        if (currentUnit == null || !currentUnit.IsAlive)
        {
            if (canvasGroup != null && canvasGroup.alpha > 0) Hide();
            return;
        }
        if (Time.unscaledTime >= nextRefresh)
        {
            Refresh();
        }
    }
    public bool HasSelection => currentUnit != null && !previewOnly;

    public void Preview(Status unit)
    {
        if (HasSelection) return;
        if (unit == null) { Hide(); return; }
        if (previewOnly && currentUnit == unit) return;
        currentUnit = unit;
        previewOnly = true;
        isBuilding = unit.type == Type.Building || unit.type == Type.Wall;
        SetVisible(true);
        Refresh();
        canvasGroup.interactable = false;
        canvasGroup.blocksRaycasts = false;
    }

    // HPバー（動的生成）
    private Image hpBarFill;
    private Image barrierBarFill;

    private void Awake()
    {
        if (canvasGroup == null)
            canvasGroup = GetComponent<CanvasGroup>();
        if (panelRoot == null)
            panelRoot = gameObject;

        AutoFindChildren();
        headingText = FindTMP("StatusHeadingText");
        headingAccent = transform.Find("StatusHeading/TopBorder")?.GetComponent<Image>();
        AutoFindReferences();
        BuildUpgradeUI();
        BuildDestroyUI();
        BuildHPBar();
        BuildBarrierBar();
        BuildSpecialControls();
        previewHint = UIFactory.CreateTMP("PreviewHint", transform.Find("RightCommands"),
            "プレビュー\nクリックで選択", BrandGuide.FontHud, UIFactory.LoadDefaultFont());
        UIFactory.StretchFill(previewHint.rectTransform);
        previewHint.color = BrandGuide.TextSecondary;
        previewHint.raycastTarget = false;
        previewHint.gameObject.SetActive(false);

        Hide();
    }

    // --------------------------------------------------
    //  HPバーの動的生成（HPテキスト直下の細いゲージ）
    // --------------------------------------------------
    private void BuildHPBar()
    {
        if (hpText == null) return;

        var barBg = new GameObject("HPBarBg", typeof(RectTransform));
        barBg.transform.SetParent(hpText.transform, false);
        var bgImg = barBg.AddComponent<Image>();
        bgImg.color = new Color(0.15f, 0.15f, 0.15f, 0.9f);
        bgImg.raycastTarget = false;
        var bgRT = barBg.GetComponent<RectTransform>();
        bgRT.anchorMin = new Vector2(0, 0);
        bgRT.anchorMax = new Vector2(1, 0);
        bgRT.pivot = new Vector2(0.5f, 0);
        bgRT.offsetMin = new Vector2(0, 0);
        bgRT.offsetMax = new Vector2(0, 6);

        var barFillGo = new GameObject("HPBarFill", typeof(RectTransform));
        barFillGo.transform.SetParent(barBg.transform, false);
        hpBarFill = barFillGo.AddComponent<Image>();
        hpBarFill.raycastTarget = false;
        hpBarFill.type = Image.Type.Filled;
        hpBarFill.fillMethod = Image.FillMethod.Horizontal;
        hpBarFill.fillOrigin = 0;
        // Filled タイプには sprite が必要なため白テクスチャを生成
        var white = Texture2D.whiteTexture;
        ownedHPBarSprite = Sprite.Create(white,
            new Rect(0, 0, white.width, white.height), new Vector2(0.5f, 0.5f));
        hpBarFill.sprite = ownedHPBarSprite;
        var fillRT = barFillGo.GetComponent<RectTransform>();
        fillRT.anchorMin = Vector2.zero;
        fillRT.anchorMax = Vector2.one;
        fillRT.offsetMin = new Vector2(1, 1);
        fillRT.offsetMax = new Vector2(-1, -1);
    }

    /// <summary>HPバーの量と色を更新する</summary>
    private void UpdateHPBar(float ratio)
    {
        if (hpBarFill == null) return;
        hpBarFill.fillAmount = Mathf.Clamp01(ratio);
        hpBarFill.color = BrandGuide.HPColor(ratio);
    }

    private void BuildBarrierBar()
    {
        if (barrierText == null || ownedHPBarSprite == null) return;
        var background = new GameObject("BarrierBarBg", typeof(RectTransform), typeof(Image));
        background.transform.SetParent(barrierText.transform, false);
        background.GetComponent<Image>().color = new Color(.15f, .15f, .15f, .9f);
        background.GetComponent<Image>().raycastTarget = false;
        var rect = background.GetComponent<RectTransform>();
        rect.anchorMin = Vector2.zero; rect.anchorMax = new Vector2(1, 0);
        rect.pivot = new Vector2(.5f, 0);
        rect.offsetMin = Vector2.zero; rect.offsetMax = new Vector2(0, 6);
        var fill = new GameObject("BarrierBarFill", typeof(RectTransform), typeof(Image));
        fill.transform.SetParent(background.transform, false);
        barrierBarFill = fill.GetComponent<Image>();
        barrierBarFill.sprite = ownedHPBarSprite;
        barrierBarFill.type = Image.Type.Filled;
        barrierBarFill.fillMethod = Image.FillMethod.Horizontal;
        barrierBarFill.color = BrandGuide.FeedbackShield;
        barrierBarFill.raycastTarget = false;
        var fillRect = fill.GetComponent<RectTransform>();
        fillRect.anchorMin = Vector2.zero; fillRect.anchorMax = Vector2.one;
        fillRect.offsetMin = Vector2.one; fillRect.offsetMax = -Vector2.one;
        background.SetActive(false);
    }

    private void UpdateBarrierBar()
    {
        if (barrierBarFill == null) return;
        bool visible = BarrierSystem.UsesBarrier(currentUnit);
        if (barrierText != null)
        {
            barrierText.gameObject.SetActive(visible);
            barrierText.text = visible ? $"バリア  <b>{currentUnit.Barrier}</b>/{currentUnit.MaxBarrier}" : "";
        }
        barrierBarFill.transform.parent.gameObject.SetActive(visible);
        barrierBarFill.fillAmount = visible && currentUnit.MaxBarrier > 0
            ? Mathf.Clamp01((float)currentUnit.Barrier / currentUnit.MaxBarrier) : 0;
    }

    private void AutoFindChildren()
    {
        if (nameText == null) nameText = FindTMP("NameText");
        if (levelText == null) levelText = FindTMP("LevelText");
        if (hpText == null) hpText = FindTMP("HPText");
        if (atkText == null) atkText = FindTMP("ATKText");
        if (barrierText == null) barrierText = FindTMP("BarrierText") ?? FindTMP("DEFText");
        if (kindText == null) kindText = FindTMP("KindText");
        if (passiveText == null) passiveText = FindTMP("PassiveText");
        if (attackButton == null) attackButton = FindButton("AttackBtn");
        if (skillButton == null) skillButton = FindButton("SkillBtn");
        if (waitButton == null) waitButton = FindButton("WaitBtn");
        if (cancelButton == null) cancelButton = FindButton("CancelBtn");
        if (barrierText != null && hpText != null)
        {
            // Older panel prefabs stored this reference in the former middle stat row.
            barrierText.name = "BarrierText";
            barrierText.transform.SetParent(hpText.transform.parent, false);
            UIFactory.SetAnchors(barrierText, 0, 0, 1, .30f);
            barrierText.fontSize = 26;
            barrierText.enableAutoSizing = true;
            barrierText.fontSizeMin = 21; barrierText.fontSizeMax = 26;
        }
        if (nameText != null) UIFactory.SetAnchors(nameText, 0, .76f, 1, 1);
        if (levelText != null) UIFactory.SetAnchors(levelText, 0, .60f, 1, .76f);
        if (hpText != null) UIFactory.SetAnchors(hpText, 0, .30f, 1, .60f);
    }

    private void AutoFindReferences()
    {
        if (actionMenus == null) actionMenus = Object.FindFirstObjectByType<UIBuilder>();
        if (turnGenerator == null)
            turnGenerator = Object.FindFirstObjectByType<TurnGenerator>();
        if (apSystem == null)
            apSystem = Object.FindFirstObjectByType<APSystem>();
        if (factionState == null)
            factionState = Object.FindFirstObjectByType<FactionState>();
    }

    private TextMeshProUGUI FindTMP(string childName)
    {
        foreach (var tmp in GetComponentsInChildren<TextMeshProUGUI>(true))
            if (tmp.gameObject.name == childName) return tmp;
        return null;
    }

    private Button FindButton(string childName)
    {
        foreach (var btn in GetComponentsInChildren<Button>(true))
            if (btn.gameObject.name == childName) return btn;
        return null;
    }

    // --------------------------------------------------
    //  強化UIの動的生成
    // --------------------------------------------------
    private void BuildUpgradeUI()
    {
        // パネル本体の直下に強化エリアを生成（中央統計の下に配置）
        Transform parent = transform.Find("RightCommands");

        // 強化エリア（パネル下部に配置）
        upgradeArea = new GameObject("UpgradeArea", typeof(RectTransform));
        upgradeArea.transform.SetParent(parent, false);
        var areaRT = upgradeArea.GetComponent<RectTransform>();
        areaRT.anchorMin = new Vector2(0, 0.31f);
        areaRT.anchorMax = new Vector2(1, 0.70f);
        areaRT.offsetMin = new Vector2(4, 4);
        areaRT.offsetMax = new Vector2(-4, -2);

        // 強化ボタン
        var btnGo = new GameObject("UpgradeBtn", typeof(RectTransform));
        btnGo.transform.SetParent(upgradeArea.transform, false);
        var btnImg = btnGo.AddComponent<Image>();
        btnImg.color = BrandGuide.BtnUpgrade;
        upgradeButton = btnGo.AddComponent<Button>();
        BrandGuide.ApplyButtonStyle(upgradeButton, BrandGuide.BtnUpgrade);
        var btnRT = btnGo.GetComponent<RectTransform>();
        btnRT.anchorMin = new Vector2(0, 0);
        btnRT.anchorMax = new Vector2(0.34f, 1);
        btnRT.offsetMin = Vector2.zero;
        btnRT.offsetMax = Vector2.zero;

        var btnLabel = new GameObject("Label", typeof(RectTransform));
        btnLabel.transform.SetParent(btnGo.transform, false);
        var btnTMP = btnLabel.AddComponent<TextMeshProUGUI>();
        btnTMP.text = "強化";
        btnTMP.fontSize = BrandGuide.FontHud;
        btnTMP.alignment = TextAlignmentOptions.Center;
        btnTMP.color = GameUITheme.ButtonInk;
        btnTMP.font = UIFactory.LoadDefaultFont();
        btnTMP.raycastTarget = false;
        var lblRT = btnLabel.GetComponent<RectTransform>();
        lblRT.anchorMin = Vector2.zero;
        lblRT.anchorMax = Vector2.one;
        lblRT.offsetMin = Vector2.zero;
        lblRT.offsetMax = Vector2.zero;

        upgradeButton.onClick.AddListener(OnClickUpgrade);

        // コスト表示
        var costGo = new GameObject("UpgradeCost", typeof(RectTransform));
        costGo.transform.SetParent(upgradeArea.transform, false);
        upgradeCostText = costGo.AddComponent<TextMeshProUGUI>();
        upgradeCostText.fontSize = 22;
        upgradeCostText.enableAutoSizing = true;
        upgradeCostText.fontSizeMin = 16; upgradeCostText.fontSizeMax = 22;
        upgradeCostText.raycastTarget = false;
        upgradeCostText.alignment = TextAlignmentOptions.MidlineLeft;
        upgradeCostText.color = BrandGuide.TextSecondary;
        upgradeCostText.textWrappingMode = TMPro.TextWrappingModes.Normal;
        var costRT = costGo.GetComponent<RectTransform>();
        costRT.anchorMin = new Vector2(0.36f, 0);
        costRT.anchorMax = new Vector2(1, 1);
        costRT.offsetMin = new Vector2(4, 0);
        costRT.offsetMax = Vector2.zero;

        upgradeArea.SetActive(false);
    }

    // --------------------------------------------------
    //  破壊UIの動的生成
    // --------------------------------------------------
    private void BuildDestroyUI()
    {
        Transform parent = transform.Find("RightCommands");

        // 破壊エリア（右コマンドエリアの下半分に配置）
        destroyArea = new GameObject("DestroyArea", typeof(RectTransform));
        destroyArea.transform.SetParent(parent, false);
        var areaRT = destroyArea.GetComponent<RectTransform>();
        areaRT.anchorMin = new Vector2(0, 0);
        areaRT.anchorMax = new Vector2(1, 0.26f);
        areaRT.offsetMin = new Vector2(4, 8);
        areaRT.offsetMax = new Vector2(-10, -2);

        // 破壊ボタン
        var btnGo = new GameObject("DestroyBtn", typeof(RectTransform));
        btnGo.transform.SetParent(destroyArea.transform, false);
        var btnImg = btnGo.AddComponent<Image>();
        btnImg.color = BrandGuide.BtnDestroy;
        destroyButton = btnGo.AddComponent<Button>();
        BrandGuide.ApplyButtonStyle(destroyButton, BrandGuide.BtnDestroy);
        var btnRT = btnGo.GetComponent<RectTransform>();
        btnRT.anchorMin = Vector2.zero;
        btnRT.anchorMax = Vector2.one;
        btnRT.offsetMin = Vector2.zero;
        btnRT.offsetMax = Vector2.zero;

        var btnLabel = new GameObject("Label", typeof(RectTransform));
        btnLabel.transform.SetParent(btnGo.transform, false);
        var btnTMP = btnLabel.AddComponent<TextMeshProUGUI>();
        btnTMP.text = "破壊";
        btnTMP.fontSize = BrandGuide.FontHud;
        btnTMP.alignment = TextAlignmentOptions.Center;
        btnTMP.color = GameUITheme.ButtonInk;
        btnTMP.font = UIFactory.LoadDefaultFont();
        btnTMP.raycastTarget = false;
        var lblRT = btnLabel.GetComponent<RectTransform>();
        lblRT.anchorMin = Vector2.zero;
        lblRT.anchorMax = Vector2.one;
        lblRT.offsetMin = Vector2.zero;
        lblRT.offsetMax = Vector2.zero;

        destroyButton.onClick.AddListener(OnClickDestroy);
        destroyArea.SetActive(false);
    }

    // --------------------------------------------------
    //  外部から呼ぶ: 選択時
    // --------------------------------------------------
    public void Show(Status unit)
    {
        if (unit == null) return;
        currentUnit = unit;
        SelectedStatus = unit;
        inspectionOnly = false;
        previewOnly = false;
        isBuilding = (unit.type == Type.Building || unit.type == Type.Wall);
        SetVisible(true);
        Refresh();
    }

    public void Hide()
    {
        if (currentUnit == null && canvasGroup != null && canvasGroup.alpha == 0) return;
        if (SelectedStatus == currentUnit) SelectedStatus = null;
        currentUnit = null;
        inspectionOnly = false;
        previewOnly = false;
        isBuilding = false;
        SetVisible(false);
        if (previewHint != null) previewHint.gameObject.SetActive(false);
    }

    // --------------------------------------------------
    //  表示更新
    // --------------------------------------------------
    public void Refresh()
    {
        if (currentUnit == null) return;
        nextRefresh = Time.unscaledTime + RefreshInterval;

        RefreshHeading();
        if (isBuilding)
            RefreshBuilding();
        else
            RefreshUnit();
        RefreshSpecialControls();
        if (previewHint != null) {
            previewHint.gameObject.SetActive(previewOnly || inspectionOnly);
            previewHint.text = inspectionOnly ? "敵ターン：確認のみ\n青：移動範囲　赤：攻撃範囲" : "プレビュー\nクリックで選択";
        }
        if (previewOnly || inspectionOnly)
        {
            SetButtonVisible(attackButton, false);
            SetButtonVisible(skillButton, false);
            SetButtonVisible(waitButton, false);
            SetButtonVisible(cancelButton, false);
            upgradeArea.SetActive(false);
            destroyArea.SetActive(false);
        }
    }

    private void RefreshHeading()
    {
        if (headingText == null) return;
        string team = currentUnit.team switch
        {
            Team.Player => "味方", Team.Enemy => "敵軍", Team.Monster => "魔物",
            Team.Intruder => "乱入者", Team.Obstacle => "強敵", _ => "中立"
        };
        team = GameAuthoringRules.FactionName(currentUnit.team, team);
        string mode = previewOnly ? "プレビュー" : "選択中";
        if (!previewOnly && turnGenerator != null && turnGenerator.Context.SelectUnit == currentUnit
            && turnGenerator.CurrentState is PlayerAttack attack)
            mode = attack.attackmode == PlayerMove.AttackMode.Skill ? "スキル対象を選択" : "攻撃対象を選択";
        headingText.text = $"{team}  /  {(isBuilding ? "施設" : "ユニット")}    ・    {mode}";
        headingText.color = GameAuthoringRules.FactionColor(currentUnit.team, currentUnit.team == Team.Player ? BrandGuide.TeamPlayer : BrandGuide.TextPrimary);
        if (headingAccent != null) headingAccent.color = GameAuthoringRules.FactionColor(currentUnit.team, currentUnit.team == Team.Player
            ? BrandGuide.TeamPlayer : BrandGuide.TeamEnemy);
    }

    private void RefreshUnit()
    {
        // 左: 基本情報
        string nCol = ColorUtility.ToHtmlStringRGB(BrandGuide.TeamPlayer);
        string sCol = ColorUtility.ToHtmlStringRGB(BrandGuide.TeamEnemy);
        string dirMark = currentUnit.direction == Direction.N ? $" <color=#{nCol}>▲N</color>" : $" <color=#{sCol}>▼S</color>";
        if (nameText != null) nameText.text = KindNameJP.Get(currentUnit) + dirMark;
        if (hpText != null)
        {
            float hpRatio = currentUnit.MaxHP > 0 ? (float)currentUnit.HP / currentUnit.MaxHP : 0f;
            string hpColor = BrandGuide.HPColorHex(hpRatio);
            hpText.text = $"HP <color={hpColor}><b>{currentUnit.HP}</b></color>/{currentUnit.MaxHP}";
            UpdateHPBar(hpRatio);
        }

        SetUnitInformationLayout(false);
        RefreshCombatTimeline();
        // 中央: ステータス
        if (atkText != null)
        {
            int percent = Mathf.RoundToInt((CampaignRewards.UnitBonus(currentUnit, false) - 1f) * 100f);
            atkText.text = "攻撃力  <b>" + currentUnit.ATK + "</b>" + (percent > 0 ? $"　+{percent}%" : "");
        }
        UpdateBarrierBar();
        if (kindText != null)
        {
            // スキル名を表示
            if (currentUnit.AssignedSkillId >= 0 && SkillData.Table.ContainsKey(currentUnit.AssignedSkillId))
            {
                var skill = SkillData.Table[currentUnit.AssignedSkillId];
                kindText.text = skill.Name;
            }
            else
            {
                kindText.text = "";
            }
        }
        if (passiveText != null)
        {
            if (effectIcons == null && GameIconCatalog.Get("debuff.Poison") != null)
                effectIcons = EffectIconStrip.Create(passiveText);
            if (effectIcons != null) effectIcons.Refresh(currentUnit);
            passiveText.text = effectIcons != null && effectIcons.HasEffects ? "" : BuildEffectString(currentUnit);
        }

        // Hover previews never activate command controls, even for a single refresh.
        if (previewOnly) return;
        UIFactory.SetAnchors(attackButton.GetComponent<RectTransform>(), 0, 0.5f,
            currentUnit.AssignedSkillId >= 0 ? 0.5f : 1, 1);
        UIFactory.SetAnchors(cancelButton.GetComponent<RectTransform>(), 0.5f, 0, 1, 0.5f);
        // 敵ユニットは情報のみ表示（操作ボタン非表示）
        bool isPlayer = currentUnit.team == Team.Player;
        SetButtonVisible(attackButton, isPlayer && BoardActionProfile.For(currentUnit)?.CanAttack != false);
        SetButtonVisible(skillButton, isPlayer && currentUnit.AssignedSkillId >= 0);
        SetButtonVisible(waitButton, isPlayer);
        SetButtonVisible(cancelButton, true);
        if (upgradeArea != null) upgradeArea.SetActive(false);
        if (destroyArea != null) destroyArea.SetActive(false);

        if (isPlayer) UpdateUnitButtons();
    }

    private EffectIconStrip effectIcons;
    private static string BuildEffectString(Status unit)
    {
        var parts = new System.Collections.Generic.List<string>();
        if (unit.ShieldTurns > 0) parts.Add($"完全防御({unit.ShieldTurns})");
        if (unit.ActiveEffects != null) foreach (var e in unit.ActiveEffects)
        {
            if (e.debuffType == StatusEffectType.ArmorBreak || e.buffType == BuffType.Defensive) continue;
            if (e.IsDebuff)
                parts.Add($"{SpecialSkillPresentation.DebuffName(e.debuffType)}({e.remainingTurns})");
            else if (e.IsBuff)
                parts.Add($"{SpecialSkillPresentation.BuffName(e.buffType)}({e.remainingTurns})");
        }
        return parts.Count <= 2 ? string.Join("　", parts) : string.Join("　", parts.GetRange(0, 2)) + $"　+{parts.Count - 2}";
    }

    // Unit and facility reuse this panel. Reflow both ways so a hidden unit level
    // neither leaves an empty row nor leaks the previous building's upgrade text.
    private void SetUnitInformationLayout(bool building)
    {
        if (levelText != null)
        {
            levelText.gameObject.SetActive(building);
            if (!building) levelText.text = string.Empty;
        }
        if (nameText != null) UIFactory.SetAnchors(nameText, 0, building ? .76f : .68f, 1, 1);
        if (hpText != null) UIFactory.SetAnchors(hpText, 0, .30f, 1, building ? .60f : .68f);
        if (kindText != null)
        {
            // Facilities use the otherwise empty ability rows for their compact production explanation.
            UIFactory.SetAnchors(kindText, 0, building ? 0 : .40f, 1,
                building && currentUnit != null && currentUnit.ATK <= 0 ? 1 : .70f);
            kindText.enableAutoSizing = building;
            kindText.fontSizeMin = 18; kindText.fontSizeMax = BrandGuide.FontHudCaption;
            if (!building) kindText.fontSize = BrandGuide.FontHudCaption;
            kindText.alignment = building ? TextAlignmentOptions.TopLeft : TextAlignmentOptions.Center;
        }
        if (passiveText != null) passiveText.gameObject.SetActive(!building);
    }

    private void RefreshBuilding()
    {
        var facility = currentUnit.facilityKind;
        string displayName = FacilityData.DisplayName(currentUnit);

        // 左: 基本情報
        if (nameText != null) nameText.text = displayName;
        SetUnitInformationLayout(true);
        if (levelText != null) levelText.text = "強化段階 " + currentUnit.Level;
        if (hpText != null)
        {
            float hpRatio = currentUnit.MaxHP > 0 ? (float)currentUnit.HP / currentUnit.MaxHP : 1f;
            string hpColor = BrandGuide.HPColorHex(hpRatio);
            hpText.text = $"HP <color={hpColor}><b>{currentUnit.HP}</b></color>/{currentUnit.MaxHP}";
            UpdateHPBar(hpRatio);
        }

        // 中央: ステータス
        if (atkText != null) atkText.text = currentUnit.ATK > 0 ? "攻撃力  <b>" + currentUnit.ATK + "</b>" : "";
        UpdateBarrierBar();

        // 効果説明
        if (kindText != null)
            kindText.text = BuildingEffectText(currentUnit, turnGenerator?.Systems.TerritorySystem
                ?? turnGenerator?.Systems.BuildSystem?.Territory);
        RefreshBoundaryDanger();
        if (passiveText != null)
            passiveText.text = "";

        if (previewOnly) return;
        // 建築物用ボタン表示
        bool isOffensive = FacilityData.HasAuthoredRecipe(currentUnit) ? currentUnit.ATK > 0 && (BoardActionProfile.For(currentUnit)?.CanAttack ?? true) : FacilityData.IsOffensive(facility);
        SetButtonVisible(attackButton, isOffensive && currentUnit.team == Team.Player);
        SetButtonVisible(cancelButton, true);
        UIFactory.SetAnchors(attackButton.GetComponent<RectTransform>(), 0, 0.76f, 0.5f, 1);
        UIFactory.SetAnchors(cancelButton.GetComponent<RectTransform>(), 0.5f, 0.76f, 1, 1);
        SetButtonVisible(skillButton, false);
        SetButtonVisible(waitButton, false);

        if (isOffensive && attackButton != null)
            attackButton.interactable = true;

        // 強化UI
        UpdateUpgradeUI();

        // 破壊UI（Player建築物のみ表示、クリスタルは除外）
        if (destroyArea != null)
        {
            bool showDestroy = currentUnit.team == Team.Player
                && currentUnit.kind != Kind.Crystal;
            destroyArea.SetActive(showDestroy);
        }
    }

    private void UpdateUnitButtons()
    {
        if (currentUnit == null) return;

        bool canAttack = !StatusEffectSystem.IsStunned(currentUnit) && apSystem != null
            && apSystem.CanAct(Team.Player, APSystem.ActionType.Attack, currentUnit);
        var liveClock=turnGenerator?.Simultaneous;
        if(liveClock?.Enabled==true && (liveClock.IsWindingUp(currentUnit) || liveClock.AttackCooldownRemaining(currentUnit)>0
            || liveClock.PostMoveAttackDelayRemaining(currentUnit)>0)) canAttack=false;

        if (attackButton != null)
        {
            attackButton.interactable = canAttack;
            string label=liveClock?.Enabled==true && liveClock.IsWindingUp(currentUnit) ? "攻撃準備中"
                : SummonTurnRules.AttackLocked(currentUnit) ? (liveClock?.Enabled==true ? $"出撃待機 {liveClock.SummonAttackLockRemaining(currentUnit):0.0}s" : "次ターンから攻撃")
                : liveClock?.Enabled==true && liveClock.AttackCooldownRemaining(currentUnit)>0 ? $"攻撃待機 {liveClock.AttackCooldownRemaining(currentUnit):0.0}s"
                : NormalAttackTurnRules.Exhausted(currentUnit) ? "通常攻撃済み" : turnGenerator != null && turnGenerator.CurrentState is PlayerAttack attack && attack.attackmode == PlayerMove.AttackMode.Normal ? "攻撃モード" : "攻撃 <size=70%>[1]</size>";
            UpdateButtonLabel(attackButton,label,apSystem != null ? apSystem.CalcCost(APSystem.ActionType.Attack,currentUnit) : APSystem.BaseAttackCost,canAttack);
        }
        if (skillButton != null)
        {
            bool hasSkill = currentUnit.AssignedSkillId >= 0;
            int skillCost = 0;
            bool canSkill = false;
            if (hasSkill && SkillData.Table.TryGetValue(currentUnit.AssignedSkillId, out var skill))
            {
                skillCost = skill.APCost;
                canSkill = !SummonTurnRules.SkillBlocked(currentUnit, skill) && !StatusEffectSystem.IsStunned(currentUnit) && apSystem != null && apSystem.CanUseSkill(Team.Player, skillCost);
            }
            skillButton.interactable = canSkill;
            UpdateButtonLabel(skillButton, turnGenerator != null && turnGenerator.CurrentState is PlayerAttack skillAttack && skillAttack.attackmode == PlayerMove.AttackMode.Skill ? "スキルモード" : "スキル <size=70%>[2]</size>", skillCost, canSkill);
        }
        if (waitButton != null)
        {
            bool engineer = currentUnit.kind == Kind.Engineer;
            waitButton.interactable = !engineer || CanIssueCommand() && !turnGenerator.DeveloperPlayerAIEnabled;
            UpdateButtonLabel(waitButton, engineer ? "建築\n<size=75%>資源費2倍</size>" : "待機", 0, true);
            var oldWaitIcon = waitButton.transform.Find("ThemeIcon");
            if (oldWaitIcon != null) oldWaitIcon.gameObject.SetActive(!engineer);
            if (buttonLabels.TryGetValue(waitButton, out var waitLabel) && waitLabel != null)
                waitLabel.rectTransform.offsetMin = new Vector2(engineer ? 0 : oldWaitIcon != null ? 52 : 0, 0);
        }
    }

    /// <summary>ボタンラベルにAP消費量を付加し、不足時は色を変える</summary>
    private void UpdateButtonLabel(Button btn, string baseName, int apCost, bool canAfford)
    {
        if (!buttonLabels.TryGetValue(btn, out var label) || label == null)
        {
            label = btn.GetComponentInChildren<TextMeshProUGUI>(true);
            buttonLabels[btn] = label;
        }
        if (label == null) return;
        if (apCost > 0)
            label.text = $"{baseName}\n<size=90%><color={(GameUITheme.Current != null ? (canAfford ? "#D5EBB8" : "#FFD0A0") : BrandGuide.APCostColorHex(canAfford))}>AP{apCost}</color></size>";
        else
            label.text = baseName;
    }

    private void UpdateUpgradeUI()
    {
        if (upgradeArea == null) return;
        if (currentUnit == null || !isBuilding || currentUnit.team != Team.Player)
        {
            upgradeArea.SetActive(false);
            return;
        }

        var facility = currentUnit.facilityKind;
        int currentLevel = Mathf.Max(1, currentUnit.Level);
        int maxLevel = FacilityData.GetMaxLevel(currentUnit);

        if (currentLevel >= maxLevel)
        {
            upgradeArea.SetActive(false);
            return;
        }

        upgradeArea.SetActive(true);
        var nextData = FacilityData.GetLevel(currentUnit, currentLevel + 1);

        // コスト文字列を構築
        string costStr = FormatUpgradeCost(nextData.UpgradeCost, nextData.UpgradeAP);
        if (upgradeCostText != null)
            upgradeCostText.text = costStr;

        // 強化可否
        if (upgradeButton != null)
        {
            var factionState = GetFactionState();
            bool canUpgrade = factionState != null &&
                FacilityData.CanUpgrade(
                    factionState.PlayerResources,
                    factionState.GetAP(Team.Player),
                    currentUnit, currentLevel);
            upgradeButton.interactable = canUpgrade;

            var img = upgradeButton.GetComponent<Image>();
            if (img != null)
                img.color = canUpgrade
                    ? BrandGuide.BtnUpgrade
                    : BrandGuide.BtnDisabled;
        }
    }

    // --------------------------------------------------
    //  ボタン OnClick()
    // --------------------------------------------------
    private bool CanIssueCommand()
    {
        return turnGenerator != null && !previewOnly && !inspectionOnly && currentUnit != null && currentUnit.team == Team.Player
            && turnGenerator.Context.SelectUnit == currentUnit
            && (turnGenerator.CurrentState is PlayerMove || turnGenerator.CurrentState is PlayerAttack);
    }

    public void OnClickAttack()
    {
        if (turnGenerator == null) return;
        if (!CanIssueCommand()) return;
        turnGenerator.Context.QueueUICommand(GameContext.UICommand.Attack);
    }

    public void OnClickSkill()
    {
        if (turnGenerator == null) return;
        if (!CanIssueCommand()) return;
        turnGenerator.Context.QueueUICommand(GameContext.UICommand.Skill);
    }

    public void OnClickWait()
    {
        if (!CanIssueCommand()) return;
        if (currentUnit.kind == Kind.Engineer)
        {
            OnClickEngineerBuild();
            return;
        }
        // Wait = このユニットのアクションを終了して選択解除。右クリック（Cancel）と同等。
        if (turnGenerator != null)
            turnGenerator.Context.QueueUICommand(GameContext.UICommand.Cancel);
        Hide();
    }

    public void OnClickEngineerBuild()
    {
        if (!CanIssueCommand() || currentUnit.kind != Kind.Engineer || !currentUnit.IsAlive
            || turnGenerator.DeveloperPlayerAIEnabled) return;
        var engineer = currentUnit;
        // Use the normal cancellation transition, retaining the selected engineer.
        if (turnGenerator.CurrentState is PlayerAttack attack)
        {
            attack.Reset();
            turnGenerator.ChangeState(attack.move);
        }
        if (actionMenus == null) actionMenus = Object.FindFirstObjectByType<UIBuilder>();
        if (actionMenus == null || !actionMenus.OpenEngineerBuildPanel(engineer))
            ToastMessageUI.Show("工兵の建築メニューを開けません", ToastMessageUI.MessageType.Warning);
    }

    public void OnClickCancel()
    {
        if (turnGenerator == null) return;
        turnGenerator.Context.QueueUICommand(GameContext.UICommand.Cancel);
        Hide();
    }

    public void OnClickUpgrade()
    {
        if (!CanIssueCommand() || !isBuilding) return;
        if (turnGenerator == null || turnGenerator.Systems.BuildSystem == null) return;

        if (turnGenerator.Systems.BuildSystem.TryUpgrade(currentUnit))
        {
            Refresh();
        }
    }

    public void OnClickDestroy()
    {
        if (!CanIssueCommand() || !isBuilding) return;
        if (turnGenerator == null) return;

        var subCrystalSystem = turnGenerator.Systems.SubCrystalSystem;
        if (subCrystalSystem == null) return;

        subCrystalSystem.DestroyBuilding(currentUnit);
        Hide();
    }

    // --------------------------------------------------
    //  ヘルパー
    // --------------------------------------------------
    private void SetVisible(bool visible)
    {
        if (panelRoot != null)
            panelRoot.SetActive(visible);

        if (canvasGroup != null)
        {
            canvasGroup.alpha = visible ? 1f : 0f;
            canvasGroup.interactable = visible;
            canvasGroup.blocksRaycasts = visible;
        }
    }

    private void SetButtonVisible(Button btn, bool visible)
    {
        if (btn != null) btn.gameObject.SetActive(visible);
    }

    private FactionState GetFactionState()
    {
        if (factionState == null)
            factionState = Object.FindFirstObjectByType<FactionState>();
        return factionState;
    }

    private static string FormatUpgradeCost(FacilityData.ResourceCost cost, int ap)
    {
        var parts = new System.Collections.Generic.List<string>();
        if (cost.Wood > 0) parts.Add($"木{cost.Wood}");
        if (cost.Stone > 0) parts.Add($"石{cost.Stone}");
        if (cost.Iron > 0) parts.Add($"鉄{cost.Iron}");
        if (cost.MagicOre > 0) parts.Add($"魔{cost.MagicOre}");
        if (cost.Water > 0) parts.Add($"水{cost.Water}");
        if (cost.Citizen > 0) parts.Add($"民{cost.Citizen}");
        if (ap > 0) parts.Add($"AP{ap}");
        return string.Join(" ", parts);
    }

    // The selected building uses the very same position-dependent recipe as production and AI forecasting.
    private static string BuildingEffectText(Status building, TerritorySystem territory)
    {
        var original = FacilityData.GetLevel(building, building.Level);
        var data = FacilityData.GetProductionLevel(building, building.Level, territory);
        bool rare = FacilityData.HasRareOreOutput(original);
        var parts = new System.Collections.Generic.List<string>();
        if (rare) parts.Add(building.BuildingOperationAvailable ? "採掘：稼働" : "採掘：維持費不足で停止");
        if (!data.Input.IsEmpty) parts.Add("生産時消費: " + FormatProduction(data.Input));
        if (!data.Output.IsEmpty) parts.Add(FacilityData.ProductionInterval(data) + "ターンごと生産: " + FormatProduction(data.Output));
        if (data.BonusChance1 > 0 && !data.BonusOutput1.IsEmpty)
            parts.Add("確率生産: " + FormatProduction(data.BonusOutput1) + "（" + (data.BonusChance1 * 100).ToString("0.#") + "%）");
        if (data.BonusChance2 > 0 && !data.BonusOutput2.IsEmpty)
            parts.Add("確率生産: " + FormatProduction(data.BonusOutput2) + "（" + (data.BonusChance2 * 100).ToString("0.#") + "%）");
        if (!data.Maintenance.IsEmpty) parts.Add("維持費: " + FormatProduction(data.Maintenance));
        if (building.facilityKind == FacilityKind.House || building.facilityKind == FacilityKind.LuxuryHouse) parts.Add("人口上限 +" + data.SpecialValue);
        else if (building.facilityKind == FacilityKind.Warehouse) parts.Add("資源容量 +" + data.SpecialValue);
        else if (building.facilityKind == FacilityKind.Barracks) parts.Add("現在特殊効果なし");
        else if (FacilityData.IsSubCrystal(building.facilityKind))
            parts.Add("周囲1マスを領地に追加。建築・召喚・ダンジョン支配に使えます。");
        return string.Join("\n", parts);
    }

    private static string FormatProduction(FacilityData.ProductionBundle value)
    {
        var parts = new System.Collections.Generic.List<string>();
        if (value.Wood > 0) parts.Add("木" + value.Wood); if (value.Stone > 0) parts.Add("石" + value.Stone);
        if (value.Iron > 0) parts.Add("鉄" + value.Iron); if (value.MagicOre > 0) parts.Add("魔石" + value.MagicOre);
        if (value.Wheat > 0) parts.Add("小麦" + value.Wheat); if (value.Bread > 0) parts.Add("パン" + value.Bread);
        if (value.Water > 0) parts.Add("水" + value.Water); if (value.Citizen > 0) parts.Add("市民" + value.Citizen);
        return string.Join(" ", parts);
    }
}
