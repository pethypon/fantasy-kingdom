using System;
using System.Collections.Generic;
using UnityEngine;

public enum EconomicState { Healthy, Warning, Crisis, Collapse }

public readonly struct RecruitmentForecastResult
{
    public readonly EconomyForecastResult Economy;
    public readonly int Scheduled, FirstRecruitTurn;
    public readonly string Reason;
    internal RecruitmentForecastResult(EconomyForecastResult economy, int scheduled, int firstTurn, string reason)
    { Economy = economy; Scheduled = scheduled; FirstRecruitTurn = firstTurn; Reason = reason; }
}

public readonly struct EconomyForecastResult
{
    public readonly EconomicState State;
    public readonly float NetBreadPerTurn, BreadCoverageTurns, MinimumBread;
    public readonly bool BreadPaymentFailed, UpkeepPaymentFailed, ImportantProductionStopped;
    public readonly int MandatoryFailureMask, InputFailureMask, FirstTurnMandatoryFailureMask, FirstTurnInputFailureMask;
    public readonly int ExpectedUnitHPDamage, ExpectedUnitDeaths;

    public EconomyForecastResult(EconomicState state, float net, float coverage, float minimum, bool bread, bool upkeep,
        bool stopped, int mandatoryMask = 0, int inputMask = 0, int firstMandatoryMask = 0, int firstInputMask = 0,
        int expectedUnitHPDamage = 0, int expectedUnitDeaths = 0)
    {
        State = state; NetBreadPerTurn = net; BreadCoverageTurns = coverage; MinimumBread = minimum;
        BreadPaymentFailed = bread; UpkeepPaymentFailed = upkeep; ImportantProductionStopped = stopped;
        MandatoryFailureMask = mandatoryMask; InputFailureMask = inputMask;
        FirstTurnMandatoryFailureMask = firstMandatoryMask; FirstTurnInputFailureMask = firstInputMask;
        ExpectedUnitHPDamage = expectedUnitHPDamage; ExpectedUnitDeaths = expectedUnitDeaths;
    }

    internal EconomyForecastResult WithState(EconomicState state) => new EconomyForecastResult(state, NetBreadPerTurn,
        BreadCoverageTurns, MinimumBread, BreadPaymentFailed, UpkeepPaymentFailed, ImportantProductionStopped,
        MandatoryFailureMask, InputFailureMask, FirstTurnMandatoryFailureMask, FirstTurnInputFailureMask,
        ExpectedUnitHPDamage, ExpectedUnitDeaths);
}

/// <summary>Own-side, conservative bounded forecast. Private copies never change live resources or actor state.</summary>
public sealed class StrategicEconomyForecast
{
    internal const int ResourceCount = 8;
    const int BreadIndex = (int)ResourceKind.Bread;
    const int CitizenIndex = (int)ResourceKind.Citizen;
    readonly List<Status> buildings = new List<Status>(32);
    readonly List<FacilityData.FacilityLevelData> recipes = new List<FacilityData.FacilityLevelData>(32);
    readonly List<Status> recipeActors = new List<Status>(32);
    readonly List<FacilityData.ProductionBundle> upkeeps = new List<FacilityData.ProductionBundle>(32);
    readonly List<int> unitInitialHP = new List<int>(32), unitMaximumHP = new List<int>(32), projectedUnitHP = new List<int>(32);
    readonly List<int> scheduledRecruitHP = new List<int>(3);
    readonly double[] stock = new double[ResourceCount], produced = new double[ResourceCount], demanded = new double[ResourceCount];
    readonly double[] nominalDemand = new double[ResourceCount];
    readonly double[] temporaryIncome = new double[ResourceCount];
    readonly double[] probableProduction = new double[ResourceCount];
    bool[] operatingRecipes = Array.Empty<bool>();
    bool[] splitRecipes = Array.Empty<bool>();
    readonly float[,] chainEdges = new float[ResourceCount, ResourceCount];
    AIBoardState preparedBoard;
    int generation = -1, reserveOverride, forecastOverride, citizenCapacity, warehouseBonus;
    // Retain the full totals: an upgrade can reduce one building's capacity after the total has saturated.
    long citizenCapacityTotal, warehouseCapacityTotal;
    int contentRevision = -1;
    Snapshot baseline;
    StrategicProductionDemand growthDemand, recoveryDemand;
    readonly RecruitmentSchedule recruitmentSchedule = new RecruitmentSchedule();
    sealed class RecruitmentSchedule
    {
        public IReadOnlyList<UnitData> Units;
        public int Scheduled, FirstTurn, CitizenReserve;
        public string Reason;
    }
    public int PreparedCitizenCapacity => citizenCapacity;
    public int PreparedResourceCapacity => FactionState.BaseResourceCap + warehouseBonus;

    sealed class Snapshot
    {
        public readonly float[] Initial = new float[ResourceCount], Production = new float[ResourceCount];
        public readonly float[] Mandatory = new float[ResourceCount], Projected = new float[ResourceCount];
        public readonly float[] PermanentProduction = new float[ResourceCount], TemporaryIncome = new float[ResourceCount];
        public readonly int[] ProducerCounts = new int[ResourceCount];
        public readonly float[] PotentialProduction = new float[ResourceCount];
        public readonly int[] PotentialSourceCounts = new int[ResourceCount];
        public float NaturalCitizenGrowthPerTurn;
        public EconomyForecastResult Result;
    }

    // Preserve the existing assignable API; defaults now come from authorable policy.
    public int ReserveTurns
    {
        get => reserveOverride > 0 ? reserveOverride : AIEconomySettings.Active.BreadReserveTurns;
        set { reserveOverride = Mathf.Clamp(value, 1, 8); InvalidateDiagnosis(); }
    }
    public int ForecastTurns
    {
        get => forecastOverride > 0 ? forecastOverride : Mathf.Clamp(AIEconomySettings.Active.forecastTurns, 1, 8);
        set { forecastOverride = Mathf.Clamp(value, 1, 8); InvalidateDiagnosis(); }
    }
    void InvalidateDiagnosis() { baseline = null; growthDemand = null; recoveryDemand = null; }

