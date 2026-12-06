using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 駒・ルール説明書（取扱説明書）UI。
/// GameMenuUI から開く。タブで「駒」「ゲームルール」「アーティファクト」などを切替表示する。
/// 駒の説明はゲームで使用中の登録データを優先し、共通ルールは同じ定数から生成する。
/// </summary>
public class GameManualUI : MonoBehaviour
{
    public static GameManualUI Instance { get; private set; }
    public bool IsOpen => overlay != null && overlay.activeInHierarchy;

    private GameObject overlay;
    private TextMeshProUGUI bodyText;
    private ScrollRect bodyScroll;
    private GameObject artifactRows;

    private enum Tab { Pieces, Rules, Artifacts, Terrain, WildBoss }
    private Tab currentTab = Tab.Pieces;

    void Awake() { Instance = this; }
    void OnDestroy() { if (Instance == this) Instance = null; }

    public static void ShowOrToggle()
    {
        if (Instance == null)
        {
            var go = new GameObject("GameManualUI");
            go.AddComponent<GameManualUI>();
        }
        Instance.Toggle();
    }

    public void Toggle()
    {
        if (overlay != null && overlay.activeSelf) Close();
        else Open();
    }

    public void Open()
    {
        if (overlay != null) Destroy(overlay);
        Build();
        RefreshBody();
    }

    public void Close()
    {
        if (overlay != null) overlay.SetActive(false);
        if (overlay != null) { Destroy(overlay); overlay = null; }
    }

