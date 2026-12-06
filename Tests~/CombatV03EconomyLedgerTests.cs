#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Deterministic integer production tests; fixtures neither run expenses nor create actual match income.</summary>
public static class CombatV03EconomyLedgerTests
{
    static int checks;
    static void Check(bool ok, string label)
    { if (!ok) throw new InvalidOperationException("[CombatV03Ledger] FAIL " + label); checks++; Debug.Log("[CombatV03Ledger] PASS " + label); }
    public static void Core()
    {
        checks = 0;
        var ledger = new SimultaneousProductionLedger();
        var producers = new List<SimultaneousProductionLedger.Producer> { Producer("seven", 7) };
        int paid = 0;
        Action<Team, FacilityData.ProductionBundle> collect = (_, value) => paid += value.Wood;
        for (int i = 0; i < 6; i++) ledger.Tick(5, producers, collect);
        Check(paid == 7 && ledger.Capture().entries[0].numerator[0] == 0, "C23 Q7 six5second payments total7 exactly");
        ledger = new SimultaneousProductionLedger(); paid = 0;
        for (int i = 0; i < 300; i++) ledger.Tick(.1, producers, collect);
        Check(paid == 7 && Math.Abs(ledger.NextDeadline - 5) < .00001, "C23 fractional0.1second frames conserve thirtysecond output");
        ledger = new SimultaneousProductionLedger(); paid = 0;
        ledger.Tick(2.5, producers, collect);
        var saved = ledger.Capture(); var restored = new SimultaneousProductionLedger(); restored.Restore(saved);
        restored.Tick(27.5, producers, collect);
        Check(paid == 7, "C23 saved subpayout exposure and fraction survive reload");
        var savedAgain = restored.Capture(); savedAgain.entries[0].numerator[0] = 29;
        Check(restored.Capture().entries[0].numerator[0] == 0, "C23 captured numerators do not alias live ledger");
        ledger = new SimultaneousProductionLedger(); paid = 0;
        ledger.Tick(10, new List<SimultaneousProductionLedger.Producer>(), collect);
        ledger.Tick(20, producers, collect);
        Check(paid == 4, "C23 newlybuilt producer earns only twentyseconds of exposure");
        ledger = new SimultaneousProductionLedger(); paid = 0;
        ledger.Tick(2.5, new List<SimultaneousProductionLedger.Producer> { Producer("old", 12) }, collect);
        ledger.Tick(2.5, new List<SimultaneousProductionLedger.Producer>(), collect);
        Check(paid == 1 && ledger.Capture().entries.Count == 0, "C23 destroyed producer pays earnedwhole unit once and discards own fractional remainder");
        ledger.Tick(5, new List<SimultaneousProductionLedger.Producer> { Producer("new", 1) }, collect);
        Check(paid == 1, "C23 replacement does not inherit destroyed producer remainder");
        ledger = new SimultaneousProductionLedger(); paid = 0;
        ledger.Tick(15, new List<SimultaneousProductionLedger.Producer> { Producer("upgrade", 4) }, collect);
        ledger.Tick(15, new List<SimultaneousProductionLedger.Producer> { Producer("upgrade", 10) }, collect);
        Check(paid == 7, "C23 upgrade retains exposure atold andnew output rates");
        ledger = new SimultaneousProductionLedger(); paid = 0;
        var duplicate = Producer("duplicate", 6);
        ledger.Tick(30, new[] { duplicate, duplicate }, collect);
        Check(paid == 6, "C23 duplicate producer list cannot doublecredit");
        var recipe = new FacilityData.FacilityLevelData { Output = new FacilityData.ProductionBundle { Wood = 7 } };
        Check(SimultaneousProductionLedger.EligibleRecipe(recipe), "C23 guaranteed independent recipe eligible");
        recipe.Input.Water = 1;
        Check(!SimultaneousProductionLedger.EligibleRecipe(recipe), "C23 processing input prevents split output exploitation");
        recipe.Input = default; recipe.Maintenance.Bread = 1;
        Check(!SimultaneousProductionLedger.EligibleRecipe(recipe), "C23 maintenance remains thirtysecond governed");
        recipe.Maintenance = default; recipe.ProductionIntervalTurns = 2;
        Check(!SimultaneousProductionLedger.EligibleRecipe(recipe), "C23 multiround production excluded");
        recipe.ProductionIntervalTurns = 1; recipe.Output.Citizen = 1;
        Check(!SimultaneousProductionLedger.EligibleRecipe(recipe), "C23 population output excluded");
        ledger = new SimultaneousProductionLedger(); paid = 0;
        ledger.Tick(4, producers, collect);
        Check(ledger.Preview("seven", Team.Player, producers[0].output, .5).IsEmpty, "C23 forecast doesnot pay before nextdeadline");
        Check(ledger.Preview("seven", Team.Player, producers[0].output, 26).Wood == 7, "C23 forecast includes own earnednumerator atactual deadlines");
        Check(ledger.Preview("seven", Team.Enemy, producers[0].output, 26).IsEmpty, "C23 forecast cannot query another faction entry");
        var invalid = ledger.Capture(); invalid.microFraction = double.NaN;
        Check(!invalid.Valid, "C23 nonfinite fraction snapshot rejected");
        Check(!ledger.Tick(double.NaN, producers, collect) && paid == 0, "C23 invalid time cannot mint resources");
        Debug.Log("[CombatV03Ledger] COMPLETE checks=" + checks);
    }
    static SimultaneousProductionLedger.Producer Producer(string id, int wood) => new SimultaneousProductionLedger.Producer
    { actor = id, team = Team.Player, output = new FacilityData.ProductionBundle { Wood = wood } };
    public static void Run(TurnGenerator live)
    {
        Core();
        var runtime = live.Simultaneous;
        var oldLedger = runtime.Production.Capture();
        var settings = runtime.Settings;
        bool oldFlag = settings.fractionalProduction; int oldVersion = settings.combatVersion;
        float oldRound = settings.roundSeconds;
        var random = UnityEngine.Random.state;
        var assets = new List<UnityEngine.Object>();
        try
        {
            settings.combatVersion = 3; settings.fractionalProduction = true; settings.roundSeconds = 30;
            using var fixture = new R2ConstructionEconomyTests.Fixture(live.Systems, Team.Player);
            fixture.Engineer.gameObject.SetActive(false);
            typeof(FactionState).GetProperty("Simultaneous", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .SetValue(fixture.State, runtime);
            var res = fixture.Resources;
            res.Wood = res.Stone = res.Water = res.Iron = res.MagicOre = res.Wheat = res.Bread = res.Citizen = 0;
            fixture.State.PlayerNation.TurnsAlive = fixture.State.EnemyNation.TurnsAlive = 100;
            var definition = ScriptableObject.CreateInstance<FacilityDefinitionData>(); assets.Add(definition);
            definition.definitionId = "combat-v03-ledger-fixture"; definition.behaviourKind = FacilityKind.LoggingCamp;
            definition.levels = new[] { new FacilityData.FacilityLevelData { HP = 100,
                Output = new FacilityData.ProductionBundle { Wood = 7 }, BonusOutput1 = new FacilityData.ProductionBundle { Stone = 2 }, BonusChance1 = 1 } };
            var source = new GameObject("Independent production fixture"); source.transform.SetParent(fixture.Builder.PlayerBuildingParent);
            var actor = source.AddComponent<Status>(); actor.team = Team.Player; actor.type = Type.Building; actor.facilityKind = FacilityKind.LoggingCamp;
            actor.AuthoredFacility = definition; actor.Level = 1; actor.MaxHP = actor.HP = 100;
            var ledger = new SimultaneousProductionLedger();
            fixture.Economy.TickSplitProduction(30, ledger);
            Check(res.Wood == 7 && res.Stone == 0, "C23 nativeadapter splits guaranteed output butdoesnot rollchancebonuses");
            fixture.Economy.ProcessTurn(Team.Player);
            Check(res.Wood == 7 && res.Stone == 2, "C23 nativeboundary doesnot doubleproduce; chancebonus remainsone boundary event");
            fixture.State.PlayerNation.ResourceCapacity = 1;
            int cap = fixture.State.GetResourceCap(Team.Player); res.Wood = cap - 1;
            fixture.Economy.TickSplitProduction(30, ledger);
            Check(res.Wood == cap, "C23 nativewarehousecap applied atsplit payments");
            fixture.State.PlayerNation.ResourceCapacity = 0;
            res.Wood = 0; settings.fractionalProduction = false;
            fixture.Economy.TickSplitProduction(30, ledger);
            Check(res.Wood == 0, "C23 comparisonflag OFF disables newclock income");
            fixture.Economy.ProcessTurn(Team.Player);
            Check(res.Wood == 7, "C23 comparisonflag OFF preserves originalboundary income");
            settings.fractionalProduction = true; res.Wood = res.Stone = 0;
            ledger = new SimultaneousProductionLedger(); fixture.Economy.TickSplitProduction(4, ledger);
            runtime.Production.Restore(ledger.Capture());
            var board = fixture.Board();
            var forecast = new StrategicEconomyForecast { ForecastTurns = 1 };
            float predicted = forecast.Diagnose(board, false).Get(ResourceKind.Wood).ProjectedStock;
            fixture.Economy.TickSplitProduction(runtime.RoundRemaining, runtime.Production);
            fixture.Economy.ProcessTurn(Team.Player);
            Check(Math.Abs(predicted - res.Wood) < .001, "C23 nativeownforecast matches savedledger partialround payout andskipnominal income");
            var processing = ScriptableObject.CreateInstance<FacilityDefinitionData>(); assets.Add(processing);
            processing.definitionId = "combat-v03-processing-fixture"; processing.behaviourKind = FacilityKind.Mine;
            processing.levels = new[] { new FacilityData.FacilityLevelData { HP = 100, Input = new FacilityData.ProductionBundle { Water = 3 },
                Output = new FacilityData.ProductionBundle { Iron = 8 } } };
            var processor = new GameObject("Processing fixture"); processor.transform.SetParent(fixture.Builder.PlayerBuildingParent);
            var processActor = processor.AddComponent<Status>(); processActor.team = Team.Player; processActor.type = Type.Building;
            processActor.AuthoredFacility = processing; processActor.facilityKind = FacilityKind.Mine; processActor.Level = 1; processActor.MaxHP = processActor.HP = 100;
            res.Iron = res.Water = 0; fixture.Economy.TickSplitProduction(30, ledger); fixture.Economy.ProcessTurn(Team.Player);
            Check(res.Iron == 0, "C23 processing inputshortage cannot earn split orboundary output");
            res.Water = 3; fixture.Economy.ProcessTurn(Team.Player);
            Check(res.Iron == 8 && res.Water == 0, "C23 processing consumes full inputonce andproduces onlyatboundary");
            var maintained = ScriptableObject.CreateInstance<FacilityDefinitionData>(); assets.Add(maintained);
            maintained.definitionId = "combat-v03-maintenance-fixture"; maintained.behaviourKind = FacilityKind.Well;
            maintained.levels = new[] { new FacilityData.FacilityLevelData { HP = 100, Maintenance = new FacilityData.ProductionBundle { Bread = 1 },
                Output = new FacilityData.ProductionBundle { Water = 6 } } };
            var maintenanceObject = new GameObject("Maintenance fixture"); maintenanceObject.transform.SetParent(fixture.Builder.PlayerBuildingParent);
            var maintenanceActor = maintenanceObject.AddComponent<Status>(); maintenanceActor.team = Team.Player; maintenanceActor.type = Type.Building;
            maintenanceActor.AuthoredFacility = maintained; maintenanceActor.facilityKind = FacilityKind.Well;
            maintenanceActor.Level = 1; maintenanceActor.MaxHP = maintenanceActor.HP = 100;
            res.Bread = res.Water = 0;
            fixture.Economy.TickSplitProduction(30, ledger); fixture.Economy.ProcessTurn(Team.Player);
            Check(res.Water == 0 && !maintenanceActor.BuildingOperationAvailable, "C23 maintenance shortage retains thirtysecond stop andcannot earnsplit income");
            res.Bread = 1; fixture.Economy.ProcessTurn(Team.Player);
            Check(res.Bread == 0 && res.Water == 6, "C23 maintenance payment occurs once atboundary beforeits output");
            fixture.Economy.TickSplitProduction(30, ledger);
            Check(res.Bread == 0 && res.Water == 6, "C23 five second production never repeats expenses orprocessing output");
            settings.roundSeconds = 20;
            Check(!EconomySystem.SplitProductionEnabled(runtime), "C23 unsupported roundduration cannot activate mismatched fractional economy");
        }
        finally
        {
            runtime.Production.Restore(oldLedger); settings.combatVersion = oldVersion; settings.fractionalProduction = oldFlag; settings.roundSeconds = oldRound;
            UnityEngine.Random.state = random;
            foreach (var asset in assets) UnityEngine.Object.DestroyImmediate(asset);
        }
        Debug.Log("[CombatV03Ledger] NATIVE COMPLETE checks=" + checks);
    }
}
#endif