    public void Prepare(AIBoardState board)
    {
        if (preparedBoard != board || generation != board?.Generation || contentRevision != GameContentRevision.Revision)
        { unitInitialHP.Clear(); unitMaximumHP.Clear(); }
        if (board == null)
        {
            preparedBoard = null; generation = -1; InvalidateDiagnosis(); recipes.Clear(); recipeActors.Clear(); upkeeps.Clear();
            citizenCapacity = FactionState.BaseCitizenCap; warehouseBonus = 0;
            citizenCapacityTotal = citizenCapacity; warehouseCapacityTotal = 0;
            Array.Clear(nominalDemand, 0, ResourceCount);
            return;
        }
        if (preparedBoard == board && generation == board.Generation && contentRevision == GameContentRevision.Revision) return;
        contentRevision = GameContentRevision.Revision;
        preparedBoard = board; generation = board.Generation;
        InvalidateDiagnosis(); recipes.Clear(); recipeActors.Clear(); upkeeps.Clear(); Array.Clear(nominalDemand, 0, ResourceCount);
        citizenCapacity = FactionState.BaseCitizenCap; warehouseBonus = 0;
        citizenCapacityTotal = citizenCapacity; warehouseCapacityTotal = 0;
        board.CollectOwnBuildings(buildings);
        foreach (var actor in buildings)
        {
            if (actor == null || !actor.IsAlive || actor.team != board.ActorTeam) continue;
            var recipe = AIConstructionEconomy.ExistingRecipe(actor, actor.Level, board);
            var kind = actor.facilityKind;
            bool special = kind == FacilityKind.House || kind == FacilityKind.LuxuryHouse || kind == FacilityKind.Warehouse || kind == FacilityKind.Barracks;
            if (kind == FacilityKind.House || kind == FacilityKind.LuxuryHouse) citizenCapacityTotal += recipe.SpecialValue;
            if (kind == FacilityKind.Warehouse) warehouseCapacityTotal += recipe.SpecialValue;
            // Legacy special buildings bypass recipes; authored versions may produce or pay upkeep.
            if (special && !FacilityData.HasAuthoredRecipe(actor)) continue;
            recipes.Add(recipe); recipeActors.Add(actor); AddTo(nominalDemand, recipe.Maintenance);
            if (recipe.HasProduction) AddTo(nominalDemand, recipe.Input, 1d / FacilityData.ProductionInterval(recipe));
        }
        citizenCapacity = ClampCitizenCapacity(citizenCapacityTotal);
        warehouseBonus = ClampWarehouseBonus(warehouseCapacityTotal);
        foreach (var actor in board.AliveEnemyUnits)
        {
            if (actor == null || !actor.IsAlive || actor.type != Type.Unit) continue;
            var definition = actor.GrowthData ?? board.ResolveUnitDefinition(actor.kind);
            if (definition == null) continue;
            var upkeep = definition.GetFixedUpkeep();
            upkeeps.Add(upkeep); AddTo(nominalDemand, upkeep);
            unitInitialHP.Add(actor.HP); unitMaximumHP.Add(actor.MaxHP);
        }
        nominalDemand[BreadIndex] += (float)((long)Mathf.Max(0, board.EnemyResources?.Citizen ?? 0) * EconomySystem.CitizenBreadCost);
    }

    public EconomyForecastResult Simulate(AIBoardState board, AIAction candidate = null)
    {
        Prepare(board);
        if (board == null || board.EnemyResources == null)
            return new EconomyForecastResult(EconomicState.Healthy, 0, float.PositiveInfinity, 0, false, false, false);
        if (candidate == null && baseline != null) return baseline.Result;
        return Run(board, candidate, candidate == null);
    }

    /// <summary>Reuse the same payment/recipe forecast for an investment horizon without altering cached baseline policy.</summary>
    public EconomyForecastResult SimulateInvestment(AIBoardState board, AIAction candidate, int turns)
    {
        Prepare(board);
        return board == null || board.EnemyResources == null ? default : Run(board, candidate, false, Mathf.Clamp(turns, 1, 8));
    }

    /// <summary>Housing then recruitment uses the same private payment/production simulation as ordinary spending.</summary>
    public EconomyForecastResult SimulateInvestmentWithRecruit(AIBoardState board, AIAction candidate,
        UnitData recruit, int waitTurns, int turns)
    {
        Prepare(board);
        if (board == null || board.EnemyResources == null || recruit == null) return default;
        int wait = Mathf.Clamp(waitTurns, 1, 7);
        int horizon = Mathf.Clamp(Mathf.Max(turns, wait + 1), 2, 8);
        return Run(board, candidate, false, horizon, recruit, wait);
    }

    /// <summary>At most three ordered purchases, using actual growth, recipes and payment order.
    /// One purchase per forecast turn permits replenishment; no income from chance bonuses is promised.</summary>
    public RecruitmentForecastResult SimulateRecruitment(AIBoardState board, IReadOnlyList<UnitData> recruits,
        AIAction investment = null, int turns = 5, int citizenReserve = 0)
    {
        Prepare(board);
        if (board == null || board.EnemyResources == null || recruits == null) return default;
        var schedule = recruitmentSchedule;
        schedule.Units = recruits; schedule.Scheduled = 0; schedule.FirstTurn = -1;
        schedule.CitizenReserve = Mathf.Max(0, citizenReserve); schedule.Reason = null;
        var result = Run(board, investment, false, Mathf.Clamp(turns, 1, 8), schedule: schedule);
        if (result.BreadPaymentFailed) schedule.Reason = "recruit_bread_forecast_fail";
        else if (result.UpkeepPaymentFailed) schedule.Reason = "recruit_upkeep_forecast_fail";
        else if (result.ImportantProductionStopped) schedule.Reason = "recruit_production_forecast_fail";
        else if (result.BreadCoverageTurns < ReserveTurns) schedule.Reason = "recruit_bread_reserve_fail";
        return new RecruitmentForecastResult(result, schedule.Scheduled, schedule.FirstTurn, schedule.Reason);
    }