    // ================================================================
    //  UI構築
    // ================================================================
    private void Build()
    {
        var canvas = UIBuilder.ScreenCanvas;
        if (canvas == null) return;

        overlay = new GameObject("GameManualOverlay", typeof(RectTransform));
        overlay.transform.SetParent(canvas.transform, false);
        overlay.transform.SetAsLastSibling();
        var rt = overlay.GetComponent<RectTransform>();
        StretchFill(rt);

        var bg = overlay.AddComponent<Image>();
        bg.color = BrandGuide.OverlayBg;

        // パネル
        var panel = new GameObject("ManualPanel", typeof(RectTransform));
        panel.transform.SetParent(overlay.transform, false);
        var panelRT = panel.GetComponent<RectTransform>();
        panelRT.anchorMin = new Vector2(0.15f, 0.10f);
        panelRT.anchorMax = new Vector2(0.85f, 0.90f);
        panelRT.offsetMin = Vector2.zero;
        panelRT.offsetMax = Vector2.zero;
        var panelImage = panel.AddComponent<Image>();
        panelImage.color = BrandGuide.PanelBgLight;
        GameUITheme.Current?.StylePanel(panelImage);

        // ヘッダー
        var header = CreateTMP("ManualHeader", panel.transform, "駒・ルール説明書", 28, BrandGuide.Primary);
        header.fontStyle = FontStyles.Bold;
        var hrt = header.GetComponent<RectTransform>();
        hrt.anchorMin = new Vector2(0, 0.92f); hrt.anchorMax = new Vector2(1, 1f);
        hrt.offsetMin = Vector2.zero; hrt.offsetMax = Vector2.zero;

        // タブ
        var tabRow = new GameObject("TabRow", typeof(RectTransform));
        tabRow.transform.SetParent(panel.transform, false);
        var trt = tabRow.GetComponent<RectTransform>();
        trt.anchorMin = new Vector2(0.02f, 0.84f); trt.anchorMax = new Vector2(0.98f, 0.92f);
        trt.offsetMin = Vector2.zero; trt.offsetMax = Vector2.zero;
        var hlg = tabRow.AddComponent<HorizontalLayoutGroup>();
        hlg.spacing = 8; hlg.childForceExpandWidth = true; hlg.childForceExpandHeight = true;

        AddTabButton(tabRow.transform, "駒", Tab.Pieces);
        AddTabButton(tabRow.transform, "ルール", Tab.Rules);
        AddTabButton(tabRow.transform, "獲得品", Tab.Artifacts);
        AddTabButton(tabRow.transform, "地形・戦闘", Tab.Terrain);
        AddTabButton(tabRow.transform, "強敵", Tab.WildBoss);

        // 本文（スクロール）
        var scrollGO = new GameObject("ScrollView", typeof(RectTransform));
        scrollGO.transform.SetParent(panel.transform, false);
        var srt = scrollGO.GetComponent<RectTransform>();
        srt.anchorMin = new Vector2(0.03f, 0.08f); srt.anchorMax = new Vector2(0.97f, 0.82f);
        srt.offsetMin = Vector2.zero; srt.offsetMax = Vector2.zero;

        var scroll = scrollGO.AddComponent<ScrollRect>();
        bodyScroll = scroll;
        scroll.horizontal = false;
        scroll.scrollSensitivity = 42;
        scroll.movementType = ScrollRect.MovementType.Clamped;

        var viewport = new GameObject("Viewport", typeof(RectTransform));
        viewport.transform.SetParent(scrollGO.transform, false);
        var vrt = viewport.GetComponent<RectTransform>();
        StretchFill(vrt);
        vrt.offsetMax = new Vector2(-38, 0);
        viewport.AddComponent<RectMask2D>();
        scroll.viewport = vrt;
        scroll.verticalScrollbar = UIFactory.CreateVerticalScrollbar(scrollGO.transform);
        scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.Permanent;

        var content = new GameObject("Content", typeof(RectTransform));
        content.transform.SetParent(viewport.transform, false);
        var crt = content.GetComponent<RectTransform>();
        crt.anchorMin = new Vector2(0, 1); crt.anchorMax = new Vector2(1, 1);
        crt.pivot = new Vector2(0.5f, 1f);
        crt.offsetMin = Vector2.zero; crt.offsetMax = Vector2.zero;
        var csf = content.AddComponent<ContentSizeFitter>();
        csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        var bodyLayout = content.AddComponent<VerticalLayoutGroup>();
        bodyLayout.padding = new RectOffset(12, 12, 10, 10);
        bodyLayout.childControlWidth = bodyLayout.childControlHeight = true;
        bodyLayout.childForceExpandWidth = true;
        bodyLayout.childForceExpandHeight = false;
        scroll.content = crt;

        bodyText = CreateTMP("ManualBody", content.transform, "", 26, BrandGuide.TextPrimary);
        bodyText.alignment = TextAlignmentOptions.TopLeft;
        bodyText.enableAutoSizing = false;
        bodyText.overflowMode = TextOverflowModes.Overflow;

        // 閉じる
        var closeRow = new GameObject("CloseRow", typeof(RectTransform));
        closeRow.transform.SetParent(panel.transform, false);
        var crt2 = closeRow.GetComponent<RectTransform>();
        crt2.anchorMin = new Vector2(0.35f, 0.01f); crt2.anchorMax = new Vector2(0.65f, 0.07f);
        crt2.offsetMin = Vector2.zero; crt2.offsetMax = Vector2.zero;
        var closeBtn = CreateBtn("閉じる", closeRow.transform, BrandGuide.BtnWait);
        StretchFill(closeBtn.GetComponent<RectTransform>());
        closeBtn.onClick.AddListener(Close);
    }

    private void AddTabButton(Transform parent, string label, Tab tab)
    {
        var btn = CreateBtn(label, parent, BrandGuide.BtnBuild);
        btn.onClick.AddListener(() => { currentTab = tab; RefreshBody(); });
    }

    private void RefreshBody()
    {
        if (bodyText == null) return;
        bodyText.gameObject.SetActive(currentTab != Tab.Artifacts);
        if (artifactRows != null) artifactRows.SetActive(currentTab == Tab.Artifacts);
        switch (currentTab)
        {
            case Tab.Pieces:    bodyText.text = BuildPiecesText(); break;
            case Tab.Rules:     bodyText.text = BuildRulesText(); break;
            case Tab.Artifacts: BuildArtifactCards(); break;
            case Tab.Terrain:   bodyText.text = BuildTerrainText(); break;
            case Tab.WildBoss:  bodyText.text = BuildWildBossText(); break;
        }
        if (bodyScroll != null)
        {
            LayoutRebuilder.ForceRebuildLayoutImmediate(bodyScroll.content);
            bodyScroll.verticalNormalizedPosition = 1;
        }
    }

