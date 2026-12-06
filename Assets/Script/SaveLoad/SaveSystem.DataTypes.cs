using System;
using System.Collections.Generic;
using UnityEngine;

// =====================================================================
//  SaveSystem.DataTypes — 全 [Serializable] データクラス定義
//  JsonUtility で扱えるよう、plain-field クラス/struct を定義する。
// =====================================================================
public static partial class SaveSystem
{
    // ================================================================
    //  プロファイルデータ（脅威度 + 通算データ）
    // ================================================================

    [Serializable]
    public class ProfileData
    {
        public int SchemaVersion = CurrentProfileVersion;
        public string GameVersion, CreatedVersion, LastSavedVersion;
        public int ThreatLevel = 1;
        public int TotalWins = 0;
        public int TotalLosses = 0;
        public List<MatchAnalysisData> MatchHistory = new List<MatchAnalysisData>();
        // Retained across game reloads; completion and progression are saved atomically.
        public List<string> CompletedMatchIds = new List<string>();

        // 機械学習AI通算データ
        public int MLTotalMatchesTrained = 0;
        public int MLTotalTrainingSteps = 0;
        public bool MLWeightsExist = false;
    }

    [Serializable]
    public class MatchAnalysisData
    {
        public int TurnsPlayed;
        public string PrimaryFailure;
    }

    // ================================================================
    //  ゲームセーブデータ
    // ================================================================

    [Serializable]
    public class GameSaveData
    {
        /// <summary>セーブデータバージョン（互換性管理用）</summary>
        public int Version = CurrentSaveVersion;
        // Version is retained for v0-v6 readers. Both fields must agree in v7 and later.
        public int SchemaVersion = CurrentSaveVersion;
        public string GameVersion, CreatedVersion, LastSavedVersion;
        public string Checkpoint = PlayerTurnCheckpoint;
        public string MatchId = Guid.NewGuid().ToString("N");

        public string SaveDate;
        public bool PreserveLegacySave;
        public bool EstimatedRealtimeClock;
        public int MigratedFromVersion;
        public int Turn;
        public int ThreatLevel;
        public SummonTurnRules.Snapshot SummonTurn;
        public bool HasSimultaneousMode;
        public SimultaneousRuntime.Snapshot Simultaneous;

        // ユニット
        public List<UnitSaveData> Units = new List<UnitSaveData>();

        // 資源
        public ResourceSaveData PlayerResources = new ResourceSaveData();
        public ResourceSaveData EnemyResources = new ResourceSaveData();

        // AP
        public APSaveData PlayerAP = new APSaveData();
        public APSaveData EnemyAP = new APSaveData();

        // サブクリスタル
        public List<NeutralFactionSystem.SpawnRecord> IndependentUnits;
        public int PreviousMonsterCount;
        public int IndependentLastRound = -1;
        public List<string> SpawnedIntruders;
        public List<RewardRecord> Rewards;
        public WildBossSystem.Snapshot WildBoss;
        public ThirdFactionDirectorState ThirdFaction;
        public bool DeveloperAutoplayUsed;
        public List<DungeonSystem.DungeonInfo> Dungeons;
        public int DungeonLastRound = -1;
        public int PlayerSubCrystals;
        public int EnemySubCrystals;

        // マップシード（再生成用）
        public bool R1Terrain;
        public List<Vector3Int> LandOverrides;
        public CampaignRewards Campaign;
        public bool FixedHomelands;
        public bool CenteredHomelands;
        public int MapWidth, MapDepth;
        public int MapMinY = 0, MapMaxY = 2, MapAverageFoundation = 2, MapAmplitude = 6;
        public bool HasMapGenerationSettings;
        public bool HasExplicitMapSnapshot;
        public float MapNoiseScale, MapRiverHalfWidth;
        public float MapSeedX;
        public float MapSeedZ;
        // Optional sparse overlay: older saves have no environment objects.
        public TerrainEnvironmentRuntime.Snapshot Environment;

        // クリスタル位置
        public float PCPx, PCPy, PCPz;
        public float ECPx, ECPy, ECPz;

        // タイマー
        public TimerSaveData Timer = new TimerSaveData();

        // 霧の戦争（探索済みタイル）
        public FogSaveData Fog = new FogSaveData();

        // AI状態
        public AISaveData AI = new AISaveData();
        // Developer player AI may be toggled off before saving. Keep its observations independent.
        public EnemyTerritoryIntelState PlayerTerritoryIntel;
        public bool HasPlayerTerritoryIntelSnapshot;
        public AIObservedMemoryState PlayerObservedMemory;
        public bool HasPlayerObservedMemorySnapshot;
        public AIUnitPreservationState PlayerPreservation;
        public bool HasPlayerPreservationSnapshot;

        // NationState追加データ
        public NationExtraSaveData PlayerNationExtra = new NationExtraSaveData();
        public NationExtraSaveData EnemyNationExtra = new NationExtraSaveData();
    }

