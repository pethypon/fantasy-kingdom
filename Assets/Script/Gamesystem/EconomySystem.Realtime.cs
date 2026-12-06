using System;
using System.Collections.Generic;
using UnityEngine;

public partial class EconomySystem
{
    const long EconomySliceMs = 5000, LegacyPeriodMs = 30000;
    [Serializable] public sealed class RealtimeActorClock
    {
        public string actor;
        public Team team;
        public bool building;
        public int level;
        public long lastAt, nextAt, progressMs, bonusProgressMs, upkeepProgressMs, unpaidMs;
        public FacilityData.FacilityLevelData recipe;
        public FacilityData.ProductionBundle upkeep;
        [NonSerialized] public Status status;
        [NonSerialized] internal bool due, operating, produce;
        [NonSerialized] internal long sliceMs;
        [NonSerialized] internal RealtimeResourceBundle output;
        [NonSerialized] internal int citizenOutput;
    }
    [Serializable] public sealed class RealtimeNationClock
    {
        public long nextAt, nextGrowthAt, starvationMs, nextDepartureAt;
    }
    [Serializable] public sealed class RealtimeEconomySnapshot
    {
        public long settledAt;
        public uint randomState;
        public int rotation, enemyRotation;
        public RealtimeResourceBundle player, enemy, playerOverflow, enemyOverflow;
        public RealtimeNationClock playerClock, enemyClock;
        public List<RealtimeActorClock> actors = new List<RealtimeActorClock>();
        public bool Valid
        {
            get
            {
                if (settledAt < 0 || settledAt > 31557600000000L || randomState == 0 || rotation < 0 || enemyRotation < 0 || actors == null || actors.Count > 65536
                    || !ClockValid(playerClock,settledAt) || !ClockValid(enemyClock,settledAt)) return false;
                var ids = new HashSet<string>(StringComparer.Ordinal);
                foreach(var a in actors)
                    if(a==null || string.IsNullOrEmpty(a.actor) || a.actor.Length>128 || !ids.Add(a.actor)
                        || a.team!=Team.Player && a.team!=Team.Enemy || a.lastAt<0 || a.lastAt>settledAt || a.nextAt<a.lastAt
                        || a.nextAt>settledAt+EconomySliceMs || a.unpaidMs<0 || a.unpaidMs>=LegacyPeriodMs || a.progressMs<0
                        || a.progressMs>=LegacyPeriodMs*FacilityData.ProductionInterval(a.recipe) || a.bonusProgressMs<0 || a.bonusProgressMs>=LegacyPeriodMs
                        || a.upkeepProgressMs<0 || a.upkeepProgressMs>=LegacyPeriodMs
                        || !RecipeValid(a.recipe) || !BundleValid(a.upkeep)) return false;
                return true;
            }
        }
        static bool ClockValid(RealtimeNationClock c,long now) => c!=null && c.nextAt>=now && c.nextAt<=now+EconomySliceMs
            && c.nextGrowthAt>=now && c.nextGrowthAt<=now+LegacyPeriodMs && c.starvationMs>=0 && c.nextDepartureAt>=0;
        static bool RecipeValid(FacilityData.FacilityLevelData r) => BundleValid(r.Input) && BundleValid(r.Output) && BundleValid(r.Maintenance)
            && BundleValid(r.BonusOutput1) && BundleValid(r.BonusOutput2) && !float.IsNaN(r.BonusChance1) && !float.IsNaN(r.BonusChance2)
            && r.BonusChance1>=0 && r.BonusChance1<=1 && r.BonusChance2>=0 && r.BonusChance2<=1;
        static bool BundleValid(FacilityData.ProductionBundle v) => v.Wood>=0 && v.Stone>=0 && v.Iron>=0 && v.MagicOre>=0
            && v.Wheat>=0 && v.Bread>=0 && v.Water>=0 && v.Citizen>=0;
    }
    readonly Dictionary<string,RealtimeActorClock> realtimeActors = new Dictionary<string,RealtimeActorClock>(StringComparer.Ordinal);
    readonly List<RealtimeActorClock> realtimeSorted = new List<RealtimeActorClock>(64);
    readonly HashSet<string> realtimeFound = new HashSet<string>(StringComparer.Ordinal);
    readonly List<string> realtimeRemoved = new List<string>(32);
    RealtimeNationClock realtimePlayer, realtimeEnemy;
    long realtimeSettledAt;
    long realtimeRevision = -1;
    int realtimePlayerUnitCount=-1,realtimeEnemyUnitCount=-1,realtimePlayerBuildingCount=-1,realtimeEnemyBuildingCount=-1;
    int realtimeRotation,realtimeEnemyRotation;
    uint realtimeRandomState = 0x9e3779b9u;
    bool realtimeInitialized;
    int realtimeSettlementDepth;
    /// <summary>Construction coordinator supplies completion state. Initial/loaded completed actors need no wait.</summary>
    public Func<Status,bool> RealtimeCompletionQuery { get; set; }
    public bool RealtimeEnabled => factionState?.Simultaneous?.Enabled == true && factionState.Simultaneous.Settings.combatVersion >= 6;
    public double NextRealtimeDeadline
    {
        get
        {
            if(!realtimeInitialized)return double.PositiveInfinity;
            long next=Math.Min(realtimePlayer.nextAt,realtimeEnemy.nextAt);
            next=Math.Min(next,Math.Min(realtimePlayer.nextGrowthAt,realtimeEnemy.nextGrowthAt));
            foreach(var a in realtimeActors.Values) next=Math.Min(next,a.nextAt);
            return next/1000d;
        }
    }
    /// <summary>Called after a committed board revision, not a full-board per-frame scan.</summary>
    public void SynchronizeRealtime(double seconds)
    {
        if(!RealtimeEnabled || factionState==null || buildSystem==null)return;
        long now=EconomyMilliseconds(seconds);
        if(!realtimeInitialized)
        {
            realtimeInitialized=true; realtimeSettledAt=now;
            realtimePlayer=new RealtimeNationClock { nextAt=now+EconomySliceMs,nextGrowthAt=now+LegacyPeriodMs };
            realtimeEnemy=new RealtimeNationClock { nextAt=now+EconomySliceMs,nextGrowthAt=now+LegacyPeriodMs };
        }
        var playerUnits=unitSetting!=null?unitSetting.PlayerUnit:null;
        var enemyUnits=unitSetting!=null?unitSetting.EnemyUnit:null;
        var playerBuildings=buildSystem.GetBuildingParent(Team.Player);var enemyBuildings=buildSystem.GetBuildingParent(Team.Enemy);
        int pu=Children(playerUnits),eu=Children(enemyUnits),pb=Children(playerBuildings),eb=Children(enemyBuildings);
        long revision=factionState.Simultaneous.ActionRevision;
        if(realtimeRevision==revision && realtimePlayerUnitCount==pu && realtimeEnemyUnitCount==eu && realtimePlayerBuildingCount==pb && realtimeEnemyBuildingCount==eb)return;
        realtimeRevision=revision;realtimePlayerUnitCount=pu;realtimeEnemyUnitCount=eu;realtimePlayerBuildingCount=pb;realtimeEnemyBuildingCount=eb;
        realtimeFound.Clear();
        CollectRealtimeActors(playerUnits,false,now);CollectRealtimeActors(enemyUnits,false,now);
        CollectRealtimeActors(playerBuildings,true,now);CollectRealtimeActors(enemyBuildings,true,now);
        realtimeRemoved.Clear();
        foreach(var pair in realtimeActors)
            if(!realtimeFound.Contains(pair.Key)) { FlushRealtimeClock(pair.Value,now); realtimeRemoved.Add(pair.Key); }
        foreach(var key in realtimeRemoved)realtimeActors.Remove(key);
        RecalculateCapacity(Team.Player);RecalculateCapacity(Team.Enemy);
        factionState.UpdateCitizenAPBonus(Team.Player);factionState.UpdateCitizenAPBonus(Team.Enemy);
    }
    static int Children(Transform parent) => parent!=null?parent.childCount:0;
    bool RealtimeComplete(Status actor) => RealtimeCompletionQuery==null || RealtimeCompletionQuery(actor);
    void CollectRealtimeActors(Transform parent,bool building,long now)
    {
        if(parent==null)return;
        foreach(Transform child in parent)
        {
            var actor=building?child.GetComponent<Status>():child.GetComponentInChildren<Status>();
            if(actor==null || !actor.IsAlive || actor.team!=Team.Player && actor.team!=Team.Enemy || !RealtimeComplete(actor)
                || !building && actor.type!=Type.Unit)continue;
            string id=actor.ReflectionLifeId;if(string.IsNullOrEmpty(id))continue;
            realtimeFound.Add(id);
            if(!realtimeActors.TryGetValue(id,out var clock))
            {
                clock=new RealtimeActorClock {actor=id,team=actor.team,building=building,lastAt=now,nextAt=now+EconomySliceMs,status=actor};
                ResolveRealtimeRecipe(clock);realtimeActors.Add(id,clock);
                if(building)actor.BuildingOperationAvailable=CanPayRealtime(factionState.GetResources(actor.team),clock.recipe.Maintenance,EconomySliceMs);
            }
            else
            {
                clock.status=actor;
                bool changed=clock.team!=actor.team || clock.level!=actor.Level;
                if(building && !changed)changed=!clock.recipe.Equals(FacilityData.GetProductionLevel(actor,actor.Level,buildSystem.Territory));
                if(changed)
                { FlushRealtimeClock(clock,now);clock.team=actor.team;ResolveRealtimeRecipe(clock);clock.progressMs=clock.bonusProgressMs=0;clock.lastAt=now;clock.nextAt=now+EconomySliceMs; }
            }
        }
    }
    void ResolveRealtimeRecipe(RealtimeActorClock clock)
    {
        var actor=clock.status;clock.level=actor.Level;
        if(clock.building)clock.recipe=FacilityData.GetProductionLevel(actor,actor.Level,buildSystem.Territory);
        else
        {
            var data=actor.GrowthData;
            if(data==null && unitSetting!=null)unitSetting.UnitDataMap.TryGetValue(actor.kind,out data);
            clock.upkeep=data!=null?data.GetFixedUpkeep():default;
        }
    }
    /// <summary>Advance only at chronological deadlines; maintenance/input reservations precede all same-time outputs.</summary>
    public void AdvanceRealtime(double seconds)
    {
        if(!RealtimeEnabled)return;
        SynchronizeRealtime(seconds);if(!realtimeInitialized)return;
        long now=EconomyMilliseconds(seconds);
        int budget=512;
        while(budget-->0)
        {
            long due=EconomyMilliseconds(NextRealtimeDeadline);if(due>now)break;
            realtimeSettlementDepth++;
            try { ProcessRealtimeDeadline(due);realtimeSettledAt=due; }
            finally { realtimeSettlementDepth--; }
        }
        // No source accrual is discarded when a large delta exceeds the processing budget: next deadline remains overdue.
        if(NextRealtimeDeadline>seconds)realtimeSettledAt=now;
    }
    void ProcessRealtimeDeadline(long now)
    {
        if(realtimeForecasting)realtimeForecastAt=now;
        realtimeSorted.Clear();
        foreach(var clock in realtimeActors.Values)
        {
            clock.due=clock.nextAt<=now;clock.output=default;clock.citizenOutput=0;clock.produce=false;
            if(clock.due)realtimeSorted.Add(clock);
        }
        realtimeSorted.Sort(CompareRealtimeActors);
        // Reserve/pay all upkeep before opening support or any output.
        ApplyRealtimePhase(0,now);
        bool playerDue=realtimePlayer.nextAt<=now,enemyDue=realtimeEnemy.nextAt<=now;
        if(playerDue)ApplyRealtimeCrystalIncome(Team.Player,realtimePlayer.nextAt-EconomySliceMs,now);
        if(enemyDue)ApplyRealtimeCrystalIncome(Team.Enemy,realtimeEnemy.nextAt-EconomySliceMs,now);
        // Every input sees the same pre-output stock. Resource deductions reserve the available stock atomically.
        ApplyRealtimePhase(1,now);ApplyRealtimePhase(2,now);
        int playerCount=0,enemyCount=0;
        foreach(var clock in realtimeSorted)if(clock.team==Team.Player)playerCount++;else enemyCount++;
        if(playerCount>0)realtimeRotation=(realtimeRotation%playerCount+1)%playerCount;
        if(enemyCount>0)realtimeEnemyRotation=(realtimeEnemyRotation%enemyCount+1)%enemyCount;
        if(playerDue){ProcessRealtimeCitizens(Team.Player,realtimePlayer,now);realtimePlayer.nextAt=now+EconomySliceMs;}
        if(enemyDue){ProcessRealtimeCitizens(Team.Enemy,realtimeEnemy,now);realtimeEnemy.nextAt=now+EconomySliceMs;}
        ProcessRealtimeGrowth(Team.Player,realtimePlayer,now);ProcessRealtimeGrowth(Team.Enemy,realtimeEnemy,now);
        ClampRealtime(Team.Player);ClampRealtime(Team.Enemy);
    }
    void ApplyRealtimePhase(int phase,long now)
    {
        int playerCount=0;while(playerCount<realtimeSorted.Count && realtimeSorted[playerCount].team==Team.Player)playerCount++;
        for(int side=0;side<2;side++)
        {
            int first=side==0?0:playerCount,count=side==0?playerCount:realtimeSorted.Count-playerCount;
            int rotation=side==0?realtimeRotation:realtimeEnemyRotation;
            int start=count==0?0:rotation%count;
            for(int i=0;i<count;i++)
            {
                var clock=realtimeSorted[first+(start+i)%count];
                if(phase==0)PrepareRealtimeSlice(clock,now);else if(phase==1)ReserveRealtimeProduction(clock);else CompleteRealtimeSlice(clock,now);
            }
        }
    }
    static int CompareRealtimeActors(RealtimeActorClock a,RealtimeActorClock b)
    {int team=a.team.CompareTo(b.team);return team!=0?team:string.CompareOrdinal(a.actor,b.actor);}
    void PrepareRealtimeSlice(RealtimeActorClock clock,long now,bool retiring=false)
    {
        clock.sliceMs=Math.Max(0,now-clock.lastAt);clock.operating=false;
        var live=clock.status;
        if(!retiring && (live==null || !live.IsAlive || live.team!=clock.team || live.ReflectionLifeId!=clock.actor || !RealtimeComplete(live)))
        {clock.sliceMs=0;return;}
        if(realtimeForecasting && !clock.building && realtimeForecastHP.TryGetValue(clock.actor,out int projectedHP) && projectedHP<=0)
        {clock.sliceMs=0;return;}
        var res=RealtimeResources(clock.team);
        if(clock.building)
        {
            clock.operating=PayRealtimeUpkeep(res,clock,clock.recipe.Maintenance);
            if(!realtimeForecasting && clock.status!=null && clock.status.IsAlive)clock.status.BuildingOperationAvailable=clock.operating;
        }
        else
        {
            bool paid=PayRealtimeUpkeep(res,clock,clock.upkeep);
            clock.unpaidMs=paid?Math.Max(0,clock.unpaidMs-clock.sliceMs):SaturatingTime(clock.unpaidMs,clock.sliceMs);
            while(clock.unpaidMs>=LegacyPeriodMs)
            {
                clock.unpaidMs-=LegacyPeriodMs;
                var actor=clock.status;
                if(actor==null || !actor.IsAlive)break;
                if(realtimeForecasting) { ApplyForecastUnpaidDamage(clock);continue; }
                int damage=R2EconomyRules.UnpaidDamage(actor.HP,actor.MaxHP);
                SpecialSkillRuntime.ApplyHpChange(null,actor,damage,HpChangeKind.DirectHpReduction);
                if(!actor.IsAlive){actor.HandleDeathIfDead();break;}
            }
        }
    }
    bool PayRealtimeUpkeep(FactionState.ResourceData res,RealtimeActorClock clock,FacilityData.ProductionBundle cost)
    {
        long progress=SaturatingTime(clock.upkeepProgressMs,clock.sliceMs);
        cost.Citizen=(int)Math.Min(int.MaxValue,(long)Math.Max(0,cost.Citizen)*(progress/LegacyPeriodMs));
        bool paid=TryPayRealtime(res,cost,clock.sliceMs,true);
        if(paid)clock.upkeepProgressMs=progress%LegacyPeriodMs;
        return paid;
    }
    void ReserveRealtimeProduction(RealtimeActorClock clock)
    {
        if(!clock.building || !clock.operating || !clock.recipe.HasProduction)return;
        int interval=FacilityData.ProductionInterval(clock.recipe);
        long nextProgress=SaturatingTime(clock.progressMs,clock.sliceMs);
        if(interval>1)
        {
            clock.progressMs=nextProgress;
            if(nextProgress<LegacyPeriodMs*interval)return;
            clock.progressMs-=LegacyPeriodMs*interval;
            // Failed long-cycle input discards that cycle; no free production debt is banked.
            if(!TryPayRealtime(RealtimeResources(clock.team),clock.recipe.Input,LegacyPeriodMs,false,true))return;
            clock.output=RealtimeResourceBundle.From(clock.recipe.Output,LegacyPeriodMs);clock.citizenOutput=clock.recipe.Output.Citizen;
            clock.produce=true;clock.bonusProgressMs=LegacyPeriodMs;
        }
        else
        {
            // Discrete population inputs are charged only on a completed successful 30s cycle.
            long citizensDue=nextProgress/LegacyPeriodMs;
            var cost=clock.recipe.Input;cost.Citizen=(int)Math.Min(int.MaxValue,(long)Math.Max(0,cost.Citizen)*citizensDue);
            if(!TryPayRealtime(RealtimeResources(clock.team),cost,clock.sliceMs,true,true))return;
            clock.progressMs=nextProgress%LegacyPeriodMs;
            clock.output=RealtimeResourceBundle.From(clock.recipe.Output,clock.sliceMs);
            clock.citizenOutput=(int)Math.Min(int.MaxValue,(long)Math.Max(0,clock.recipe.Output.Citizen)*citizensDue);
            clock.produce=true;clock.bonusProgressMs=SaturatingTime(clock.bonusProgressMs,clock.sliceMs);
        }
    }
    void CompleteRealtimeSlice(RealtimeActorClock clock,long now)
    {
        if(clock.produce)
        {
            var res=RealtimeResources(clock.team);AddRealtimeOutput(res,clock.output);ApplyRealtimeCitizenOutput(clock.team,clock.citizenOutput);
            while(clock.bonusProgressMs>=LegacyPeriodMs)
            {
                clock.bonusProgressMs-=LegacyPeriodMs;
                ApplyRealtimeBonus(res,clock.recipe.BonusChance1,clock.recipe.BonusOutput1,clock.team);
                ApplyRealtimeBonus(res,clock.recipe.BonusChance2,clock.recipe.BonusOutput2,clock.team);
            }
        }
        clock.lastAt=now;clock.nextAt=now+EconomySliceMs;
    }
    void ApplyRealtimeBonus(FactionState.ResourceData res,float chance,FacilityData.ProductionBundle output,Team team)
    {
        if(realtimeForecasting && chance<1)return; // Never disclose or promise future shared random draws.
        if(chance<=0)return;
        uint x=realtimeRandomState;x^=x<<13;x^=x>>17;x^=x<<5;realtimeRandomState=x==0?0x9e3779b9u:x;
        if((realtimeRandomState>>8)*(1d/16777216d)>=Mathf.Clamp01(chance))return;
        AddRealtimeOutput(res,RealtimeResourceBundle.From(output,LegacyPeriodMs));ApplyRealtimeCitizenOutput(team,output.Citizen);
    }
    public void FlushRealtimeActor(Status actor,double seconds)
    {
        if(actor==null || !realtimeInitialized || realtimeSettlementDepth>0)return;
        if(realtimeActors.TryGetValue(actor.ReflectionLifeId,out var clock))FlushRealtimeClock(clock,EconomyMilliseconds(seconds));
    }
    void FlushRealtimeClock(RealtimeActorClock clock,long now)
    {
        if(now<=clock.lastAt)return;
        realtimeSettlementDepth++;
        try { PrepareRealtimeSlice(clock,now,true);ReserveRealtimeProduction(clock);CompleteRealtimeSlice(clock,now);ClampRealtime(clock.team); }
        finally { realtimeSettlementDepth--; }
    }
    static bool CanPayRealtime(FactionState.ResourceData res,FacilityData.ProductionBundle value,long elapsed)
        => res!=null && res.CanSpendScaled(RealtimeResourceBundle.From(value,elapsed)) && res.Citizen>=Math.Max(0,value.Citizen)*(elapsed/LegacyPeriodMs);
    bool TryPayRealtime(FactionState.ResourceData res,FacilityData.ProductionBundle value,long elapsed,bool discreteCitizen=false,bool input=false)
    {
        long citizen=discreteCitizen?Math.Max(0,value.Citizen):(long)Math.Max(0,value.Citizen)*(elapsed/LegacyPeriodMs);
        if(res==null || res.Citizen<citizen || !TrySpendRealtimeScaled(res,RealtimeResourceBundle.From(value,elapsed),input))return false;
        res.Citizen-=(int)citizen;return true;
    }
    void ApplyRealtimeCrystalIncome(Team team,long from,long to)
    {
        if(realtimeForecasting && team!=realtimeForecastTeam)return;
        var parent=crystalSystem!=null?(team==Team.Player?crystalSystem.Playercrystal:crystalSystem.Enemycrystal):null;
        if(parent==null || parent.childCount==0)return;
        var crystal=parent.GetChild(0).GetComponent<Status>();if(crystal==null || !crystal.IsAlive)return;
        var stock=RealtimeResources(team);
        while(from<to)
        {
            int ownTurn=(int)Math.Min(int.MaxValue,from/LegacyPeriodMs+1);
            long boundary=Math.Min(to,((long)ownTurn)*LegacyPeriodMs);
            var income=GetCrystalIncome(ownTurn);var amount=RealtimeResourceBundle.From(income,boundary-from);AddRealtimeOutput(stock,amount);
            if(realtimeForecasting)realtimeForecastOpening+=amount;
            // Opening income authored as population is discrete at a full legacy interval only.
            if(boundary%LegacyPeriodMs==0)ApplyRealtimeCitizenOutput(team,income.Citizen);
            from=boundary;
        }
    }
    void ProcessRealtimeCitizens(Team team,RealtimeNationClock clock,long now)
    {
        if(realtimeForecasting && team!=realtimeForecastTeam)return;
        var res=RealtimeResources(team);
        long needed=RealtimeResourceBundle.Multiply(Math.Max(0,res.Citizen),EconomySliceMs*Math.Max(0,CitizenBreadCost));
        var cost=new RealtimeResourceBundle{Bread=needed};
        if(TrySpendRealtimeScaled(res,cost)) { clock.starvationMs=0;clock.nextDepartureAt=0; }
        else
        {
            long available=res.CaptureScaled().Bread;
            clock.starvationMs=SaturatingTime(clock.starvationMs,EconomySliceMs);
            long grace=(long)Mathf.Clamp(GameAuthoringRules.Active?.starvationGraceTurns??10,1,100)*LegacyPeriodMs;
            if(clock.nextDepartureAt==0)clock.nextDepartureAt=grace;
            if(clock.starvationMs>=clock.nextDepartureAt)
            {
                long oneCitizenBread=(long)Math.Max(0,CitizenBreadCost)*EconomySliceMs;
                int fed=oneCitizenBread>0?(int)Math.Min(res.Citizen,available/oneCitizenBread):res.Citizen;
                res.Citizen=fed;clock.nextDepartureAt=SaturatingTime(clock.nextDepartureAt,LegacyPeriodMs);
            }
            if(realtimeForecasting)realtimeForecastSpent+=new RealtimeResourceBundle{Bread=available};
            res.ClearBread();
        }
        if(!realtimeForecasting)
        {factionState.GetNation(team).StarvationCounter=(int)Math.Min(int.MaxValue,clock.starvationMs/LegacyPeriodMs);factionState.UpdateCitizenAPBonus(team);}
    }
    void ProcessRealtimeGrowth(Team team,RealtimeNationClock clock,long now)
    {
        if(clock.nextGrowthAt>now || realtimeForecasting && team!=realtimeForecastTeam)return;
        var res=RealtimeResources(team);
        if(res.Citizen<factionState.GetCitizenCap(team) && res.Bread>0 && TrySpendRealtimeScaled(res,new RealtimeResourceBundle{Bread=FactionState.ResourceData.Scale}))
        {res.Citizen++;clock.nextGrowthAt=now+LegacyPeriodMs;if(!realtimeForecasting)factionState.UpdateCitizenAPBonus(team);}
        else clock.nextGrowthAt=now+EconomySliceMs;
    }
    void ApplyRealtimeCitizenOutput(Team team,int requested)
    {
        if(requested<=0)return;
        if(realtimeForecasting && team!=realtimeForecastTeam)return;
        var res=RealtimeResources(team);
        int gain=Math.Min(requested,Math.Max(0,factionState.GetCitizenCap(team)-res.Citizen));gain=Math.Min(gain,res.Bread);
        if(gain<=0)return;
        TrySpendRealtimeScaled(res,new RealtimeResourceBundle{Bread=(long)gain*FactionState.ResourceData.Scale});res.Citizen+=gain;
        if(!realtimeForecasting)factionState.UpdateCitizenAPBonus(team);
    }
    void ClampRealtime(Team team)
    {
        if(realtimeForecasting && team!=realtimeForecastTeam)return;
        int bonus=factionState.GetNation(team).ResourceCapacity;
        if(IsResourceCapacityEnforced(bonus))RealtimeResources(team).ClampScaled(factionState.GetResourceCap(team));
    }
    public double RealtimeUnpaidLossRemaining(Status actor)
        => actor!=null && realtimeActors.TryGetValue(actor.ReflectionLifeId,out var c)?Math.Max(0,LegacyPeriodMs-c.unpaidMs)/1000d:double.PositiveInfinity;
    public double RealtimeNextProductionRemaining(Status actor,double seconds)
        => actor!=null && realtimeActors.TryGetValue(actor.ReflectionLifeId,out var c)?Math.Max(0,c.nextAt-EconomyMilliseconds(seconds))/1000d:double.PositiveInfinity;
    public RealtimeEconomySnapshot CaptureRealtime()
    {
        if(!realtimeInitialized)return null;
        var snapshot=new RealtimeEconomySnapshot{settledAt=realtimeSettledAt,randomState=realtimeRandomState,rotation=realtimeRotation,enemyRotation=realtimeEnemyRotation,
            player=factionState.PlayerResources.CaptureScaled(),enemy=factionState.EnemyResources.CaptureScaled(),
            playerOverflow=factionState.PlayerResources.CaptureOverflowScaled(),enemyOverflow=factionState.EnemyResources.CaptureOverflowScaled(),
            playerClock=CopyNationClock(realtimePlayer),enemyClock=CopyNationClock(realtimeEnemy)};
        foreach(var clock in realtimeActors.Values)snapshot.actors.Add(CopyActorClock(clock));
        snapshot.actors.Sort(CompareRealtimeActors);return snapshot;
    }
    public void RestoreRealtime(RealtimeEconomySnapshot snapshot)
    {
        if(snapshot==null || !snapshot.Valid)return;
        realtimeInitialized=true;realtimeSettledAt=snapshot.settledAt;realtimeRandomState=snapshot.randomState;realtimeRotation=snapshot.rotation;realtimeEnemyRotation=snapshot.enemyRotation;
        realtimePlayer=CopyNationClock(snapshot.playerClock);realtimeEnemy=CopyNationClock(snapshot.enemyClock);
        factionState.PlayerResources.RestoreScaled(snapshot.player,snapshot.playerOverflow);factionState.EnemyResources.RestoreScaled(snapshot.enemy,snapshot.enemyOverflow);
        realtimeActors.Clear();foreach(var clock in snapshot.actors)realtimeActors.Add(clock.actor,CopyActorClock(clock));
        realtimeRevision=-1;
    }
    static RealtimeNationClock CopyNationClock(RealtimeNationClock c) => new RealtimeNationClock{nextAt=c.nextAt,nextGrowthAt=c.nextGrowthAt,starvationMs=c.starvationMs,nextDepartureAt=c.nextDepartureAt};
    static RealtimeActorClock CopyActorClock(RealtimeActorClock c) => new RealtimeActorClock{actor=c.actor,team=c.team,building=c.building,level=c.level,
        lastAt=c.lastAt,nextAt=c.nextAt,progressMs=c.progressMs,bonusProgressMs=c.bonusProgressMs,upkeepProgressMs=c.upkeepProgressMs,unpaidMs=c.unpaidMs,recipe=c.recipe,upkeep=c.upkeep};
    static long EconomyMilliseconds(double seconds)
    {
        if(double.IsNaN(seconds) || seconds<=0)return 0;if(double.IsPositiveInfinity(seconds))return long.MaxValue;
        return (long)Math.Min(31557600000000d,Math.Round(seconds*1000d,MidpointRounding.AwayFromZero));
    }
    static long SaturatingTime(long a,long b) => a>31557600000000L-b?31557600000000L:a+b;
}