    EconomyForecastResult Run(AIBoardState board, AIAction candidate, bool capture, int investmentTurns = 0,
        UnitData pendingRecruit = null, int recruitWaitTurns = 0, RecruitmentSchedule schedule = null)
    {
        // Current-roster forecasts use actual per-source seconds/recipe phases. Hypothetical purchases are separately
        // estimated below until their completion intents are part of the same projected event stream.
        if(candidate==null && pendingRecruit==null && schedule==null && board.OwnSimultaneousRuntime?.Settings.combatVersion>=6)
            return RunRealtime(board,capture,investmentTurns>0?investmentTurns:ForecastTurns);
        Read(board.EnemyResources, stock);
        Array.Clear(produced, 0, ResourceCount); Array.Clear(demanded, 0, ResourceCount); Array.Clear(temporaryIncome, 0, ResourceCount); Array.Clear(probableProduction, 0, ResourceCount);
        var snapshot = capture ? new Snapshot() : null;
        if (capture) for (int i = 0; i < ResourceCount; i++) snapshot.Initial[i] = (float)stock[i];
        UnitData additionalUnit = null;
        FacilityData.FacilityLevelData additionalRecipe = default;
        bool hasRecipe = false;
        int replacedRecipe = -1;
        long capacityTotal = citizenCapacityTotal, storageTotal = warehouseCapacityTotal;
        if (candidate?.ActionType == AIActionType.Summon)
        {
            additionalUnit = candidate.SummonDefinition ?? board.ResolveUnitDefinition(candidate.SummonKind);
            if (additionalUnit != null) AddTo(stock, UnitCost(additionalUnit), -1);
        }
        if (candidate?.ActionType == AIActionType.Build)
        {
            var info = candidate.FacilityDefinition != null ? candidate.FacilityDefinition.GetInfo()
                : FacilityData.Table.TryGetValue(candidate.Facility, out var value) ? value : default;
            AddTo(stock, BuildCost(AIConstructionEconomy.BuildCost(candidate)), -1);
            additionalRecipe = AIConstructionEconomy.BuildRecipe(candidate, board);
            var kind = candidate.FacilityDefinition != null ? candidate.FacilityDefinition.behaviourKind : candidate.Facility;
            if (kind == FacilityKind.House || kind == FacilityKind.LuxuryHouse) capacityTotal += additionalRecipe.SpecialValue;
            if (kind == FacilityKind.Warehouse) storageTotal += additionalRecipe.SpecialValue;
            bool special = kind == FacilityKind.House || kind == FacilityKind.LuxuryHouse || kind == FacilityKind.Warehouse || kind == FacilityKind.Barracks;
            hasRecipe = !special || candidate.FacilityDefinition != null
                || FacilityAuthoringCatalog.Loaded?.FindStandard(kind) != null;
        }
        if (candidate?.ActionType == AIActionType.Upgrade)
        {
            var actor = candidate.Unit ?? candidate.TargetUnit;
            if (actor != null && actor.IsAlive && actor.team == board.ActorTeam)
            {
                int currentLevel = Mathf.Max(1, actor.Level);
                var previous = AIConstructionEconomy.ExistingRecipe(actor, currentLevel, board);
                additionalRecipe = AIConstructionEconomy.ExistingRecipe(actor, currentLevel + 1, board);
                AddTo(stock, BuildCost(additionalRecipe.UpgradeCost), -1);
                replacedRecipe = recipeActors.IndexOf(actor);
                var kind = actor.facilityKind;
                if (kind == FacilityKind.House || kind == FacilityKind.LuxuryHouse)
                    capacityTotal += (long)additionalRecipe.SpecialValue - previous.SpecialValue;
                if (kind == FacilityKind.Warehouse) storageTotal += (long)additionalRecipe.SpecialValue - previous.SpecialValue;
                bool special = kind == FacilityKind.House || kind == FacilityKind.LuxuryHouse || kind == FacilityKind.Warehouse || kind == FacilityKind.Barracks;
                hasRecipe = !special || FacilityData.HasAuthoredRecipe(actor);
            }
        }
        int capacity = ClampCitizenCapacity(capacityTotal), resourceBonus = ClampWarehouseBonus(storageTotal);
        int mandatoryMask = 0, inputMask = 0, firstMandatory = 0, firstInput = 0;
        for (int i = 0; i < ResourceCount; i++)
        {
            if (stock[i] < 0) mandatoryMask |= 1 << i;
            stock[i] = Math.Max(0, stock[i]);
        }
        bool upkeepFail = mandatoryMask != 0, breadFail = (mandatoryMask & (1 << BreadIndex)) != 0;
        bool stopped = false, firstStopped = false;
        double initialBread = stock[BreadIndex], minimumBread = initialBread;
        int turns = investmentTurns > 0 ? investmentTurns : ForecastTurns, starvationCounter = board.NationStarvationCounter;
        float naturalCitizenGrowth = 0;
        projectedUnitHP.Clear(); projectedUnitHP.AddRange(unitInitialHP); scheduledRecruitHP.Clear();
        int additionalHP = additionalUnit?.FixedMaxHP ?? 0, pendingHP = pendingRecruit?.FixedMaxHP ?? 0;
        int expectedHPDamage = 0, expectedDeaths = 0;
        int starvationGrace = Mathf.Clamp(GameAuthoringRules.Active?.starvationGraceTurns ?? 10, 1, 100);
        if (operatingRecipes.Length < recipes.Count) Array.Resize(ref operatingRecipes, Mathf.Max(32, recipes.Count));
        var splitRuntime = board.OwnSimultaneousRuntime;
        bool splitProduction = EconomySystem.SplitProductionEnabled(splitRuntime);
        if (splitRecipes.Length < recipes.Count) Array.Resize(ref splitRecipes, Mathf.Max(32, recipes.Count));
        for (int r = 0; r < recipes.Count; r++) splitRecipes[r] = splitProduction
            && EconomySystem.CanSplitProduction(recipeActors[r], r == replacedRecipe ? additionalRecipe : recipes[r]);
        bool splitAdditional = splitProduction && hasRecipe && replacedRecipe < 0 && candidate?.ActionType == AIActionType.Build
            && EconomySystem.CanSplitDefinition(candidate.FacilityDefinition != null ? candidate.FacilityDefinition.behaviourKind : candidate.Facility,
                candidate.FacilityDefinition, additionalRecipe);
        for (int t = 0; t < turns; t++)
        {
            if (splitProduction)
            {
                double horizon = splitRuntime.RoundRemaining + 30 * t;
                double previousHorizon = t == 0 ? 0 : splitRuntime.RoundRemaining + 30 * (t - 1);
                for (int r = 0; r < recipes.Count; r++)
                {
                    if (!splitRecipes[r]) continue;
                    var output = t == 0 && !recipeActors[r].BuildingOperationAvailable ? default
                        : (r == replacedRecipe ? additionalRecipe : recipes[r]).Output;
                    AddSplitForecast(splitRuntime.Production, recipeActors[r].ReflectionLifeId, board.ActorTeam, output, previousHorizon, horizon);
                }
                if (splitAdditional) AddSplitForecast(splitRuntime.Production, null, board.ActorTeam, additionalRecipe.Output, previousHorizon, horizon);
                AddOutput(Difference(splitRuntime.Production.PreviewRetired(board.ActorTeam, horizon),
                    splitRuntime.Production.PreviewRetired(board.ActorTeam, previousHorizon)));
                // These payouts arrive before owner-boundary maintenance, with the canonical storage limit.
                if (EconomySystem.IsResourceCapacityEnforced(resourceBonus))
                    for (int resource = 0; resource < CitizenIndex; resource++) stock[resource] = Math.Min(stock[resource], FactionState.BaseResourceCap + resourceBonus);
            }
            if (schedule != null && schedule.Scheduled < Mathf.Min(3, schedule.Units.Count))
            {
                var recruit = schedule.Units[schedule.Scheduled];
                var cost = recruit != null ? UnitCost(recruit) : default;
                int missing = Missing(cost);
                if (recruit == null) schedule.Reason = "recruit_definition_missing";
                else if ((long)recruit.costCitizen + schedule.CitizenReserve > capacity) schedule.Reason = "recruit_capacity_shortage";
                else if (stock[CitizenIndex] - recruit.costCitizen < schedule.CitizenReserve) schedule.Reason = "recruit_citizen_growth_pending";
                else if (missing != 0) schedule.Reason = "recruit_resources_pending";
                else
                {
                    AddTo(stock, cost, -1); schedule.Scheduled++; schedule.Reason = null;
                    scheduledRecruitHP.Add(recruit.FixedMaxHP);
                    if (schedule.FirstTurn < 0) schedule.FirstTurn = t;
                }
            }
            if (pendingRecruit != null && t == recruitWaitTurns)
            {
                AddTo(stock, UnitCost(pendingRecruit), -1);
                for (int resource = 0; resource < ResourceCount; resource++)
                {
                    if (stock[resource] >= 0) continue;
                    mandatoryMask |= 1 << resource; upkeepFail = true;
                    breadFail |= resource == BreadIndex; stock[resource] = 0;
                }
            }
            // Mandatory payments are resolved before any current-turn income, as in EconomySystem.
            for (int u = 0; u < upkeeps.Count; u++)
            {
                int hp = projectedUnitHP[u];
                PayUnit(upkeeps[u], ref hp, unitMaximumHP[u], ref expectedHPDamage, ref expectedDeaths,
                    ref breadFail, ref upkeepFail, ref mandatoryMask);
                projectedUnitHP[u] = hp;
            }
            if (additionalUnit != null) PayUnit(additionalUnit.GetFixedUpkeep(), ref additionalHP, additionalUnit.FixedMaxHP,
                ref expectedHPDamage, ref expectedDeaths, ref breadFail, ref upkeepFail, ref mandatoryMask);
            if (pendingRecruit != null && t >= recruitWaitTurns)
                PayUnit(pendingRecruit.GetFixedUpkeep(), ref pendingHP, pendingRecruit.FixedMaxHP,
                    ref expectedHPDamage, ref expectedDeaths, ref breadFail, ref upkeepFail, ref mandatoryMask);
            if (schedule != null) for (int r = 0; r < schedule.Scheduled; r++)
            {
                int hp = scheduledRecruitHP[r];
                PayUnit(schedule.Units[r].GetFixedUpkeep(), ref hp, schedule.Units[r].FixedMaxHP,
                    ref expectedHPDamage, ref expectedDeaths, ref breadFail, ref upkeepFail, ref mandatoryMask);
                scheduledRecruitHP[r] = hp;
            }
            for (int r = 0; r < recipes.Count; r++)
                operatingRecipes[r] = PayMaintenance(r == replacedRecipe ? additionalRecipe : recipes[r],
                    ref breadFail, ref upkeepFail, ref stopped, ref mandatoryMask);
            bool additionalOperating = hasRecipe && replacedRecipe < 0 && PayMaintenance(additionalRecipe,
                ref breadFail, ref upkeepFail, ref stopped, ref mandatoryMask);
            int productionTurn = board.NationTurnsAlive + t;
            // Crystal remains a separate unchanged income source.
            if (board.EnemyCrystalHP > 0) AddCrystalIncome(productionTurn);
            for (int r = 0; r < recipes.Count; r++)
                if (operatingRecipes[r]) ProcessProduction(r == replacedRecipe ? additionalRecipe : recipes[r], productionTurn,
                    ref breadFail, ref stopped, ref inputMask, splitRecipes[r]);
            if (additionalOperating) ProcessProduction(additionalRecipe, productionTurn, ref breadFail, ref stopped, ref inputMask, splitAdditional);
            if (stock[BreadIndex] > 0 && stock[CitizenIndex] < capacity)
            {
                stock[BreadIndex]--; demanded[BreadIndex]++;
                stock[CitizenIndex]++; produced[CitizenIndex]++; naturalCitizenGrowth++;
            }
            if (stock[CitizenIndex] > 0)
            {
                double food = stock[CitizenIndex] * EconomySystem.CitizenBreadCost;
                demanded[BreadIndex] += food;
                if (stock[BreadIndex] < food)
                {
                    int fedCitizens = EconomySystem.CitizenBreadCost > 0 ? (int)(stock[BreadIndex] / EconomySystem.CitizenBreadCost) : (int)stock[CitizenIndex];
                    stock[BreadIndex] = 0; breadFail = true; mandatoryMask |= 1 << BreadIndex; starvationCounter++;
                    if (starvationCounter >= starvationGrace) stock[CitizenIndex] = fedCitizens;
                }
                else { stock[BreadIndex] -= food; starvationCounter = 0; }
            }
            if (EconomySystem.IsResourceCapacityEnforced(resourceBonus))
                for (int i = 0; i < CitizenIndex; i++) stock[i] = Math.Min(stock[i], FactionState.BaseResourceCap + resourceBonus);
            minimumBread = Math.Min(minimumBread, stock[BreadIndex]);
            if (t == 0) { firstMandatory = mandatoryMask; firstInput = inputMask; firstStopped = stopped; }
        }
        // Requested consumption survives failed payments; a zero stock cannot hide a continuing deficit.
        float netBread = (float)((produced[BreadIndex] - demanded[BreadIndex]) / turns);
        float coverage = netBread < 0 ? (float)(initialBread / Math.Max(AIEconomySettings.Active.Epsilon, -netBread)) : float.PositiveInfinity;
        if (breadFail) coverage = Mathf.Min(coverage, turns - 1);
        bool warning = coverage < ReserveTurns + Mathf.Clamp(AIEconomySettings.Active.breadCoverageMarginTurns, 0, 8);
        for (int i = 0; i < ResourceCount; i++) warning |= demanded[i] - produced[i] > AIEconomySettings.Active.Epsilon;
        EconomicState state = firstMandatory != 0 || firstStopped ? EconomicState.Collapse
            : mandatoryMask != 0 || stopped ? EconomicState.Crisis : warning ? EconomicState.Warning : EconomicState.Healthy;
        var result = new EconomyForecastResult(state, netBread, coverage, (float)minimumBread, breadFail, upkeepFail, stopped,
            mandatoryMask, inputMask, firstMandatory, firstInput, expectedHPDamage, expectedDeaths);
        if (capture)
        {
            for (int i = 0; i < ResourceCount; i++)
            {
                snapshot.Production[i] = (float)(produced[i] / turns);
                snapshot.PermanentProduction[i] = (float)((produced[i] - temporaryIncome[i]) / turns);
                snapshot.PotentialProduction[i] = snapshot.PermanentProduction[i] + (float)(probableProduction[i] / turns);
                snapshot.TemporaryIncome[i] = (float)temporaryIncome[i];
                snapshot.Mandatory[i] = (float)(demanded[i] / turns);
                snapshot.Projected[i] = (float)stock[i];
                foreach (var recipe in recipes)
                {
                    if (AIBasicResourceEconomy.NetOutput(recipe, i) > AIEconomySettings.Active.Epsilon) snapshot.ProducerCounts[i]++;
                    if (AIBasicResourceEconomy.ExpectedNetOutput(recipe, i) > AIEconomySettings.Active.Epsilon) snapshot.PotentialSourceCounts[i]++;
                }
                if (i == CitizenIndex && produced[i] > 0) { snapshot.ProducerCounts[i]++; snapshot.PotentialSourceCounts[i]++; }
            }
            snapshot.NaturalCitizenGrowthPerTurn = naturalCitizenGrowth / turns;
            snapshot.Result = result; baseline = snapshot;
        }
        return result;
    }