    [Serializable]
    public class UnitSaveData
    {
        public string ReflectionLifeId;
        public SpecialState Special;
        public NaturalRecoveryState NaturalRecovery;
        public bool HasBarrierSnapshot;
        public int Barrier, MaxBarrier;
        public BarrierRecoveryState BarrierRecovery;
        public bool HasPrimaryCommanderRole, IsPrimaryCommander;
        public string Kind;
        public string DefinitionId;
        public string Team;
        public string Type;
        public int HP;
        public int MaxHP;
        public int ATK;
        public int DEF;
        // v8 records the formal baseline, so balance edits retain earned stat bonuses on resume.
        public bool HasDefinitionStatSnapshot;
        public int DefinitionMaxHP, DefinitionATK, DefinitionDEF;
        public int FixedStatsRevision;
        public bool FixedStatsMigrationDeferred;
        public LegacyUnitStatSnapshot LegacyUnitStats;
        public int Level;
        public int ShieldTurns;
        public bool ShieldActivated;
        public bool ShieldEverActivated;
        public int MainCrystalRuleVersion;
        public MainCrystalCounterState MainCrystalCounter;
        public float PosX, PosY, PosZ;
        public string Direction;
        public string PassiveSkill;
        public int AssignedSkillId;
        public int SkillCooldown;
        public string FacilityKind;
        public string AuthoredFacilityId;
        public bool IsActive;
        public int Fatigue;
        public int UpkeepUnpaidTurns;
        public int LastMaintenanceRound = -1;
        public bool BuiltByEngineer;
        public bool BuildingOperationAvailable = true;
        public int Experience;
        public string SpecialAbility;
        public bool SurvivalInstinctUsed;
        public bool HasMovedThisTurn;
        public bool SummonAttackLocked;
        public int NormalAttacksThisTurn;
        public bool FirstSkillUsedThisTurn, DebuffNullifiedThisTurn, InterceptUsedThisTurn;

        // 状態異常
        public List<EffectSaveData> ActiveEffects = new List<EffectSaveData>();
    }

    [Serializable]
    public class EffectSaveData
    {
        public string DebuffType;
        public string BuffType;
        public int RemainingTurns;
    }

    [Serializable]
    public class ResourceSaveData
    {
        public int Wood, Stone, Water, MagicOre;
        public int Iron, Wheat, Bread, Citizen;
    }

    [Serializable]
    public class APSaveData
    {
        public int Current, Reset, Plus, Minus;
    }

    // ================================================================
    //  タイマーセーブデータ
    // ================================================================

    [Serializable]
    public class TimerSaveData
    {
        public float TurnTimeRemaining;
        public float PlayerTotalTime;
        public float EnemyTotalTime;
        public float TurnTimeLimit;
    }

    // ================================================================
    //  霧の戦争セーブデータ（探索済みタイル座標リスト）
    // ================================================================

    [Serializable]
    public class FogSaveData
    {
        public List<Vec3IntData> PlayerExplored = new List<Vec3IntData>();
        public List<Vec3IntData> EnemyExplored = new List<Vec3IntData>();
    }

    [Serializable]
    public class Vec3IntData
    {
        public int X, Y, Z;

        public Vec3IntData() { }
        public Vec3IntData(Vector3Int v) { X = v.x; Y = v.y; Z = v.z; }
        public Vector3Int ToVector3Int() => new Vector3Int(X, Y, Z);
    }

    // ================================================================
    //  AI状態セーブデータ
    // ================================================================

    [Serializable]
    public class AISaveData
    {
        public AIUnitPreservationState Preservation;
        public bool HasPreservationSnapshot;
        public AIObservedMemoryState ObservedMemory;
        public bool HasObservedMemorySnapshot;
        public EnemyTerritoryIntelState TerritoryIntel;
        public bool HasTerritoryIntelSnapshot;
        public AIReflectionBattleState Reflection;
        public AIOperationBattleState Operations;
        public AIExplorationState Exploration;
        // AIPersonality
        public string MajorPersonality;
        public int TraitCaution, TraitCommand, TraitObsession;
        public int TraitDefense, TraitTactics, TraitDevelopment;

        public AIPlan Operation;
        public PersistentStrategicObjective StrategicObjective;

        // AICommander 統計
        public string CurrentStrategy;
        public int TotalMoves, TotalAttacks, TotalSkills;
        public int TotalRetreats, TotalBuilds, TotalSummons;
        public int TotalKills;
        public int AITurnCount;
        public int RngSeed;
        public bool HasDeterministicSeed;
        public string RandomAlgorithm = "system-random-v1";

        // AILearning
        public bool LearningActive;
        public List<CellCountData> FailedFrontalAttacks = new List<CellCountData>();
        public List<CellCountData> SuccessFlanks = new List<CellCountData>();
        public List<CellCountData> IsolatedDeaths = new List<CellCountData>();
        public List<CellCountData> PlayerDefensePositions = new List<CellCountData>();
        public List<CellCountData> RouteSuccess = new List<CellCountData>();
        public List<CellCountData> RouteFailure = new List<CellCountData>();
        public float LearningCaution, LearningCommand, LearningTactics;
        public float LearningDefense, LearningDevelop;

        // 機械学習AI状態
        public bool MLActive;
        public int MLTotalMatchesTrained;
        public float MLAverageLoss;
    }

    [Serializable]
    public class CellCountData
    {
        public int X, Y, Z;
        public int Count;

        public CellCountData() { }
        public CellCountData(Vector3Int cell, int count)
        {
            X = cell.x; Y = cell.y; Z = cell.z;
            Count = count;
        }
    }

    // ================================================================
    //  NationState追加データ
    // ================================================================

    [Serializable]
    public class NationExtraSaveData
    {
        public int TurnsAlive;
        public List<int> PendingReturns = new List<int>();
        public int StarvationCounter;
        public int CitizenCapacity;
        public int ResourceCapacity;
        public int BarracksXP;
    }
}