    // ================================================================
    //  コンテンツ生成（静的データから自動生成）
    // ================================================================
    private string BuildPiecesText()
    {
        var sb = new StringBuilder();
        sb.AppendLine("<b>■ 駒一覧</b>\n");
        var setting = Object.FindFirstObjectByType<UnitSetting>();
        var catalog = UnitAuthoringCatalog.Load();
        var definitions = setting != null ? setting.UnitDataMap : null;
        if (definitions == null)
        {
            definitions = new Dictionary<Kind, UnitData>();
            catalog?.Apply(definitions, null);
        }
        foreach (var kind in UnitRoster.SummonableKinds)
        {
            definitions.TryGetValue(kind, out var data);
            AppendManualUnit(sb, kind, data);
        }
        if (setting != null)
            foreach (var data in setting.AuthoredDefinitions) AppendManualUnit(sb, data.kind, data);
        else if (catalog != null)
            foreach (var data in catalog.EnumerateStandaloneDefinitions()) AppendManualUnit(sb, data.kind, data);

        sb.AppendLine("<b>■ 特殊駒</b>");
        definitions.TryGetValue(Kind.King, out var king); AppendManualUnit(sb, Kind.King, king);
        definitions.TryGetValue(Kind.Boss, out var boss); AppendManualUnit(sb, Kind.Boss, boss);
        sb.AppendLine($"  <b>クリスタル</b>: 基本最大HP {MainCrystalRules.MaximumHP}。破壊されたら敗北。攻撃側のターン終了時に反撃");
        sb.AppendLine("  <b>異形の王</b>: 専用の固定ステータスとパッシブを持ち、");
        sb.AppendLine("    被ダメ-40%・ダメージの20%を吸血・HP50%以下でATK+25%となる");
        sb.AppendLine("  <b>強敵（縄張りボス）</b>: 縄張り外では被弾無効。縄張り内に駒が入ると攻撃可能");
        return sb.ToString();
    }

    private static void AppendManualUnit(StringBuilder sb, Kind kind, UnitData data)
    {
        if (data != null && !data.availableToPlayer && !data.availableToEnemy) return;
        bool hasFallback = UnitStaticData.Table.TryGetValue(kind, out var fallback);
        if (data == null && !hasFallback) return;
        string name = data != null ? data.DisplayName : fallback.DisplayName;
        int hp = data != null ? data.FixedMaxHP : FixedUnitRules.BaseStat(kind, fallback.BaseHP);
        int atk = data != null ? data.FixedATK : FixedUnitRules.BaseStat(kind, fallback.BaseATK);
        var prefab = data != null && data.prefab != null ? data.prefab.GetComponentInChildren<Status>(true) : null;
        bool usesBarrier = BarrierSystem.UsesBarrier(kind, Type.Unit, prefab != null && prefab.isWildBoss);
        int initialBarrier = data != null && data.baseBarrier >= 0 ? data.baseBarrier : BarrierSystem.Initial(kind);
        sb.AppendLine($"<b>{name}</b>");
        sb.AppendLine($"  HP {hp}" + (usesBarrier ? $" / バリア {initialBarrier}" : "") + $" / ATK {atk}");
        if (data != null && data.specialSkill != null && data.specialSkill.ability != UnitSpecialSkill.None)
            sb.AppendLine("  固有能力：" + SpecialSkillPresentation.Name(data.specialSkill));
        sb.AppendLine();
    }