    EconomyForecastResult RunRealtime(AIBoardState board,bool capture,int periods)
    {
        var future=board.OwnSimultaneousRuntime?.Economy?.ForecastRealtime(board.ActorTeam,periods*30d);
        if(future==null)return new EconomyForecastResult(EconomicState.Warning,0,0,board.EnemyResources?.Bread??0,false,false,false);
        float net=(float)((RealtimeEconomyForecast.Amount(future.Produced,ResourceKind.Bread)-RealtimeEconomyForecast.Amount(future.Required,ResourceKind.Bread))/periods);
        float coverage=net<0?(float)(RealtimeEconomyForecast.Amount(future.Initial,ResourceKind.Bread)/Math.Max(AIEconomySettings.Active.Epsilon,-net)):float.PositiveInfinity;
        bool bread=(future.MandatoryFailureMask&(1<<BreadIndex))!=0,upkeep=future.MandatoryFailureMask!=0,stopped=future.InputFailureMask!=0;
        if(bread)coverage=Mathf.Min(coverage,(float)(future.FirstMandatoryShortageSeconds/30d));
        bool warning=coverage<ReserveTurns+Mathf.Clamp(AIEconomySettings.Active.breadCoverageMarginTurns,0,8);
        for(int i=0;i<CitizenIndex;i++)warning|=RealtimeEconomyForecast.Amount(future.Required,(ResourceKind)i)>RealtimeEconomyForecast.Amount(future.Produced,(ResourceKind)i)+AIEconomySettings.Active.Epsilon;
        var state=future.FirstPeriodMandatoryMask!=0 || future.FirstPeriodInputMask!=0?EconomicState.Collapse
            :upkeep || stopped?EconomicState.Crisis:warning?EconomicState.Warning:EconomicState.Healthy;
        var result=new EconomyForecastResult(state,net,coverage,(float)future.MinimumBread,bread,upkeep,stopped,future.MandatoryFailureMask,
            future.InputFailureMask,future.FirstPeriodMandatoryMask,future.FirstPeriodInputMask,future.ExpectedUnitHPDamage,future.ExpectedUnitDeaths);
        if(capture)
        {
            var snapshot=new Snapshot();
            for(int i=0;i<CitizenIndex;i++)
            {
                var resource=(ResourceKind)i;
                snapshot.Initial[i]=(float)RealtimeEconomyForecast.Amount(future.Initial,resource);
                snapshot.Projected[i]=(float)RealtimeEconomyForecast.Amount(future.Projected,resource);
                snapshot.Production[i]=(float)(RealtimeEconomyForecast.Amount(future.Produced,resource)/periods);
                snapshot.Mandatory[i]=(float)(RealtimeEconomyForecast.Amount(future.Required,resource)/periods);
                snapshot.TemporaryIncome[i]=(float)RealtimeEconomyForecast.Amount(future.OpeningIncome,resource);
                snapshot.PermanentProduction[i]=snapshot.Production[i]-snapshot.TemporaryIncome[i]/periods;
                snapshot.PotentialProduction[i]=snapshot.PermanentProduction[i];
                foreach(var recipe in recipes)
                {
                    if(AIBasicResourceEconomy.NetOutput(recipe,i)>AIEconomySettings.Active.Epsilon)snapshot.ProducerCounts[i]++;
                    if(AIBasicResourceEconomy.ExpectedNetOutput(recipe,i)>AIEconomySettings.Active.Epsilon)snapshot.PotentialSourceCounts[i]++;
                }
            }
            snapshot.Initial[CitizenIndex]=future.InitialCitizens;snapshot.Projected[CitizenIndex]=future.ProjectedCitizens;
            snapshot.NaturalCitizenGrowthPerTurn=Math.Max(0,future.ProjectedCitizens-future.InitialCitizens)/(float)periods;
            snapshot.Production[CitizenIndex]=snapshot.NaturalCitizenGrowthPerTurn;snapshot.PermanentProduction[CitizenIndex]=snapshot.NaturalCitizenGrowthPerTurn;
            snapshot.PotentialProduction[CitizenIndex]=snapshot.NaturalCitizenGrowthPerTurn;snapshot.Result=result;baseline=snapshot;
        }
        return result;
    }

