using System;
using System.Collections.Generic;
using UnityEngine;

public partial class BuildSystem
{
    [Serializable] public sealed class RealtimeSnapshot
    {
        public List<ConstructionSite.State> sites=new List<ConstructionSite.State>();
        public List<FacilityTiming> definitions=new List<FacilityTiming>();
        public bool Valid
        {
            get
            {
                if(sites==null || sites.Count>4096 || definitions==null || definitions.Count>4096)return false;
                var ids=new HashSet<string>();
                foreach(var state in sites) if(state==null || string.IsNullOrEmpty(state.actorLifeId) || !ids.Add(state.actorLifeId)
                    || state.targetLevel<1 || state.fullHP<1 || state.damageTaken<0 || state.paidAP<0
                    || !Finite(state.startedAt) || !Finite(state.completeAt) || state.startedAt<0 || state.completeAt<state.startedAt)return false;
                return true;
            }
        }
    }
    [Serializable] public sealed class FacilityTiming
    {public string definitionId;public FacilityKind kind;public double construction,upgrade;}
    readonly List<ConstructionSite> constructionSites=new List<ConstructionSite>();
    readonly List<FacilityTiming> constructionDefinitions=new List<FacilityTiming>();
    public readonly List<string> RealtimeConstructionErrors=new List<string>();
    bool constructionDirty=true,constructionDefinitionsCaptured;
    double constructionNext=double.PositiveInfinity;
    bool RealtimeConstructionEnabled=>turnGenerator?.Simultaneous?.RealtimeV06==true;
    static bool Finite(double v)=>!double.IsNaN(v) && !double.IsInfinity(v);
    public double NextRealtimeConstructionDeadline=>constructionNext;
    public void NotifyRealtimeBoardChanged(){if(RealtimeConstructionEnabled){constructionDirty=true;constructionNext=Math.Min(constructionNext,turnGenerator.Simultaneous.Elapsed);}}
    void CaptureConstructionDefinitions()
    {
        if(constructionDefinitionsCaptured)return;
        constructionDefinitionsCaptured=true;constructionDefinitions.Clear();RealtimeConstructionErrors.Clear();
        foreach(var pair in FacilityData.Table)
            AddConstructionDefinition(FacilityAuthoringCatalog.Loaded?.FindStandard(pair.Key),pair.Key);
        var catalog=FacilityAuthoringCatalog.Loaded;
        if(catalog!=null)foreach(var definition in catalog.buildings)
            if(definition!=null)AddConstructionDefinition(definition,definition.behaviourKind);
    }
    void AddConstructionDefinition(FacilityDefinitionData definition,FacilityKind kind)
    {
        string id=definition!=null?definition.definitionId:"kind:"+kind;
        foreach(var entry in constructionDefinitions)if(entry.definitionId==id)return;
        double build=definition!=null && definition.useAuthoredConstructionTiming?definition.constructionSeconds:RealtimeConstructionRules.DefaultConstructionSeconds(kind);
        double upgrade=definition!=null && definition.useAuthoredConstructionTiming?definition.upgradeSeconds:RealtimeConstructionRules.DefaultUpgradeSeconds(kind);
        if(!Finite(build) || build<=0 || !Finite(upgrade) || upgrade<0)RealtimeConstructionErrors.Add(id+": 工事時間が無効です");
        constructionDefinitions.Add(new FacilityTiming{definitionId=id,kind=kind,construction=build,upgrade=upgrade});
    }
    FacilityTiming ConstructionTiming(FacilityDefinitionData definition,FacilityKind kind)
    {
        CaptureConstructionDefinitions();string id=definition!=null?definition.definitionId:"kind:"+kind;
        foreach(var entry in constructionDefinitions)if(entry.definitionId==id)return entry;
        // A mid-match new definition cannot silently become a new rule in this match.
        RealtimeConstructionErrors.Add(id+": 試合開始時の工事定義に未登録です");return null;
    }
    public bool TryStartRealtimeConstruction(Vector3Int pos,FacilityKind kind,Team team,FacilityDefinitionData definition=null)
    {
        var runtime=turnGenerator?.Simultaneous;
        if(runtime?.RealtimeV06!=true)return false;
        if(!runtime.IsCommitting)return runtime.TryCommit(null,()=>TryStartRealtimeConstructionCore(pos,kind,team,definition),out _);
        return TryStartRealtimeConstructionCore(pos,kind,team,definition);
    }
    bool TryStartRealtimeConstructionCore(Vector3Int pos,FacilityKind kind,Team team,FacilityDefinitionData definition)
    {
        if(team!=Team.Player && team!=Team.Enemy || constructionSites.Count>=4096)return false;
        if(definition!=null)kind=definition.behaviourKind;
        if(!FacilityData.Table.TryGetValue(kind,out var info))return false;
        if(definition!=null)
        {if(GetCostFailure(definition,team)!=null)return false;info=definition.GetInfo();}
        else if(!apsystem.CanBuild(team,kind,factionState))return false;
        bool sub=FacilityData.IsSubCrystal(kind);
        if(HasBuildingAt(pos) || sub && (subCrystalSystem==null || !subCrystalSystem.CanPlaceSubCrystal(pos,team))
            || !sub && !AICheckCanPlace(pos,team,kind))return false;
        var timing=ConstructionTiming(definition??FacilityAuthoringCatalog.Loaded?.FindStandard(kind),kind);
        if(timing==null || !Finite(timing.construction) || timing.construction<=0)return false;
        double now=turnGenerator.Simultaneous.Elapsed;
        var state=new ConstructionSite.State{owner=team,facility=kind,definitionId=definition!=null?definition.definitionId:null,
            cell=pos,targetLevel=1,fullHP=info.HP,initialSiteHP=Mathf.Max(1,Mathf.CeilToInt(info.HP*.25f)),paidAP=info.APCost,
            paidCost=info.BuildCost,startedAt=now,completeAt=now+timing.construction,
            completedType=FacilityData.IsWall(kind)?Type.Wall:Type.Building,subCrystalReserved=sub,generation=1};
        var building=InstantiateBuilding(pos,kind,team,definition,state);
        if(building==null)return false;
        if(definition!=null)apsystem.ConsumeBuild(team,definition,factionState);else apsystem.ConsumeBuild(team,kind,factionState);
        if(sub)factionState.ModifySubCrystals(team,-1);
        _lastPlacedBuilding=building;NotifyRealtimeBoardChanged();
        turnGenerator.Systems.RefreshVision();return true;
    }
    bool TryStartRealtimeUpgrade(Status target)
    {
        var runtime=turnGenerator?.Simultaneous;if(runtime?.RealtimeV06!=true || target==null)return false;
        if(!runtime.IsCommitting)return runtime.TryCommit(null,()=>TryStartRealtimeUpgradeCore(target),out _);
        return TryStartRealtimeUpgradeCore(target);
    }
    bool TryStartRealtimeUpgradeCore(Status target)
    {
        if(target==null || !target.IsAlive || !RealtimeConstructionRules.IsComplete(target)
            || target.team!=Team.Player && target.team!=Team.Enemy || !territorysystem.IsInTerritory(GridHelper.ToGrid(target.transform.position),target.team))return false;
        var site=target.GetComponent<ConstructionSite>();if(site!=null && site.IsUpgrading)return false;
        int level=Mathf.Max(1,target.Level);if(level>=FacilityData.GetMaxLevel(target))return false;
        var resources=factionState.GetResources(target.team);
        if(!FacilityData.CanUpgrade(resources,factionState.GetAP(target.team),target,level))return false;
        var definition=target.AuthoredFacility??FacilityAuthoringCatalog.Loaded?.FindStandard(target.facilityKind);
        var timing=ConstructionTiming(definition,target.facilityKind);if(timing==null || timing.upgrade<=0)return false;
        var next=FacilityData.GetLevel(target,level+1);
        FacilityData.Consume(resources,next.UpgradeCost);factionState.ModifyAP(target.team,-next.UpgradeAP);
        if(site==null)site=target.gameObject.AddComponent<ConstructionSite>();
        double now=turnGenerator.Simultaneous.Elapsed;site.Owner=this;
        site.Progress=new ConstructionSite.State{actorLifeId=target.ReflectionLifeId,owner=target.team,facility=target.facilityKind,
            definitionId=target.authoredFacilityId,cell=GridHelper.ToGrid(target.transform.position),targetLevel=level+1,fullHP=next.HP,
            paidCost=next.UpgradeCost,paidAP=next.UpgradeAP,startedAt=now,completeAt=now+timing.upgrade,upgrade=true,
            completedType=target.type,generation=(site.Progress?.generation??0)+1};
        if(!constructionSites.Contains(site))constructionSites.Add(site);NotifyRealtimeBoardChanged();return true;
    }
    void InitializeConstructionSite(Status actor,ConstructionSite.State state)
    {
        var site=actor.gameObject.AddComponent<ConstructionSite>();site.Owner=this;
        actor.HP=state.initialSiteHP;actor.MaxHP=state.initialSiteHP;actor.ATK=0;actor.DEF=0;actor.Barrier=0;
        actor.type=Type.Building;actor.BuildingOperationAvailable=false;
        state.actorLifeId=actor.ReflectionLifeId;site.Progress=state;constructionSites.Add(site);
        constructionNext=Math.Min(constructionNext,state.completeAt);constructionDirty=true;
    }
    public void AdvanceRealtimeConstruction(double now)
    {
        if(!RealtimeConstructionEnabled || !Finite(now) || !constructionDirty && now+1e-7<constructionNext)return;
        constructionDirty=false;constructionNext=double.PositiveInfinity;
        for(int i=constructionSites.Count-1;i>=0;i--)
        {
            var site=constructionSites[i];var state=site!=null?site.Progress:null;var actor=site!=null?site.GetComponent<Status>():null;
            if(state==null || state.completed){constructionSites.RemoveAt(i);continue;}
            if(actor==null || !actor.IsAlive || actor.ReflectionLifeId!=state.actorLifeId || actor.team!=state.owner)
            {CancelRealtimeConstruction(site);continue;}
            bool sub=state.facility==FacilityKind.SubCrystal;
            if(!sub && !territorysystem.IsInTerritory(state.cell,state.owner))
            {site.StopReason="領地外になったため工事取消";CancelRealtimeConstruction(site);continue;}
            if(now+1e-7<state.completeAt){constructionNext=Math.Min(constructionNext,state.completeAt);continue;}
            if(!state.upgrade && !RealtimeConstructionRules.AllowsUnitCoexistence(state.facility) && moveGenerator.IsOccupied(GridHelper.ToUnitPoint(state.cell)))
            {
                site.StopReason="駒がいるため完成待ち";
                if(now>=state.completeAt+15-1e-7){CancelRealtimeConstruction(site);continue;}
                constructionNext=Math.Min(constructionNext,state.completeAt+15);continue;
            }
            if(!mapcreate.HasTileAt(state.cell.x,state.cell.z) || mapcreate.Environment.BlocksMovement(state.cell.x,state.cell.z))
            {CancelRealtimeConstruction(site);continue;}
            if(state.upgrade)turnGenerator.Systems.EconomySystem?.FlushRealtimeActor(actor,now);
            int oldHP=actor.HP,oldMax=actor.MaxHP;
            state.completed=true;site.CompletedAt=now;site.StopReason=null;actor.type=state.completedType;
            if(state.upgrade)
            {
                actor.Level=state.targetLevel;var level=FacilityData.GetLevel(actor,actor.Level);
                actor.MaxHP=level.HP;actor.HP=Mathf.Min(level.HP,oldHP+Mathf.Max(0,level.HP-oldMax));actor.ATK=level.ATK;actor.DEF=level.DEF;
            }
            else
            {
                var level=FacilityData.GetLevel(actor,1);actor.MaxHP=state.fullHP;actor.HP=Mathf.Max(1,state.fullHP-state.damageTaken);
                actor.ATK=level.ATK;actor.DEF=level.DEF;actor.ResetBarrier();
                if(FacilityData.IsWall(state.facility))moveGenerator.AddOccupied(GridHelper.ToUnitPoint(state.cell));
                if(sub)
                {subCrystalSystem?.ExpandTerritory(actor.gameObject,actor.team);turnGenerator.Systems.DungeonSystem?.ActivateFromSubCrystal(state.cell,actor.team);}
            }
            actor.BuildingOperationAvailable=true;StatusBalanceRefresh.RecordDefinitionBaseline(actor);
            turnGenerator.Simultaneous.MarkBoardChanged();
            constructionSites.RemoveAt(i);EconomySystem.RecalculateCapacity(this,factionState,actor.team);
            turnGenerator.Systems.EconomySystem?.SynchronizeRealtime(now);turnGenerator.Systems.RefreshVision();BoardActionFeedback.Build(actor);
        }
    }
    public bool CancelRealtimeConstruction(ConstructionSite site)
    {
        if(site==null || site.Progress==null || site.Progress.completed)return false;
        var state=site.Progress;constructionSites.Remove(site);state.completed=true;state.generation++;
        if(state.upgrade){site.Progress=null;NotifyRealtimeBoardChanged();return true;}
        if(state.subCrystalReserved)subCrystalSystem?.ScheduleRealtimeReturn(state.owner);
        var actor=site.GetComponent<Status>();if(actor!=null)subCrystalSystem?.DestroyBuilding(actor);
        NotifyRealtimeBoardChanged();return true;
    }
    internal void NotifyConstructionRemoved(ConstructionSite site)
    {
        if(site==null || site.Progress==null || site.Progress.completed)return;
        if(site.Progress.subCrystalReserved)subCrystalSystem?.ScheduleRealtimeReturn(site.Progress.owner);
        site.Progress.completed=true;constructionSites.Remove(site);NotifyRealtimeBoardChanged();
    }
    public RealtimeSnapshot CaptureRealtimeConstruction()
    {
        CaptureConstructionDefinitions();var snapshot=new RealtimeSnapshot();
        foreach(var site in constructionSites)if(site!=null && site.Progress!=null && !site.Progress.completed)snapshot.sites.Add(site.Progress.Copy());
        foreach(var timing in constructionDefinitions)snapshot.definitions.Add(new FacilityTiming{definitionId=timing.definitionId,kind=timing.kind,construction=timing.construction,upgrade=timing.upgrade});
        return snapshot;
    }
    public void RestoreRealtimeConstruction(RealtimeSnapshot snapshot)
    {
        constructionSites.Clear();constructionDefinitions.Clear();constructionDefinitionsCaptured=snapshot!=null;
        if(snapshot==null){CaptureConstructionDefinitions();NotifyRealtimeBoardChanged();return;}
        if(!snapshot.Valid)throw new ArgumentException("工事保存データが無効です");
        foreach(var timing in snapshot.definitions)constructionDefinitions.Add(new FacilityTiming{definitionId=timing.definitionId,kind=timing.kind,construction=timing.construction,upgrade=timing.upgrade});
        foreach(var state in snapshot.sites)
        {
            var parent=GetBuildingParent(state.owner);if(parent==null)continue;
            for(int i=0;i<parent.childCount;i++)
            {
                var actor=parent.GetChild(i).GetComponent<Status>();if(actor==null || actor.ReflectionLifeId!=state.actorLifeId)continue;
                var site=actor.GetComponent<ConstructionSite>()??actor.gameObject.AddComponent<ConstructionSite>();
                site.Owner=this;site.Progress=state.Copy();constructionSites.Add(site);
                if(!state.upgrade){actor.type=Type.Building;actor.ATK=0;actor.DEF=0;actor.Barrier=0;actor.BuildingOperationAvailable=false;}
                break;
            }
        }
        NotifyRealtimeBoardChanged();
    }
}