    private string BuildRulesText()
    {
        var simultaneous=Object.FindFirstObjectByType<TurnGenerator>()?.Simultaneous;
        bool live=simultaneous?.Enabled == true;
        bool combatV3=live&&simultaneous.Settings.combatVersion>=3;
        return
"<b>■ 基本ルール</b>\n" +
"  チェス風の戦略ゲーム。相手の王、またはメインクリスタルのどちらかを倒すと勝利。自軍の王、またはメインクリスタルのどちらかを失うと敗北。サブクリスタルは敗北条件に含みません。\n\n" +
(Object.FindFirstObjectByType<FactionState>()?.Rewards != null
    ? "<b>■ 盤面と報酬</b>\n  両端の3列が固定領土です。5ターンごとに報酬を1つ選びます。駒の召喚には魂と通常の費用が必要です。\n\n" : "") +
BuildDurabilityRulesText() +
"<b>■ AP（行動力）</b>\n" +
$"  市民1人でAP上限＋{EconomySystem.CitizenAPBonus}。基本AP：移動{APSystem.BaseMoveCost}・通常攻撃{(combatV3 ? simultaneous.Settings.normalAttackBaseAP : APSystem.BaseAttackCost)}。建築・召喚にもAPを使用。\n" +
(live ? $"  APは毎秒＋{simultaneous.Settings.apPerSecond}。疲労は最大{simultaneous.Settings.fatigueMaximum}、{simultaneous.Settings.fatigueRecoverySeconds:0.#}秒ごとに1回復。経済・継続効果は{simultaneous.Settings.roundSeconds:0.#}秒ごとの共通ラウンドで更新。\n\n" : "  移動・通常攻撃で疲労が増え、必要APも増加。自軍ターン開始で疲労リセット。\n\n") +
"<b>■ 召喚</b>\n" +
(live ? "  通常攻撃の回数制限なし。APと駒の行動間隔を満たすと攻撃できます。\n" : $"  通常攻撃は各駒、自軍ターンに{NormalAttackTurnRules.Limit}回まで（スキル・反撃は別枠）。\n") +
(combatV3 ? $"  通常攻撃は{simultaneous.Settings.normalAttackCycleSeconds:0.#}秒間隔、予備動作{simultaneous.Settings.normalAttackWindupSeconds:0.#}秒。対象が射程や視界から外れると不成立になり、予約APを返します。準備中は本人の移動・スキルはできません。\n" : "") +
(live ? simultaneous.Settings.summonPolicy == SimultaneousSummonPolicy.Cooldown ? $"  自軍領地内へ召喚。陣営全体で{simultaneous.Settings.summonCooldownSeconds:0.#}秒の間隔を共有。\n" : "  自軍領地内へ召喚。召喚AP2倍・回数上限なし（魂と資源は必要）。\n" : $"  自軍領地内へ1ターン合計{SummonTurnRules.Limit}体まで。兵種・メイン／サブクリスタルで上限を共有。\n") +
(live ? $"  召喚した駒は移動・回復・味方支援が可能。敵対行動は召喚{simultaneous.Settings.summonAttackLockSeconds:0.#}秒後から使用できます。\n\n" : "  召喚した駒は移動・回復・味方支援が可能。通常攻撃と攻撃スキルは次の自軍ターンから使用できます。\n\n") +
"<b>■ 維持費</b>\n" +
"  兵士の維持費は毎ターン一定です。基本値とゲームルールの設定倍率から決まります。王と免除対象は維持費なし。\n" +
"  未払いの兵士は毎ターンHPを失います（暫定：最大HP20%、切上げ、バリア無視）。\n\n" +
"<b>■ 工兵と領土外採掘</b>\n" +
"  自軍の工兵を選択→「建築」から施設と設置先を選びます。工兵自身の視界内のみ建設可能です。紫は本人の視界、橙は配置可能なマスです。\n" +
"  工兵建築の資源費は通常の2倍。敵領土には建築できません。建物は自軍の所有になりますが、周囲の領土は増えません。追加建築には工兵を再び派遣します。\n" +
"  鉄・魔石を生産する採掘施設は、自国領土の外でのみ採掘できます。建築前に表示される費用と配置できない理由を確認してください。\n\n" +
"<b>■ クリスタル反撃</b>\n" +
$"  攻撃した陣営のターン終了時に1回だけ発動。晶の領土内にいる攻撃側の駒を最大{MainCrystalRules.MaximumCounterTargets}体まで反撃。\n" +
$"  各対象自身の最大HP×{MainCrystalRules.CounterFraction*100:F0}%ダメージ。バリア等の通常の防御を適用。クリスタル専用の無敵シールドはありません。\n\n" +
"<b>■ 指揮官バフ（キング/異形の王）</b>\n" +
$"  自軍 King または Boss(異形の王) から{GameConstants.KingAuraRange}マス以内の味方は\n" +
$"  ATK+{(GameConstants.KingAuraATKBonus-1)*100:F0}%。指揮官自身は対象外。\n\n" +
"<b>■ ダンジョン</b>\n" +
$"  マップに2箇所ランダム生成。サブクリスタルで起動し、共有{DungeonSystem.ClaimTurns}ターンタイマーが0に達した側がアーティファクトを獲得。\n" +
"  陣営が変わってもタイマーは引き継がれる（残りターンを消費する形式）。\n" +
"  サブクリスタルから1マス以内で支配。無支配では進捗を保持して停止。報酬後は次の10ターンへ。\n\n" +
"<b>■ 固定スキル</b>\n" +
"  ユニットの兵種ごとに設定された固定スキルを使用。召喚時の抽選はありません。\n" +
"  固定割当が未設定の兵種はアクティブスキルなし。";
    }