    bool PayMaintenance(FacilityData.FacilityLevelData recipe, ref bool breadFail, ref bool upkeepFail,
        ref bool stopped, ref int mandatoryMask)
    {
        AddTo(demanded, recipe.Maintenance);
        int maintenanceMissing = Missing(recipe.Maintenance);
        if (maintenanceMissing != 0)
        {
            mandatoryMask |= maintenanceMissing; upkeepFail = true;
            breadFail |= (maintenanceMissing & (1 << BreadIndex)) != 0;
            stopped |= IsImportant(recipe);
            return false;
        }
        AddTo(stock, recipe.Maintenance, -1);
        return true;
    }

    void ProcessProduction(FacilityData.FacilityLevelData recipe, int turn, ref bool breadFail,
        ref bool stopped, ref int inputMask, bool splitGuaranteed = false)
    {
        if (!recipe.HasProduction || !FacilityData.IsProductionTurn(turn, recipe)) return;
        // A due recipe retains requested inputs even when it cannot operate.
        AddTo(demanded, recipe.Input);
        int inputMissing = Missing(recipe.Input);
        if (inputMissing != 0)
        {
            inputMask |= inputMissing;
            breadFail |= (inputMissing & (1 << BreadIndex)) != 0;
            stopped |= IsImportant(recipe); return;
        }
        AddTo(stock, recipe.Input, -1); if (!splitGuaranteed) AddOutput(recipe.Output);
        // Only guaranteed bonuses may finance mandatory obligations.
        if (recipe.BonusChance1 >= 1) AddOutput(recipe.BonusOutput1);
        if (recipe.BonusChance2 >= 1) AddOutput(recipe.BonusOutput2);
        // Expected uncertain supply identifies acquisition paths, never guaranteed funding.
        if (recipe.BonusChance1 > 0 && recipe.BonusChance1 < 1) AddTo(probableProduction, recipe.BonusOutput1, recipe.BonusChance1);
        if (recipe.BonusChance2 > 0 && recipe.BonusChance2 < 1) AddTo(probableProduction, recipe.BonusOutput2, recipe.BonusChance2);
    }

    void AddSplitForecast(SimultaneousProductionLedger ledger, string actor, Team owner, FacilityData.ProductionBundle output,
        double previousHorizon, double horizon)
        => AddOutput(Difference(ledger.Preview(actor, owner, output, horizon), ledger.Preview(actor, owner, output, previousHorizon)));
    static FacilityData.ProductionBundle Difference(FacilityData.ProductionBundle current, FacilityData.ProductionBundle previous)
        => new FacilityData.ProductionBundle { Wood = Math.Max(0, current.Wood - previous.Wood), Stone = Math.Max(0, current.Stone - previous.Stone),
            Iron = Math.Max(0, current.Iron - previous.Iron), MagicOre = Math.Max(0, current.MagicOre - previous.MagicOre),
            Wheat = Math.Max(0, current.Wheat - previous.Wheat), Bread = Math.Max(0, current.Bread - previous.Bread), Water = Math.Max(0, current.Water - previous.Water) };

