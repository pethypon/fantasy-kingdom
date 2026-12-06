using System;
using TMPro;
using UnityEngine;

public partial class UnitPanelUI
{
    ResourceValueTooltip combatTimelineTooltip;
    void RefreshCombatTimeline()
    {
        var clock=turnGenerator?.Simultaneous;
        bool active=clock?.Enabled==true && clock.Settings.combatVersion>=3 && currentUnit.team==Team.Player && currentUnit.type==Type.Unit;
        if(!active||levelText==null)return;
        levelText.gameObject.SetActive(true);
        UIFactory.SetAnchors(levelText,0,.60f,1,.78f);
        if(nameText!=null)UIFactory.SetAnchors(nameText,0,.78f,1,1);
        if(hpText!=null)UIFactory.SetAnchors(hpText,0,.30f,1,.60f);
        levelText.fontSize=BrandGuide.FontHudCaption;levelText.alignment=TextAlignmentOptions.Center;
        double fatigue=clock.Resources.FatigueRecoveryRemaining(currentUnit);
        double attack=clock.AttackCooldownRemaining(currentUnit);
        double newborn=clock.SummonAttackLockRemaining(currentUnit);
        double preparation=clock.PostMoveAttackDelayRemaining(currentUnit),movement=clock.MoveCooldownRemaining(currentUnit);
        string action=clock.IsWindingUp(currentUnit) ? "予備動作中" : newborn>0 ? $"出撃待機 {newborn:0.0}s"
            : preparation>0 ? $"攻撃準備 {preparation:0.0}s" : attack>0 ? $"攻撃待機 {attack:0.0}s" : "攻撃可能";
        if(movement>0)action=$"移動 {movement:0.0}s　"+action;
        levelText.text=$"疲労 {currentUnit.Fatigue}"+(fatigue>0 ? $"　回復 {fatigue:0.0}s" : "")+"\n"+action;
        if(combatTimelineTooltip==null)combatTimelineTooltip=levelText.GetComponent<ResourceValueTooltip>() ?? levelText.gameObject.AddComponent<ResourceValueTooltip>();
        levelText.raycastTarget=true;
        double hp=clock.Recovery?.HPRecoveryRemaining(currentUnit)??0;
        double barrier=clock.Recovery?.BarrierRecoveryRemaining(currentUnit)??0;
        string detail=$"疲労 {currentUnit.Fatigue} / {clock.Settings.fatigueMaximum}\n{action}\n移動AP {apSystem?.CalcCost(APSystem.ActionType.Move,currentUnit,currentUnit.transform.position,currentUnit.transform.position)??0}（地形で変化）";
        if(clock.Settings.nonCombatRecovery)detail+=$"\nHP回復まで {Math.Max(0,hp):0.0}s　バリア回復まで {Math.Max(0,barrier):0.0}s\n敵対行動・HPやバリアの損失で回復待機をやり直します";
        if(!clock.RealtimeV06 && turnGenerator.Systems.TerritorySystem!=null && MainCrystalRules.InCounterArea(turnGenerator.Systems.TerritorySystem,currentUnit.transform.position,Team.Enemy))
            detail+=$"\n敵の拠点反撃範囲：本拠点への攻撃後、境界で最大{MainCrystalRules.MaximumCounterTargets}体に最大HPの{MainCrystalRules.CounterFraction*100:0}%ダメージ";
        combatTimelineTooltip.Value=detail;
    }
    void RefreshBoundaryDanger()
    {
        var clock=turnGenerator?.Simultaneous;
        if(clock?.Enabled!=true||clock.Settings.combatVersion<3||kindText==null)return;
        if(clock.RealtimeV06)return; // Individual facility/counter timelines replace the historical boundary label.
        bool own=currentUnit.team==Team.Player;
        bool visible=own || turnGenerator.Systems.VisionGenerator?.IsActorVisibleTo(Team.Player,currentUnit)==true;
        if(!visible)return;
        if(currentUnit.kind==Kind.Crystal)
        {
            bool ownAttackPending=!own && currentUnit.CrystalCounter?.PendingRound(Team.Player)==turnGenerator.Context.Turn;
            kindText.text+=$"\n反撃：境界まで {clock.RoundRemaining:0.0}s"+(ownAttackPending ? "（予定あり）" : "（攻撃後に発動）");
        }
        else if(currentUnit.ATK>0)kindText.text+=$"\n施設攻撃まで {clock.RoundRemaining:0.0}s";
    }
}