    private static string BuildDurabilityRulesText()
    {
        var clock=Object.FindFirstObjectByType<TurnGenerator>()?.Simultaneous;
        if(clock?.Enabled==true&&clock.Settings.nonCombatRecovery)
        {
            var rules=clock.Settings;
            return "<b>■ HPとバリア</b>\n  バリアが先に通常ダメージを吸収し、超過分がHPから減少します。\n"
                +$"  非戦闘{rules.hpQuietSeconds:0.#}秒でHP{rules.hpHealPercent*100:0.#}%、{rules.barrierQuietSeconds:0.#}秒でバリア{rules.barrierHealPercent*100:0.#}%を回復。以降HPは{rules.hpHealIntervalSeconds:0.#}秒、バリアは{rules.barrierHealIntervalSeconds:0.#}秒ごと（最低1）。\n"
                +"  敵対行動やHP・バリアの損失で待機をやり直します。移動や味方の回復では待機を中断しません。拠点・建物・野生ボスはこの回復の対象外です。\n\n";
        }
        if (!BarrierCombatSettings.Active.enabledForPlay)
            return "<b>■ HP</b>\n  HPが0になると撃破されます。完全防御シールド中はダメージを無効化します。\n"
                + "  HPを失わず5ターン経過後、毎自軍ターン終了時に最大HP10%を自然回復します。\n\n";
        return "<b>■ HPとバリア</b>\n" +
"  通常駒は先にバリアを消耗し、超過ダメージだけHPから減少します。最大バリアは兵種ごとの固定値です。\n" +
"  一部の既存スキル・能力は効果未調整です。\n" +
"  " + SpecialSkillPresentation.BarrierRecoveryDescription() + "\n" +
$"  暫定ダメージ式：{BarrierCombatSettings.Active.provisionalDamageBase:0.##}＋ATK×{BarrierCombatSettings.Active.provisionalAttackCoefficient:0.###}。各種倍率・最低ダメージは別途適用。最終式は未確定です。\n" +
"  HP自然回復（HPを失わず5ターンで最大HP10%）は別に判定します。完全防御シールドはダメージを無効化し、軽減障壁は被ダメージを軽減する効果です。\n" +
"  竜騎士の固有スキルはバリアを貫通します。通常攻撃と通常の攻撃スキルはバリアから先に減らします。バリアを持たない駒や施設はHPでダメージを受けます。\n\n";
    }

