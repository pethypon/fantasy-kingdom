using System;
using System.Collections.Generic;
using UnityEngine;

// =====================================================================
//  SaveSystem.Restore — セーブデータからゲーム状態を復元
// =====================================================================
public static partial class SaveSystem
{
    // ================================================================
    //  資源・AP 復元ヘルパー
    // ================================================================

    public static void RestoreResources(ResourceSaveData src, FactionState.ResourceData dst)
    {
        if(src==null || dst==null) return;
        dst.SetWhole(new FacilityData.ProductionBundle {Wood=src.Wood,Stone=src.Stone,Water=src.Water,
            MagicOre=src.MagicOre,Iron=src.Iron,Wheat=src.Wheat,Bread=src.Bread,Citizen=src.Citizen});
    }

    public static void RestoreAP(APSaveData src, FactionState.APData dst)
    {
        if (src == null || dst == null) return;
        dst.Reset = Mathf.Clamp(src.Reset <= 0 ? 30 : src.Reset, 3, APSystem.MaximumAP);
        dst.Plus = Mathf.Clamp(src.Plus, 0, GameConstants.MaxAP);
        dst.Minus = Mathf.Clamp(src.Minus, 0, GameConstants.MaxAP);
        dst.Current = Mathf.Clamp(src.Current, 0, dst.Maximum);
    }

    // ================================================================
    //  タイマー復元
    // ================================================================

    public static void RestoreTimer(TimerSaveData src, TimerSystem timer)
    {
        if (src == null || timer == null) return;
        timer.PlayerTotalTime = src.PlayerTotalTime;
        timer.EnemyTotalTime = src.EnemyTotalTime;
        timer.TurnTimeLimit = src.TurnTimeLimit;
        timer.RestoreTurnTimeRemaining(src.TurnTimeRemaining);
    }

    // ================================================================
    //  霧の戦争復元
    // ================================================================

    public static void RestoreFog(FogSaveData src, VisionGenerator visionGen)
    {
        if (src == null || visionGen == null) return;

        visionGen.ClearExplored(Team.Player);
        visionGen.ClearExplored(Team.Enemy);

        foreach (var v in src.PlayerExplored)
            visionGen.AddExplored(Team.Player, v.ToVector3Int());
        foreach (var v in src.EnemyExplored)
            visionGen.AddExplored(Team.Enemy, v.ToVector3Int());
    }

    // ================================================================
    //  NationState追加データ復元
    // ================================================================

    public static void RestoreNationExtra(NationExtraSaveData src, NationState nation)
    {
        if (src == null || nation == null) return;
        nation.PendingReturns = new List<int>(src.PendingReturns);
        nation.StarvationCounter = Mathf.Max(0, src.StarvationCounter);
        nation.TurnsAlive = Mathf.Max(0, src.TurnsAlive);
        nation.CitizenCapacity = src.CitizenCapacity;
        nation.ResourceCapacity = src.ResourceCapacity;
        nation.BarracksXP = src.BarracksXP;
    }

    // ================================================================
    //  AI状態復元
    // ================================================================

    public static void RestoreAILearning(AISaveData src, AILearning learning)
    {
        if (src == null || learning == null) return;

        learning.SaveCautionModifier = src.LearningCaution;
        learning.SaveCommandModifier = src.LearningCommand;
        learning.SaveTacticsModifier = src.LearningTactics;
        learning.SaveDefenseModifier = src.LearningDefense;
        learning.SaveDevelopModifier = src.LearningDevelop;

        RestoreCellCountDict(src.FailedFrontalAttacks, learning.SaveFailedFrontalAttacks);
        RestoreCellCountDict(src.SuccessFlanks, learning.SaveSuccessFlanks);
        RestoreCellCountDict(src.IsolatedDeaths, learning.SaveIsolatedDeaths);
        RestoreCellCountDict(src.PlayerDefensePositions, learning.SavePlayerDefensePositions);
        RestoreCellCountDict(src.RouteSuccess, learning.SaveRouteSuccess);
        RestoreCellCountDict(src.RouteFailure, learning.SaveRouteFailure);
    }

    public static void RestoreAICommander(AISaveData src, AICommander commander)
    {
        if (src == null || commander == null) return;

        commander.SaveTotalMoves = src.TotalMoves;
        commander.SaveTotalAttacks = src.TotalAttacks;
        commander.SaveTotalSkills = src.TotalSkills;
        commander.SaveTotalRetreats = src.TotalRetreats;
        commander.SaveTotalBuilds = src.TotalBuilds;
        commander.SaveTotalSummons = src.TotalSummons;
        commander.SaveTotalKills = src.TotalKills;
        commander.SaveTurnCount = src.AITurnCount;
        commander.RestoreObservedMemory(src.HasObservedMemorySnapshot ? src.ObservedMemory : null);
        commander.RestorePlan(src.Operation);
        commander.RestorePreservationState(src.HasPreservationSnapshot ? src.Preservation : null);
        commander.RestoreStrategicObjective(src.StrategicObjective);
        commander.RestoreTerritoryState(src.HasTerritoryIntelSnapshot ? src.TerritoryIntel : null);

        if (StableSaveKeys.TryParse<TurnStrategy>(src.CurrentStrategy, out var strategy))
            commander.RestoreStrategy(strategy);

        RestoreAILearning(src, commander.Learning);
        commander.RestoreReflectionState(src.Reflection);
        commander.RestoreOperationState(src.Operations);
        commander.RestoreExplorationState(src.Exploration);
    }

    static void RestoreCellCountDict(List<CellCountData> src, Dictionary<Vector3Int, int> dst)
    {
        if (src == null || dst == null) return;
        dst.Clear();
        foreach (var entry in src)
            dst[new Vector3Int(entry.X, entry.Y, entry.Z)] = entry.Count;
    }
}
