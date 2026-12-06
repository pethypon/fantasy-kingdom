using System;
using System.Collections.Generic;
using UnityEngine;

public partial class EconomySystem
{
    sealed class SplitSource
    {
        public Status owner;
        public string actor;
        public int level;
        public bool eligible;
        public FacilityData.ProductionBundle output;
    }
    readonly List<SplitSource> splitSources = new List<SplitSource>(32);
    int splitSourceCount;
    readonly List<SimultaneousProductionLedger.Producer> splitProducers = new List<SimultaneousProductionLedger.Producer>(32);
    int splitPlayerChildren = -1, splitEnemyChildren = -1, splitContentRevision = -1;
    long splitActionRevision = -1;
    Action<Team, FacilityData.ProductionBundle> splitPayout;
    public static bool SplitProductionEnabled(SimultaneousRuntime runtime)
        => runtime?.Enabled == true && runtime.Settings.combatVersion >= 3 && runtime.Settings.fractionalProduction
            && Math.Abs(runtime.Settings.roundSeconds - 30) < .0001;

    /// <summary>All upgrade levels must stay independent. This prevents switching to a processing recipe to doublecollect.</summary>
    public static bool CanSplitProduction(Status actor, FacilityData.FacilityLevelData current)
    {
        if (actor == null || !actor.IsAlive || actor.type != Type.Building || actor.team != Team.Player && actor.team != Team.Enemy
            || !SimultaneousProductionLedger.EligibleRecipe(current)) return false;
        for (int level = 1, maximum = FacilityData.GetMaxLevel(actor); level <= maximum; level++)
            if (!SimultaneousProductionLedger.EligibleRecipe(FacilityData.GetLevel(actor, level))) return false;
        return true;
    }
    public static bool CanSplitDefinition(FacilityKind kind, FacilityDefinitionData definition, FacilityData.FacilityLevelData current)
    {
        if (!SimultaneousProductionLedger.EligibleRecipe(current)) return false;
        int maximum = definition != null ? definition.GetInfo().MaxLevel : FacilityData.GetMaxLevel(kind);
        for (int level = 1; level <= maximum; level++)
            if (!SimultaneousProductionLedger.EligibleRecipe(definition != null ? definition.GetLevel(level) : FacilityData.GetLevel(kind, level))) return false;
        return true;
    }
    public void TickSplitProduction(double delta, SimultaneousProductionLedger ledger)
    {
        var runtime = factionState?.Simultaneous;
        if (!SplitProductionEnabled(runtime) || ledger == null || buildSystem == null || factionState == null) return;
        var playerParent = buildSystem.GetBuildingParent(Team.Player);
        var enemyParent = buildSystem.GetBuildingParent(Team.Enemy);
        int playerChildren = playerParent != null ? playerParent.childCount : 0;
        int enemyChildren = enemyParent != null ? enemyParent.childCount : 0;
        if (splitPlayerChildren != playerChildren || splitEnemyChildren != enemyChildren
            || splitContentRevision != GameContentRevision.Revision || splitActionRevision != runtime.ActionRevision)
        {
            splitSourceCount = 0;
            CollectSplitSources(playerParent); CollectSplitSources(enemyParent);
            splitPlayerChildren = playerChildren; splitEnemyChildren = enemyChildren;
            splitContentRevision = GameContentRevision.Revision; splitActionRevision = runtime.ActionRevision;
        }
        splitProducers.Clear();
        for (int sourceIndex = 0; sourceIndex < splitSourceCount; sourceIndex++)
        {
            var source = splitSources[sourceIndex];
            var actor = source.owner;
            if (actor == null || !actor.IsAlive || actor.ReflectionLifeId != source.actor) continue;
            if (source.level != actor.Level) ResolveSplitSource(source);
            if (!source.eligible || !actor.BuildingOperationAvailable) continue;
            splitProducers.Add(new SimultaneousProductionLedger.Producer { actor = source.actor, team = actor.team, output = source.output });
        }
        if (splitPayout == null) splitPayout = ApplySplitProduction;
        ledger.Tick(delta, splitProducers, splitPayout);
    }
    void CollectSplitSources(Transform parent)
    {
        if (parent == null) return;
        foreach (Transform child in parent)
        {
            var actor = child.GetComponent<Status>();
            if (actor == null || !actor.IsAlive) continue;
            if (splitSourceCount == splitSources.Count) splitSources.Add(new SplitSource());
            var source = splitSources[splitSourceCount++]; source.owner = actor; source.actor = actor.ReflectionLifeId;
            ResolveSplitSource(source);
        }
    }
    void ResolveSplitSource(SplitSource source)
    {
        var actor = source.owner;
        var recipe = FacilityData.GetProductionLevel(actor, actor.Level, buildSystem.Territory);
        source.level = actor.Level; source.eligible = CanSplitProduction(actor, recipe); source.output = recipe.Output;
    }
    void ApplySplitProduction(Team team, FacilityData.ProductionBundle output)
    {
        var res = factionState.GetResources(team);
        if (res == null) return;
        // Saturate before the shared adder, then apply the same warehouse cap. Overflow is discarded, never banked.
        output.Wood = Headroom(res.Wood, output.Wood); output.Stone = Headroom(res.Stone, output.Stone);
        output.Iron = Headroom(res.Iron, output.Iron); output.MagicOre = Headroom(res.MagicOre, output.MagicOre);
        output.Wheat = Headroom(res.Wheat, output.Wheat); output.Bread = Headroom(res.Bread, output.Bread);
        output.Water = Headroom(res.Water, output.Water); output.Citizen = 0;
        FacilityData.AddProduction(res, output);
        int warehouseBonus = factionState.GetNation(team).ResourceCapacity;
        if (IsResourceCapacityEnforced(warehouseBonus)) ClampResources(res, warehouseBonus);
        if (CombatRuleTelemetry.Enabled) CombatRuleTelemetry.Record("sim_production", cause: team.ToString());
    }
    static int Headroom(int stock, int output)
        => (int)Math.Min(Math.Max(0, output), (long)int.MaxValue - stock);
}