    private void BuildArtifactCards()
    {
        if (artifactRows != null) { artifactRows.SetActive(true); return; }
        artifactRows = new GameObject("ArtifactCards", typeof(RectTransform));
        artifactRows.transform.SetParent(bodyScroll.content, false);
        var layout = artifactRows.AddComponent<VerticalLayoutGroup>(); layout.spacing = 10;
        layout.childControlWidth = layout.childControlHeight = true; layout.childForceExpandHeight = false;
        AddArtifactCard("ダンジョン報酬", "サブクリスタルで支配を維持すると獲得。効果は獲得時に適用されます。", null);
        foreach (DungeonSystem.Artifact artifact in System.Enum.GetValues(typeof(DungeonSystem.Artifact)))
        {
            if (artifact == DungeonSystem.Artifact.None) continue;
            int count = UniqueRewardSystem.Records.FindAll(r => r != null && r.Owner == Team.Player
                && r.Category == RewardCategory.DungeonRandomArtifact && r.Id == "dungeon:" + artifact).Count;
            AddArtifactCard(ArtifactPresentation.Name(artifact) + (count > 0 ? "　獲得 " + count : ""),
                ArtifactPresentation.Description(artifact), "artifact." + artifact);
        }
        bool any = false;
        foreach (var reward in UniqueRewardSystem.Records)
        {
            if (reward == null || reward.Owner != Team.Player || reward.Category == RewardCategory.DungeonRandomArtifact) continue;
            if (!any) { AddArtifactCard("その他の獲得品", "強敵・侵入者から獲得した報酬", null); any = true; }
            AddArtifactCard(reward.DisplayName, reward.Category == RewardCategory.IntruderRelic ? "固有レリック" : "固有アーティファクト", "item.Relic");
        }
    }
    private void AddArtifactCard(string title, string description, string key)
    {
        var row = new GameObject("RewardCard", typeof(RectTransform), typeof(Image)); row.transform.SetParent(artifactRows.transform, false);
        row.GetComponent<Image>().color = new Color(.07f, .09f, .13f, .9f);
        var height = row.AddComponent<LayoutElement>(); height.preferredHeight = 114;
        var icon = GameIconCatalog.Create(row.transform, key, 54);
        if (icon != null) { icon.rectTransform.anchorMin=icon.rectTransform.anchorMax=new Vector2(0,.5f); icon.rectTransform.anchoredPosition=new Vector2(42,0); }
        var text = CreateTMP("Reward",row.transform,"<b>"+title+"</b>\n"+description,24,BrandGuide.TextPrimary);
        UIFactory.StretchFill(text.rectTransform); text.rectTransform.offsetMin=new Vector2(icon != null ? 84 : 16,10); text.rectTransform.offsetMax=new Vector2(-16,-10);
        text.raycastTarget=false; text.alignment=TextAlignmentOptions.MidlineLeft;
    }

    private string BuildTerrainText()
    {
        return
"<b>■ 高低差ルール</b>\n\n" +
$"  <b>高台→低地への攻撃</b>: ダメージ×{GameConstants.HighToLowAttackBonus} （高台側が有利）\n" +
$"  <b>高台からの遠距離攻撃（Y-1対象）</b>: ダメージ+{(GameConstants.HighGroundRangedBonus-1)*100:F0}%\n" +
$"  <b>範囲スキル対象が高台</b>: ダメージ×{GameConstants.AreaSkillHighTargetMod} （-20%）\n" +
$"  <b>範囲スキル対象が低地</b>: ダメージ×{GameConstants.AreaSkillLowTargetMod} （+10%）\n" +
"  <b>高台ユニット</b>: 視界+1マス（隣接8マスの最小Yより1段以上高い場合）\n\n" +
"<b>■ 直線スキルの遮蔽</b>\n" +
$"  壁（WoodWall/StoneWall）または高低差{GameConstants.LineSkillBlockYDiff}以上のタイルがあると、それ以降のマスには当たらない。\n\n" +
"<b>■ パッシブ・背面攻撃</b>\n" +
$"  背面攻撃ダメージ +{(GameConstants.BackAttackBonus-1)*100:F0}%、共通常時能力Assassinationを設定した駒はさらに×{GameConstants.AssassinationBackAttackBonus}。\n" +
"  アサシン固有：通常移動は常に3AP。自軍ターン終了時に1回、自分以外の味方ユニットの視界外なら最大HP10%減少（端数切り捨て、最低1）。\n" +
$"  HunterEyes: 視界内敵へ +{(GameConstants.HunterEyesDamageBonus-1)*100:F0}%  /  Destroyer: 建物・クリスタルへ +{(GameConstants.DestroyerBuildingBonus-1)*100:F0}%\n" +
$"  Sniper: 距離{GameConstants.SniperMinRange}以上で+{(GameConstants.SniperLongRangeBonus-1)*100:F0}%  /  Impregnable: 被ダメ×{GameConstants.ImpregnableDamageReduction}";
    }