    bool IsImportant(FacilityData.FacilityLevelData recipe)
    {
        for (int i = 0; i < ResourceCount; i++)
            if (GuaranteedOutput(recipe, i) > 0 && (i == BreadIndex || nominalDemand[i] > 0)) return true;
        return recipe.Input.Bread > 0;
    }
    void PayUnit(FacilityData.ProductionBundle cost, ref int hp, int maximumHP, ref int damage, ref int deaths,
        ref bool breadFail, ref bool upkeepFail, ref int mandatoryMask)
    {
        if (hp <= 0 || Pay(cost, ref breadFail, ref upkeepFail, ref mandatoryMask)) return;
        int loss = R2EconomyRules.UnpaidDamage(hp, maximumHP);
        hp -= loss; damage = (int)Math.Min(int.MaxValue, (long)damage + loss);
        if (hp == 0) deaths++;
    }
    bool Pay(FacilityData.ProductionBundle cost, ref bool breadFail, ref bool upkeepFail, ref int mandatoryMask)
    {
        AddTo(demanded, cost);
        int missing = Missing(cost);
        if (missing == 0) { AddTo(stock, cost, -1); return true; }
        else { mandatoryMask |= missing; upkeepFail = true; breadFail |= (missing & (1 << BreadIndex)) != 0; }
        return false;
    }
    int Missing(FacilityData.ProductionBundle cost)
    {
        int mask = 0;
        for (int i = 0; i < ResourceCount; i++) if (stock[i] < Amount(cost, i)) mask |= 1 << i;
        return mask;
    }
    void AddOutput(FacilityData.ProductionBundle output) { AddTo(stock, output); AddTo(produced, output); }
    void AddCrystalIncome(int turn)
    {
        var income = EconomySystem.GetCrystalIncome(turn);
        AddOutput(income); AddTo(temporaryIncome, income);
    }

    public StrategicProductionDemand Diagnose(AIBoardState board, bool includeGrowthPlans = true)
    {
        Prepare(board);
        var cached = includeGrowthPlans ? growthDemand : recoveryDemand;
        if (cached != null) return cached;
        var result = Simulate(board);
        bool hasResources = board?.EnemyResources != null;
        var data = hasResources && baseline != null ? baseline : new Snapshot();
        var settings = AIEconomySettings.Active;
        int turns = ForecastTurns, criticalMask = result.MandatoryFailureMask;
        if (result.ImportantProductionStopped) criticalMask |= result.InputFailureMask;
        var planned = new double[ResourceCount];
        float plannedBuildingCitizens = 0, plannedRecruitCitizens = 0;
        if (includeGrowthPlans && board?.EnemyResources != null)
            AddGrowthPlans(board, planned, settings, turns, out plannedBuildingCitizens, out plannedRecruitCitizens);
        var resources = new ResourceDemandState[ResourceCount];
        bool warning = result.State >= EconomicState.Warning;
        float bottleneck = 0;
        for (int i = 0; i < ResourceCount; i++)
        {
            float production = data.Production[i], mandatory = data.Mandatory[i], net = production - mandatory;
            int reserveTurns = i == BreadIndex ? ReserveTurns : Mathf.Clamp(settings.reserveTurns, 1, 8);
            float reserve = hasResources ? mandatory * reserveTurns + Mathf.Max(0, Amount(settings.minimumOperationalBuffer, i)) : 0;
            float recovery = Mathf.Max(0, reserve - data.Initial[i]) / Mathf.Clamp(settings.recoveryWindowTurns, 1, 8);
            float plan = (float)planned[i], target = mandatory + plan + recovery;
            float projected = Mathf.Max(0, data.Projected[i] - plan * turns);
            float deficit = Mathf.Max(0, target - production);
            bool sustainedDeficit = net < -settings.Epsilon;
            bool critical = mandatory > settings.Epsilon && sustainedDeficit
                && data.Projected[i] <= reserve * Mathf.Clamp01(settings.criticalReserveFraction);
            if (critical) criticalMask |= 1 << i;
            warning |= sustainedDeficit || deficit > settings.Epsilon && projected < reserve - settings.Epsilon;
            float urgency = 0;
            if (deficit > settings.Epsilon)
            {
                urgency = Mathf.Clamp01(settings.sustainedDeficitUrgency);
                if (sustainedDeficit)
                {
                    float resourceCoverage = data.Initial[i] / Mathf.Max(settings.Epsilon, -net);
                    urgency = Mathf.Max(urgency, Mathf.Clamp01((turns + reserveTurns) / Mathf.Max(settings.Epsilon, resourceCoverage)));
                }
                urgency = Mathf.Max(urgency, Mathf.Clamp01((reserve - projected) / Mathf.Max(settings.Epsilon, reserve)));
            }
            if ((criticalMask & (1 << i)) != 0) urgency = 1;
            resources[i] = new ResourceDemandState((ResourceKind)i, data.Initial[i], production, mandatory, plan, reserve, projected, target, urgency);
            if (i != CitizenIndex && EconomySystem.IsResourceCapacityEnforced(warehouseBonus))
                bottleneck = Mathf.Max(bottleneck, reserve - FactionState.BaseResourceCap - warehouseBonus);
        }
        // A funded role can be blocked by storage even though its reserve alone fits.
        // Compare the next individual purchase plus its post-purchase reserve; never
        // reserve the sum of the three-item shopping list or relax the spend guard.
        if (includeGrowthPlans && EconomySystem.IsResourceCapacityEnforced(warehouseBonus)
            && !result.ImportantProductionStopped && !result.UpkeepPaymentFailed && !result.BreadPaymentFailed
            && board?.Governor != null && board.Governor.HasPreparedRecruitment(board)
            && board.SummonablePositions.Count > 0)
        {
            float required = RequiredRecruitmentStorageCapacity(board.Governor.RecruitmentPlan, resources,
                PreparedResourceCapacity, citizenCapacity, board.EnemyAP, board.ActorTeam, turns, ReserveTurns);
            bottleneck = Mathf.Max(bottleneck, required - PreparedResourceCapacity);
        }
        bool hasCritical = criticalMask != 0 || result.ImportantProductionStopped || result.UpkeepPaymentFailed || result.BreadPaymentFailed;
        var state = result.State;
        if (hasCritical && state < EconomicState.Crisis) state = EconomicState.Crisis;
        else if (warning && state < EconomicState.Warning) state = EconomicState.Warning;
        var chainCoverage = new float[ResourceCount];
        var chainUrgency = new float[ResourceCount];
        int criticalChainMask = BuildChainRecovery(resources, criticalMask, chainCoverage, chainUrgency, out int foodChainMask);
        var diagnosis = new StrategicProductionDemand(resources, result.WithState(state), hasCritical, warning, criticalMask,
            chainCoverage, chainUrgency, criticalChainMask, foodChainMask, turns, citizenCapacity, bottleneck, settings,
            data.PermanentProduction, data.ProducerCounts, data.TemporaryIncome, data.PotentialProduction, data.PotentialSourceCounts,
            data.NaturalCitizenGrowthPerTurn, plannedBuildingCitizens, plannedRecruitCitizens, board);
        if (includeGrowthPlans) growthDemand = diagnosis; else recoveryDemand = diagnosis;
        return diagnosis;
    }

