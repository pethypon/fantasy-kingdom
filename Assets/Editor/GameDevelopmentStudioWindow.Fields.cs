using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

public sealed partial class GameDevelopmentStudioWindow
{
    static readonly Dictionary<string,string> Labels = new Dictionary<string,string>
    {
        {"displayName","表示名"},{"category","種類の分類"},{"defaultTeam","初期陣営"},{"kind","基礎役割（AIの判断用）"},
        {"availableToPlayer","プレイヤーが作成できる"},{"availableToEnemy","敵AIが作成できる"},{"prefab","見た目のPrefab"},
        {"useFinalCombatStats","HP・攻撃力を最終値で指定"},{"baseHP","HP入力値"},{"baseATK","攻撃力入力値"},{"baseBarrier","固定最大バリア（−1は兵種の標準値）"},{"hpGrowth","互換データ：旧HP成長率"},{"atkGrowth","互換データ：旧攻撃成長率"},
        {"soulCostOverride","魂の費用（0で標準値）"},{"costWood","作成費：木材"},{"costStone","作成費：石材"},{"costIron","作成費：鉄"},{"costMagic","作成費：魔石"},
        {"costWater","作成費：水"},{"costBread","作成費：パン"},{"costCitizen","作成費：市民"},{"costAP","作成費：AP"},
        {"upkeepWood","維持費：木材"},{"upkeepStone","維持費：石材"},{"upkeepIron","維持費：鉄"},{"upkeepMagic","維持費：魔石"},
        {"upkeepWater","維持費：水"},{"upkeepBread","維持費：パン"},{"upkeepMagicScales","互換データ：旧魔石維持費スケーリング"},
        {"upkeepExempt","召喚体などの維持費を免除する"},
        {"ProductionIntervalTurns","生産の間隔（ターン）"},
        {"applyAdjustments","建物生産の調整を適用する"},
        {"buildingType","調整する建物"},{"definitionId","建物の登録ID（標準建物は空欄）"},
        {"useAuthoredUpkeep","この駒専用の鉄・パン維持費を使う"},
        {"intervalTurns","生産の間隔（ターン）"},{"level","適用するレベル"},
        {"useAuthoredAbilities","この駒専用の能力を使う"},{"authoredPassive","常時発動する能力"},{"authoredSpecialAbility","特殊能力"},
        {"behaviourKind","施設の基本動作"},{"buildAP","建築費：AP"},{"HP","最大HP"},{"ATK","攻撃力"},
        {"UpgradeAP","強化費：AP"},{"SpecialValue","特殊効果の値"},{"BonusChance1","確率生産１の発生率"},{"BonusChance2","確率生産２の発生率"},
        {"Wood","木材"},{"Stone","石材"},{"Iron","鉄"},{"MagicOre","魔石"},{"Wheat","小麦"},{"Bread","パン"},{"Water","水"},{"Citizen","市民"},
        {"applyRules","このルールで新規ゲームを始める"},{"aiBreadReserveTurns","AIが確保するパンの予備ターン数"},{"turnSeconds","１ターンの制限時間（秒）"},{"totalSeconds","各軍の持ち時間（秒）"},
        {"timeBonusSeconds","手動でターン終了した時の加算秒数"},{"maximumAP","行動ポイントの上限（AP）"},{"moveAP","基本移動AP"},{"attackAP","基本攻撃AP"},{"heightAP","高さ差１段の追加AP"},
        {"minimumAttackDamage","命中した攻撃の最低ダメージ"},
        {"unitUpkeepMultiplier","基本維持費の倍率"},{"citizenAP","市民１人によるAP増加"},{"breadPerCitizen","市民１人が消費するパン"},{"starvationGraceTurns","飢餓の猶予ターン数"},
        {"noiseScale","地形の細かさ"},
        {"color","陣営の表示色"},{"initialAP","初期AP"},
        {"InitialIP","初期介入ポイント（IP）"},{"HistoryTurns","戦況履歴の保存ターン数"},{"PredictionTurns","戦況を予測するターン数"},
        {"ReserveProbability","交戦中に介入を見送る確率"},{"ActiveWarThreshold","激しい交戦と判断する値"},{"BalancedPowerRatio","互角と判断する戦力比"},
        {"StagnationThreshold","膠着と判断する値"},{"DecisiveHPRatio","決着間近と判断するクリスタルHP比"},
        {"MaximumAdvantageEraseRatio","優勢を削る上限比"},{"MaximumPowerSwingRatio","戦力を変える上限比"},{"PreventLeaderFlip","イベントで優勢軍を逆転させない"},
        {"MaximumStrongEnemyExpansion","強敵の領土拡大回数の上限"},{"MinimumTurnsBetweenMajorEvents","大型イベントの最短間隔（ターン）"},
        {"GlobalEventCooldown","全イベント共通の待機ターン数"},{"MinimumObjectiveSpawnDistance","目標から出現位置までの最短距離"},{"ResponseTurns","対応できる猶予ターン数"},
        {"MaxCandidates","候補数の上限"},{"MaxSpawnCells","出現位置の確認数上限"},{"DirectorBudgetMs","イベント判断の時間上限（ms）"},
        {"TacticalSliceMs","１フレームのAI処理時間（ms）"},{"TacticalMaxActions","１ターンのAI行動数上限"},
        {"TacticalPathExpansions","経路探索の確認数上限"},{"TacticalPathBudgetMs","経路探索の時間上限（ms）"},
        {"DisplayName","イベントの表示名"},{"IpCost","必要な介入ポイント（IP）"},{"MinThreatLevel","発生する最低脅威度"},{"MaxThreatLevel","発生する最高脅威度"},
        {"CooldownTurns","再発生までの待機ターン数"},{"MajorCooldownTurns","大型イベント後の待機ターン数"},
        {"TargetPlayer","プレイヤーを対象にする"},{"TargetEnemy","敵軍を対象にする"},{"TargetThirdFaction","第三陣営を対象にする"},
        {"AllowedDuringPreserveWar","交戦を保護している間も許可"},{"AllowedDuringDecisivePhase","決着間近でも許可"},
        {"ObjectiveTurns","襲撃の継続ターン数"},{"EstimatedPowerSwing","想定する戦力変化の比率"},{"EstimatedDisruption","想定する戦況への影響度"},
        {"MinimumStagnation","発生に必要な膠着度"},{"Prefab","襲撃する駒のPrefab"},{"Stats","襲撃する駒の能力データ"},
        {"SpawnCount","出現する駒の数"},{"CanActImmediately","出現したターンから行動する"},{"LocalExpansionRadius","一度に拡大する範囲（マス）"},
        {"EncounterId","遭遇データID（既存コンテンツ用）"},
        {"enableDecisionLogs","AI経済の判断ログを出力"},
        {"forecastTurns","経済を予測するターン数"},
        {"reserveTurns","パン以外の資源を確保する予備ターン数"},
        {"breadCoverageMarginTurns","パンの予備量に加える警戒期間"},
        {"recoveryWindowTurns","不足在庫を回復する目標ターン数"},
        {"plannedDemandWeight","将来の建築・召喚を見込む割合"},
        {"needWeight","不足の緊急度による建築加点"},
        {"coverageWeight","不足を解消する割合による建築加点"},
        {"chainRecoveryWeight","停止した生産を復旧する加点"},
        {"reserveRecoveryWeight","予備資源を回復する加点"},
        {"overstockPenalty","不要な増産への減点"},
        {"warningMilitaryPenalty","経済警戒時の軍事建築への減点"},
        {"localMilitarySaturationPenalty","近くに防衛施設が多い場合の減点"},
        {"uncoveredWallThreatPenalty","敵の侵入経路と無関係な壁への減点"},
        {"emergencyKingDamageFraction","Kingの緊急防衛を始める被害割合"},
        {"emergencyCrystalDamageFraction","クリスタルの緊急防衛を始める被害割合"},
        {"criticalReserveFraction","経済危機と判断する予備資源の割合"},
        {"minimumChanceReserveSources","確率生産を備蓄判断に含める最低施設数"},
        {"chanceReserveCredit","確率生産を備蓄回復の判断に含める割合"},
        {"sustainedDeficitUrgency","継続する赤字の最低緊急度"},
        {"deficitEpsilon","生産不足を判定する最小量"},
        {"plannedUnitLevel","軍拡張の維持費を見込む駒レベル"},
        {"plannedBuildActions","予測する建築回数"},
        {"plannedSummonActions","予測する召喚回数"},
        {"explorationSummonWeight","探索中の追加召喚を見込む割合"},
        {"enabled","有効にする"},
        {"criticalCoverage","深刻な不足と判断する充足率"},
        {"recoveryCoverage","深刻な不足を解除する充足率"},
        {"stableCoverage","安定供給と判断する充足率"},
        {"surplusCoverage","供給過剰と判断する充足率"},
        {"stableTurns","安定成長へ移るまでの継続ターン数"},
        {"minimumRecoveryTurns","回復計画を維持する最低ターン数"},
        {"switchPressureRatio","回復対象を切り替える必要度の比率"},
        {"deficitWeight","将来の資源不足を重視する度合い"},
        {"blockedPlanWeight","不足で停止する計画を重視する度合い"},
        {"incomeGapWeight","恒常収入の不足を重視する度合い"},
        {"zeroProducerWeight","恒常供給源がない場合の加点"},
        {"openingWeight","序盤の経済基盤を重視する度合い"},
        {"surplusPenaltyWeight","供給過剰への減点"},
        {"planWeight","計画の費用を見込む割合"},
        {"reserveCostFraction","次の計画費用を予備量へ含める割合"},
        {"foundationReserveFraction","基盤投資後にも残す予備量の割合"},
        {"paybackWindowTurns","生産施設の費用回収を評価する期間"},
        {"constructionPressureWeight","不足資源を消費する建築への減点"},
        {"recoverySpendPenalty","回復中の不要不急の支出への減点"}
    };
    static void Fields(SerializedObject so, params string[] names) { foreach (var name in names) Field(so.FindProperty(name)); }
    static void Field(SerializedProperty p)
    {
        if (p == null) return;
        if (p.name == "baseDEF" || p.name == "defGrowth" || p.name == "DEF") return;
        string label = Labels.TryGetValue(p.name,out var translated) ? translated : p.displayName;
        if (p.propertyType == SerializedPropertyType.Enum)
        {
            if (p.name == "kind") { p.intValue = KindPopup(p.intValue, label); return; }
            if (p.name == "defaultTeam") { p.intValue = EnumPopup(p.intValue,label,typeof(Team),v => TeamLabel((Team)v)); return; }
            if (p.name == "behaviourKind" || p.name == "buildingType") { p.intValue = EnumPopup(p.intValue,label,typeof(FacilityKind),v => FacilityData.Table.TryGetValue((FacilityKind)v,out var info) ? info.DisplayName : "未設定"); return; }
            if (p.name == "authoredPassive")
            { p.intValue = EnumPopup(p.intValue,label,typeof(PassiveSkill),v => new[]{"なし","鉄壁","狩人の目","破壊者","暗殺","狙撃","異形の王のオーラ"}[Convert.ToInt32(v)]); return; }
            if (p.name == "authoredSpecialAbility")
            { p.intValue = EnumPopup(p.intValue,label,typeof(SpecialAbility),v => SpecialAbilityData.Table.TryGetValue((SpecialAbility)v,out var info) ? info.NameJP : "なし"); return; }
        }
        EditorGUILayout.PropertyField(p,new GUIContent(label),true);
    }
    static string[] kindNames;
    static int[] kindValues;
    internal static int KindPopup(int current, string label)
    {
        if (kindValues == null)
        {
            var names = new List<string>(); var values = new List<int>();
            foreach (Kind kind in Enum.GetValues(typeof(Kind)))
            {
                // Keep the serialized value reserved for old saves, not new authoring.
                if (kind == Kind.Engineer) continue;
                names.Add(KindNameJP.Get(kind)); values.Add((int)kind);
            }
            kindNames = names.ToArray(); kindValues = values.ToArray();
        }
        return EditorGUILayout.IntPopup(label, current, kindNames, kindValues);
    }
    static int EnumPopup(int current,string label,System.Type type,Func<object,string> translate)
    {
        var values=Enum.GetValues(type); var names=new string[values.Length]; var integers=new int[values.Length];
        for(int i=0;i<names.Length;i++){var value=values.GetValue(i);names[i]=translate(value);integers[i]=Convert.ToInt32(value);}
        return EditorGUILayout.IntPopup(label,current,names,integers);
    }
    static string TeamLabel(Team team) => team == Team.Player ? "プレイヤー" : team == Team.Enemy ? "敵軍"
        : team == Team.Monster ? "魔物（第三陣営）" : team == Team.Intruder ? "乱入者（第三陣営）" : team == Team.Obstacle ? "強敵" : "未所属";
    static void DrawBundle(SerializedProperty bundle,string label)
    {
        if (bundle == null) return;
        bundle.isExpanded = EditorGUILayout.Foldout(bundle.isExpanded,label,true);
        if(!bundle.isExpanded)return;
        EditorGUI.indentLevel++;
        var scaled=bundle.FindPropertyRelative("stockScaled");
        foreach(var key in new[]{"Wood","Stone","Iron","MagicOre","Wheat","Bread","Water","Citizen"})
        {
            var value=bundle.FindPropertyRelative(key);
            if(value!=null) {Field(value);continue;}
            var material=scaled?.FindPropertyRelative(key);if(material==null)continue;
            int whole=(int)(material.longValue/FactionState.ResourceData.Scale);
            EditorGUI.BeginChangeCheck();
            int edited=EditorGUILayout.IntField(new GUIContent(Labels.TryGetValue(key,out var translated)?translated:key),whole);
            if(EditorGUI.EndChangeCheck())
            {
                material.longValue=(long)Math.Max(0,edited)*FactionState.ResourceData.Scale;
                bundle.FindPropertyRelative("scaledInitialized").boolValue=true;
            }
        }
        EditorGUI.indentLevel--;
    }
    static void DrawSkill(SerializedProperty p)
    {
        var ids = new List<int>{-1}; var names = new List<string>{"なし"};
        foreach(var entry in SkillData.Table){ids.Add(entry.Key);names.Add(entry.Value.Name);}
        p.intValue=EditorGUILayout.IntPopup("使用するスキル",p.intValue,names.ToArray(),ids.ToArray());
    }
}