    private string BuildWildBossText()
    {
        return
"<b>■ 強敵（縄張り中立ボス）</b>\n" +
"  ゲーム開始時にマップ上へ1体ランダム配置。両陣営の領土とダンジョンを避ける。\n" +
"  縄張りは強敵ごとに異なり、正確な境界は表示されない。縄張り外では被弾無効。縄張り内に駒が入ると攻撃可能になる。\n\n" +
"<b>■ アーキタイプと固有行動</b>\n\n" +
"  <b>ゴーストキング</b> (HP6200/ATK26/MaxAP23)\n" +
"    2T毎: テレポート(3AP)→視界外攻撃+NarrowVision付与(5AP)→デコイ召喚(10AP)\n" +
"    奇数T: 通常攻撃(3AP)\n\n" +
"  <b>ドラゴン</b> (HP8200/ATK32/MaxAP20)\n" +
"    4T毎: 炎ブレス=縄張り内全体攻撃(10AP)\n" +
"    その他: 50%でATK×1.25バフ(5AP) / 50%で前方3マス攻撃(4AP)\n\n" +
"  <b>反逆の騎士王</b> (HP7600/ATK28/MaxAP15)\n" +
"    2T毎: 反撃の誓い(2T間1.5倍返し, 5AP) + 親衛騎士最大2体召喚(10AP)\n" +
"    HP50%以下でPhase2: 反撃3倍・親衛4体\n\n" +
"  <b>雷の魔導兵</b> (HP7000/ATK30/MaxAP20)\n" +
"    毎T: 雷クリスタル設置(3AP)\n" +
"    5T毎: 起爆=半径1範囲攻撃(10AP) / その他: ランダム3体に雷撃(5AP)\n\n" +
"<b>■ 脅威度システム</b>\n" +
"  通常時=25、HP50%以下に到達すると75へ昇格（一度のみ）。\n" +
"  高脅威時は周期判定を無視して高期待値行動（起爆・反撃・召喚）を毎ターン優先実行。\n\n" +
"<b>■ NarrowVision（視界縮小）</b>\n" +
"  ゴーストキング専用デバフ。対象の視界を「前方1マス」に1ターン制限。重複付与不可。";
    }

    // ================================================================
    //  UI ヘルパー（GameMenuUI と同じ書式）
    // ================================================================
    private static void StretchFill(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero;
    }

    private static TextMeshProUGUI CreateTMP(string name, Transform parent, string text, int size, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var tmp = go.AddComponent<TextMeshProUGUI>();
        tmp.font = UIFactory.LoadDefaultFont();
        tmp.text = text; tmp.fontSize = size; tmp.color = color;
        tmp.textWrappingMode = TextWrappingModes.Normal;
        return tmp;
    }

    private static Button CreateBtn(string label, Transform parent, Color color)
    {
        var btn = UIFactory.CreateButton("Btn_" + label, parent, label, 24, color, UIFactory.LoadDefaultFont());
        var txt = btn.GetComponentInChildren<TextMeshProUGUI>();
        txt.alignment = TextAlignmentOptions.Center;
        txt.enableAutoSizing = true; txt.fontSizeMin = 22; txt.fontSizeMax = 24;
        var trt = txt.GetComponent<RectTransform>();
        StretchFill(trt);
        var le = btn.gameObject.AddComponent<LayoutElement>(); le.minHeight = 40;
        return btn;
    }
}