    /// <summary>Bounded storage demand for one near-term recruit. Read-only: no grant, payment, or reserve waiver.</summary>
    internal static float RequiredRecruitmentStorageCapacity(IReadOnlyList<AIRecruitmentNeed> needs,
        ResourceDemandState[] resources, int currentCapacity, int populationCapacity, int availableAP,
        Team owner, int horizon, int breadReserveTurns)
    {
        if (needs == null || resources == null || resources.Length != ResourceCount || currentCapacity <= 0
            || owner != Team.Player && owner != Team.Enemy) return currentCapacity;
        var policy = AIEconomySettings.Active;
        var basic = AIBasicResourceSettings.Active;
        if (!basic.enabled) return currentCapacity;
        int turns = Mathf.Clamp(horizon, 1, 8);
        int citizenReserve = Mathf.Max(AIHousingConfig.Active.FreeTarget,
            Mathf.Max(basic.minimumReserve.Citizen, policy.minimumOperationalBuffer.Citizen));
        float best = float.PositiveInfinity;
        for (int p = 0; p < needs.Count && p < 3; p++)
        {
            var unit = needs[p].Definition;
            if (unit == null || !unit.IsValidForAuthoring || !unit.AvailableFor(owner)
                || AIStrategicGovernor.RecruitmentRole(unit, unit.kind) != needs[p].Role
                || unit.costAP > availableAP || (long)unit.costCitizen + citizenReserve > populationCapacity) continue;
            var cost = UnitCost(unit); var upkeep = unit.GetFixedUpkeep();
            double required = currentCapacity;
            bool attainable = true;
            for (int i = 0; i < CitizenIndex; i++)
            {
                var resource = resources[i];
                int reserveTurns = i == BreadIndex ? Mathf.Clamp(breadReserveTurns, 1, 8)
                    : Mathf.Clamp(policy.reserveTurns, 1, 8);
                double floor = Math.Max(resource.SafetyReserve + Amount(upkeep, i) * reserveTurns,
                    Amount(basic.minimumReserve, i));
                // Existing material policy also retains half of a pending plan's real
                // capital. Use a maximum, never add mutually sequential purchases.
                for (int n = 0; n < needs.Count && n < 3; n++)
                {
                    var planned = needs[n].Definition;
                    if (planned != null && planned.IsValidForAuthoring && planned.AvailableFor(owner))
                        floor = Math.Max(floor, Amount(UnitCost(planned), i) * Mathf.Clamp01(basic.reserveCostFraction));
                }
                double needed = Amount(cost, i) + floor;
                // A warehouse cannot create missing materials. Only consider a purchase
                // reachable from current stock and guaranteed net income inside the same
                // forecast. No income source, unaffordable AP, or extreme authored cost
                // must turn into an endless warehouse request.
                double reachable = resource.Stock + resource.NetPerTurn * turns;
                if (double.IsNaN(needed) || double.IsInfinity(needed) || needed > int.MaxValue
                    || double.IsNaN(reachable) || double.IsInfinity(reachable) || reachable + .001 < needed)
                { attainable = false; break; }
                required = Math.Max(required, needed);
            }
            if (attainable) best = Mathf.Min(best, (float)required);
        }
        // Any executable lower-cost requested role may proceed first. Once capacity
        // suffices, the bottleneck disappears even while stock is replenishing.
        return float.IsPositiveInfinity(best) ? currentCapacity : best;
    }

    void AddGrowthPlans(AIBoardState board, double[] planned, AIEconomySettings settings, int turns,
        out float buildingCitizens, out float recruitCitizens)
    {
        buildingCitizens = recruitCitizens = 0;
        float weight = Mathf.Clamp01(settings.plannedDemandWeight);
        // Reserve one plausible economic project from its actual definition, rather than a fixed
        // imaginary Wood/Stone bundle that diverges when designers edit the building catalog.
        float best = float.PositiveInfinity;
        FacilityData.ResourceCost nextCost = default;
        foreach (var entry in FacilityData.Table)
            ConsiderGrowthProject(entry.Value.BuildCost, AIConstructionEconomy.WithoutUnlocatedOre(FacilityData.GetLevel(entry.Key, 1)), ref best, ref nextCost);
        var catalog = FacilityAuthoringCatalog.Loaded;
        if (catalog?.buildings != null) foreach (var facility in catalog.buildings)
            if (facility != null && facility.IsAvailable(board.ActorTeam) && catalog.Find(facility.definitionId) == facility)
                ConsiderGrowthProject(facility.GetInfo().BuildCost, AIConstructionEconomy.WithoutUnlocatedOre(facility.GetLevel(1)), ref best, ref nextCost);
        if (!float.IsInfinity(best))
        {
            float buildWeight = weight * AIEconomySettings.NonNegative(settings.plannedBuildActions);
            AddTo(planned, BuildCost(nextCost), buildWeight / turns);
            buildingCitizens = Mathf.Max(0, nextCost.Citizen) * buildWeight;
        }
        if (board.Governor != null && board.Governor.HasPreparedRecruitment(board))
        {
            var plannedUpkeep = new double[ResourceCount];
            UnitData nextRecruit = null;
            foreach (var need in board.Governor.RecruitmentPlan)
            {
                var unit = need.Definition;
                float recruitWeight = weight * AIEconomySettings.NonNegative(settings.plannedSummonActions)
                    * (need.Role == "scout" ? Mathf.Clamp01(settings.explorationSummonWeight) : 1);
                AddTo(planned, UnitCost(unit), recruitWeight / turns);
                AddTo(plannedUpkeep, unit.GetFixedUpkeep(), recruitWeight);
                if (nextRecruit == null) nextRecruit = unit;
                recruitCitizens += Mathf.Max(0, unit.costCitizen) * recruitWeight;
            }
            // One concrete next purchase must be supportable at its real upkeep.
            // Discounting a healer's recurring cost to 35% leaves the army shopping
            // for it indefinitely without preparing the required income. This is
            // production demand only: no payment/reserve/maintenance rule is waived.
            var nextUpkeep = nextRecruit != null ? nextRecruit.GetFixedUpkeep() : default;
            for (int i = 0; i < ResourceCount; i++)
                planned[i] += Math.Max(plannedUpkeep[i], weight > settings.Epsilon ? Amount(nextUpkeep, i) : 0);
            return;
        }
        bool exploration = board.AlivePlayerUnits.Count == 0;
        var definition = board.ResolveUnitDefinition(exploration ? Kind.Scout : Kind.Knight);
        if (definition == null) return;
        float summonWeight = weight * AIEconomySettings.NonNegative(settings.plannedSummonActions)
            * (exploration ? Mathf.Clamp01(settings.explorationSummonWeight) : 1);
        AddTo(planned, UnitCost(definition), summonWeight / turns);
        AddTo(planned, definition.GetFixedUpkeep(), summonWeight);
        // Upkeep is a recurring obligation already handled by the economy forecast, not a new slot reservation.
        recruitCitizens = Mathf.Max(0, definition.costCitizen) * summonWeight;
    }

