#if UNITY_EDITOR
using System;
using UnityEngine;

public static class RealtimeV06ConstructionTests
{
    static int checks;
    static void Check(bool ok,string message)
    {if(!ok)throw new InvalidOperationException("[RealtimeV06Construction] FAIL "+message);checks++;Debug.Log("[RealtimeV06Construction] PASS "+message);}
    public static void Run(TurnGenerator turn)
    {
        checks=0;var s=turn.Systems;var runtime=turn.Simultaneous;var build=s.BuildSystem;var resources=s.FactionState.PlayerResources;
        var oldStock=resources.CaptureScaled();var oldOverflow=resources.CaptureOverflowScaled();int citizens=resources.Citizen,oldAP=s.FactionState.PlayerAP.Current;
        Status actor=null;
        try
        {
            foreach(var pair in FacilityData.Table)
            {
                Check(RealtimeConstructionRules.DefaultConstructionSeconds(pair.Key)>0,"T59 construction timing "+pair.Key);
                Check(RealtimeConstructionRules.DefaultUpgradeSeconds(pair.Key)>=0,"T59 upgrade timing "+pair.Key);
            }
            Check(SummonPlacementRules.WithinRange(new Vector3Int(2,0,2),new Vector3Int(3,5,3),2)
                && !SummonPlacementRules.WithinRange(new Vector3Int(2,0,2),new Vector3Int(3,0,3),1)
                && !SummonPlacementRules.WithinRange(new Vector3Int(2,0,2),new Vector3Int(2,0,2),2),"T56 Manhattan radius, elevation ignored, source excluded");
            resources.SetWhole(new FacilityData.ProductionBundle{Wood=1000,Stone=1000,Water=1000,Iron=1000,MagicOre=1000,Bread=1000,Wheat=1000,Citizen=20});
            s.FactionState.UpdateCitizenAPBonus(Team.Player);s.FactionState.SetAP(Team.Player,60);
            Vector3Int cell=default;bool found=false;
            foreach(var c in build.AIGetBuildablePositions(Team.Player)) {cell=c;found=true;break;}
            Check(found,"fixture has legal real homeland building plot");
            int before=s.FactionState.PlayerAP.Current;
            Check(build.TryStartRealtimeConstruction(cell,FacilityKind.House,Team.Player),"T60 formal paid house construction accepted");
            foreach(Transform child in build.GetBuildingParent(Team.Player))
            {var candidate=child.GetComponent<Status>();if(candidate!=null && candidate.facilityKind==FacilityKind.House && GridHelper.MatchXZ(candidate.GridPosition,cell)){actor=candidate;break;}}
            Check(actor!=null && actor.TryGetComponent<ConstructionSite>(out _),"T60 construction has a persistent site");
            var site=actor.GetComponent<ConstructionSite>();var state=site.Progress;
            Check(actor.MaxHP==Mathf.CeilToInt(state.fullHP*.25f) && actor.HP==actor.MaxHP && actor.Barrier==0,"T60 site starts at25percent and no barrier");
            Check(!actor.BuildingOperationAvailable && !RealtimeConstructionRules.IsComplete(actor),"T62 unfinished building is not operational");
            Check(s.FactionState.PlayerAP.Current==before-state.paidAP,"T58 AP paid once on start");
            int initialHP=actor.HP;actor.HP-=2;actor.ApplyHeal(10);
            Check(actor.HP==initialHP-2 && state.damageTaken==2,"T60 site rejects healing and keeps cumulative damage");
            Check(runtime.Capture().construction.Valid,"T86 construction snapshot validates");
            double remaining=state.completeAt-runtime.Elapsed;
            runtime.Tick(remaining-.001,null);
            Check(!RealtimeConstructionRules.IsComplete(actor),"T59 no early completion");
            runtime.Tick(.001,null);
            Check(RealtimeConstructionRules.IsComplete(actor) && actor.HP==state.fullHP-2 && actor.BuildingOperationAvailable,"T60 exact deadline completion carries damage and activates once");
            if(FacilityData.GetMaxLevel(actor)>1)
            {
                resources.SetWhole(new FacilityData.ProductionBundle{Wood=1000,Stone=1000,Water=1000,Iron=1000,MagicOre=1000,Bread=1000,Wheat=1000,Citizen=20});
                s.FactionState.SetAP(Team.Player,60);int oldLevel=actor.Level,oldMax=actor.MaxHP;actor.HP=Mathf.Max(1,oldMax-5);int oldHP=actor.HP;
                Check(build.TryUpgrade(actor),"T63 paid upgrade accepted");
                var upgrade=actor.GetComponent<ConstructionSite>().Progress;
                Check(actor.Level==oldLevel && RealtimeConstructionRules.IsComplete(actor),"T63 original completed level remains usable during upgrade");
                runtime.Tick(upgrade.completeAt-runtime.Elapsed,null);
                Check(actor.Level==oldLevel+1 && actor.MaxHP-actor.HP==oldMax-oldHP,"T63 upgrade preserves old damage, no full heal");
            }
        }
        finally
        {
            if(actor!=null){build.CancelRealtimeConstruction(actor.GetComponent<ConstructionSite>());if(actor!=null && actor.IsAlive)s.SubCrystalSystem.DestroyBuilding(actor);}
            resources.RestoreScaled(oldStock,oldOverflow);resources.Citizen=citizens;s.FactionState.SetAP(Team.Player,oldAP);
            s.EconomySystem.RecalculateCapacity(Team.Player);s.RefreshVision();
        }
        Debug.Log("[RealtimeV06Construction] COMPLETE checks="+checks);
    }
}
#endif