    void ConsiderGrowthProject(FacilityData.ResourceCost cost, FacilityData.FacilityLevelData recipe,
        ref float best, ref FacilityData.ResourceCost selected)
    {
        if (!recipe.HasProduction || baseline == null) return;
        float useful = 0, investment = 0;
        var bundle = BuildCost(cost);
        for (int i = 0; i < ResourceCount; i++)
        {
            float desired = baseline.Mandatory[i];
            if (i == (int)ResourceKind.Wood || i == (int)ResourceKind.Stone || i == (int)ResourceKind.Water)
                desired += 1; // A small persistent supply supports the next real economic action.
            float deficit = Mathf.Max(0, desired - baseline.PermanentProduction[i]);
            useful += Mathf.Min(deficit, Mathf.Max(0, AIBasicResourceEconomy.NetOutput(recipe, i)));
            investment += Amount(bundle, i);
        }
        if (useful <= .001f) return;
        float value = investment / useful;
        if (value < best) { best = value; selected = cost; }
    }

    int BuildChainRecovery(ResourceDemandState[] resources, int criticalMask, float[] coverage, float[] urgency, out int foodChainMask)
    {
        Array.Clear(chainEdges, 0, chainEdges.Length);
        foreach (var recipe in recipes)
        {
            for (int input = 0; input < ResourceCount; input++)
            {
                float cost = Amount(recipe.Input, input) / (float)FacilityData.ProductionInterval(recipe) + Amount(recipe.Maintenance, input);
                if (cost <= 0 || resources[input].ProductionDeficit <= AIEconomySettings.Active.Epsilon) continue;
                for (int output = 0; output < ResourceCount; output++)
                {
                    if (input == output) continue;
                    float gain = AIBasicResourceEconomy.NetOutput(recipe, output);
                    if (gain > 0) chainEdges[input, output] = Mathf.Max(chainEdges[input, output], gain / cost);
                }
            }
        }
        // Each resource is visited once as an intermediate; authored cycles cannot repeatedly
        // manufacture hypothetical recovery value. This work runs only when a diagnosis is rebuilt.
        for (int via = 0; via < ResourceCount; via++)
            for (int input = 0; input < ResourceCount; input++)
                for (int output = 0; output < ResourceCount; output++)
                    if (input != output && input != via && output != via)
                        chainEdges[input, output] = Mathf.Max(chainEdges[input, output], chainEdges[input, via] * chainEdges[via, output]);
        int criticalChainMask = 0;
        foodChainMask = 0;
        for (int input = 0; input < ResourceCount; input++)
        {
            for (int output = 0; output < ResourceCount; output++)
            {
                float deficit = resources[output].ProductionDeficit;
                if (input == output || deficit <= AIEconomySettings.Active.Epsilon || chainEdges[input, output] <= 0) continue;
                coverage[input] = Mathf.Max(coverage[input], chainEdges[input, output] / deficit);
                urgency[input] = Mathf.Max(urgency[input], resources[output].Urgency01);
                if ((criticalMask & (1 << output)) != 0) criticalChainMask |= 1 << input;
                if (output == BreadIndex) foodChainMask |= 1 << input;
            }
        }
        return criticalChainMask;
    }

    public bool ImprovesFoodSupply(AIAction action, AIBoardState board)
    {
        if (action == null || action.ActionType != AIActionType.Build || board?.EnemyResources == null) return false;
        return Diagnose(board, false).ImprovesFoodSupply(action);
    }

    internal static int Amount(FacilityData.ProductionBundle bundle, int resource)
    {
        switch ((ResourceKind)resource)
        {
            case ResourceKind.Wood: return bundle.Wood;
            case ResourceKind.Stone: return bundle.Stone;
            case ResourceKind.Iron: return bundle.Iron;
            case ResourceKind.MagicOre: return bundle.MagicOre;
            case ResourceKind.Wheat: return bundle.Wheat;
            case ResourceKind.Bread: return bundle.Bread;
            case ResourceKind.Water: return bundle.Water;
            case ResourceKind.Citizen: return bundle.Citizen;
            default: return 0;
        }
    }
    static int ClampCitizenCapacity(long total) => (int)Math.Min(int.MaxValue, Math.Max(0, total));
    static int ClampWarehouseBonus(long total) => (int)Math.Min(int.MaxValue - FactionState.BaseResourceCap, Math.Max(0, total));
    internal static float GuaranteedOutput(FacilityData.FacilityLevelData recipe, int resource) => Amount(recipe.Output, resource)
        + (recipe.BonusChance1 >= 1 ? Amount(recipe.BonusOutput1, resource) : 0)
        + (recipe.BonusChance2 >= 1 ? Amount(recipe.BonusOutput2, resource) : 0);
    internal static float GuaranteedOutputPerTurn(FacilityData.FacilityLevelData recipe, int resource)
        => GuaranteedOutput(recipe, resource) / FacilityData.ProductionInterval(recipe);
    static void AddTo(double[] values, FacilityData.ProductionBundle bundle, double multiplier = 1)
    { for (int i = 0; i < ResourceCount; i++) values[i] += Amount(bundle, i) * multiplier; }
    internal static FacilityData.ProductionBundle BuildCost(FacilityData.ResourceCost cost) => new FacilityData.ProductionBundle
    { Wood = cost.Wood, Stone = cost.Stone, Iron = cost.Iron, MagicOre = cost.MagicOre, Water = cost.Water, Citizen = cost.Citizen };
    static FacilityData.ProductionBundle UnitCost(UnitData unit) => new FacilityData.ProductionBundle
    { Wood = unit.costWood, Stone = unit.costStone, Iron = unit.costIron, MagicOre = unit.costMagic, Bread = unit.costBread, Water = unit.costWater, Citizen = unit.costCitizen };
    static void Read(FactionState.ResourceData resources, double[] values)
    {
        var scaled=resources.CaptureScaled();
        values[0]=scaled.Wood/(double)FactionState.ResourceData.Scale;values[1]=scaled.Stone/(double)FactionState.ResourceData.Scale;
        values[2]=scaled.Iron/(double)FactionState.ResourceData.Scale;values[3]=scaled.MagicOre/(double)FactionState.ResourceData.Scale;
        values[4]=scaled.Wheat/(double)FactionState.ResourceData.Scale;values[5]=scaled.Bread/(double)FactionState.ResourceData.Scale;
        values[6]=scaled.Water/(double)FactionState.ResourceData.Scale;values[7]=Math.Max(0,resources.Citizen);
    }
}
