using System.Collections.Generic;
using UnityEngine;

// =====================================================================
//  SimBoardState — 完全シミュレーション可能な盤面状態
//  GameObjectに一切依存せず、Clone()で効率的に複製可能
//  移動・攻撃・建築・召喚・ステータス効果をシミュレーション実行できる
//
//  実装は以下の partial ファイルに分離されている:
//    - SimBoardState.Actions.cs   行動適用 (Move/Attack/Build/Summon/Skill)
//    - SimBoardState.Combat.cs    ダメージ計算・シールド・AP式
//    - SimBoardState.Turn.cs      ターン遷移 (AP/DoT/Tick/CD)
//    - SimBoardState.Vision.cs    視界推定 (Raycast不要近似)
// =====================================================================
public partial class SimBoardState
{
    // ---- ユニットデータ ----
    public List<SimUnit> Units;
    // Definition values are captured once. Nested clones share this read-only snapshot.
    internal Dictionary<Kind, SimRecruitmentDefinition> RecruitmentDefinitions;
    internal Kind[] RecruitmentKinds;
    public bool TryGetRecruitment(Kind kind, out SimRecruitmentDefinition definition)
    {
        definition = default;
        return RecruitmentDefinitions != null && RecruitmentDefinitions.TryGetValue(kind, out definition);
    }
    public bool RecruitmentAvailable(SimRecruitmentDefinition definition, Team simulatedTeam)
    {
        Team actual = RealActorTeam == Team.Player ? (simulatedTeam == Team.Enemy ? Team.Player : Team.Enemy) : simulatedTeam;
        return actual == Team.Player ? definition.AvailableToPlayer : definition.AvailableToEnemy;
    }

    // The search always maximizes simulated Enemy. Only snapshot ownership is
    // normalized; live Status teams and world-space facing stay unchanged.
    public Team RealActorTeam = Team.Enemy;
    public Direction EnemySummonDirection = Direction.S;
    public Direction PlayerSummonDirection = Direction.N;

    public Team ToSimulationTeam(Team actualTeam)
    {
        if (RealActorTeam != Team.Player) return actualTeam;
        if (actualTeam == Team.Player) return Team.Enemy;
        if (actualTeam == Team.Enemy) return Team.Player;
        return actualTeam;
    }

    // ---- AP ----
    public int EnemyAP;
    public int PlayerAP;
    public int EnemySummons, PlayerSummons;
    public bool Simultaneous;
    public int FatigueMaximum = 3, SummonAPMultiplier = 1;
    public int EnemyAvailableSummons, PlayerAvailableSummons;
    public bool CanSummonNow(Team team) => Simultaneous
        ? (team == Team.Enemy ? EnemyAvailableSummons : PlayerAvailableSummons) > 0
        : SummonsThisTurn(team) < SummonTurnRules.Limit;
    int QuoteFatigue(int fatigue) => Simultaneous ? Mathf.Clamp(fatigue,0,FatigueMaximum) : Mathf.Max(0,fatigue);
    void AddActionFatigue(SimUnit unit)
    {
        bool startClock = unit.Fatigue == 0;
        unit.Fatigue = (int)System.Math.Min(int.MaxValue,(long)unit.Fatigue+1+GameConstants.GetExtraFatiguePerAction(unit.Kind));
        if (Simultaneous)
        {
            unit.Fatigue = Mathf.Min(FatigueMaximum,unit.Fatigue);
            if (startClock && unit.Fatigue > 0) unit.FatigueRecovery = IndividualFatigue ? FatigueRecoverySeconds : FatigueRecoverySeconds-GlobalFatigueFraction;
        }
    }
    internal CampaignRewards.ArmyBonus ownArmyBonus;
    int defeatSouls, soulCap;
    int recruitmentDepth = MapCreate.TacticalSize;
    internal int standardSoulCost, ownSouls, possibleOpponentSouls;
    internal int SoulCost(Kind kind) => standardSoulCost == 0 ? 0 :
        CampaignRewards.RecruitmentCost(kind, TryGetRecruitment(kind, out var definition) ? definition.SoulCostOverride : 0, standardSoulCost);
    internal bool CanPaySouls(Team team, Kind kind) => SoulCost(kind) <= (team == Team.Enemy ? ownSouls : possibleOpponentSouls);
    internal bool CanRecruitInTerritory(Team team, Vector3Int cell)
    {
        // A crystal grants adjacent recruitment space, never its own footprint.
        foreach (var unit in Units)
            if (unit.IsAlive && unit.Kind == Kind.SubCrystal && GridHelper.MatchXZ(unit.Position, cell))
                return false;
        if (standardSoulCost == 0) return true;
        Team actual = team == Team.Enemy ? RealActorTeam : RealActorTeam == Team.Player ? Team.Enemy : Team.Player;
        if (MapCreate.InHomeRows(cell.z, actual, recruitmentDepth)) return true;
        Team opponent = actual == Team.Player ? Team.Enemy : Team.Player;
        if (MapCreate.InHomeRows(cell.z, opponent, recruitmentDepth)) return false;
        foreach (var unit in Units)
            if (unit.Team == team && unit.IsAlive && unit.Kind == Kind.SubCrystal &&
                GridHelper.ChebyshevDistance(unit.Position, cell) <= SubCrystalSystem.SubCrystalTerritoryRadius)
                return true;
        return false;
    }
    public int SummonsThisTurn(Team team) => team == Team.Enemy ? EnemySummons : team == Team.Player ? PlayerSummons : SummonTurnRules.Limit;

    // ---- AP基礎値（ターン開始リセット用） ----
    public int EnemyAPReset;
    public int PlayerAPReset;

    // ---- クリスタル ----
    public Vector3Int EnemyCrystalPos;
    public Vector3Int PlayerCrystalPos;

    // ---- 建築 ----
    public Dictionary<FacilityKind, int> EnemyBuildingCounts;
    public Dictionary<FacilityKind, int> PlayerBuildingCounts;

    // ---- マップデータ (共有・変更しない) ----
    public HashSet<Vector3Int> MapTiles; // 有効なタイル座標 (Y=0化済み)

    // Immutable observed terrain shared by search clones; never capture unexplored cells.
    public HashSet<Vector3Int> Mountains = new HashSet<Vector3Int>();
    public HashSet<Vector3Int> Water = new HashSet<Vector3Int>();
    public bool CanTraverse(Vector3Int from, Vector3Int to) => Trace(from, to, true);
    public bool CanAttack(SimUnit unit, Vector3Int to) =>
        (unit.Kind != Kind.Thunderbird || ObserverSees(unit, to)) && (
        (MapCreate.IsArcingAttack(unit.Kind, unit.Facility) && GridHelper.ChebyshevDistance(unit.Position, to) >= 2f)
        || Trace(unit.Position, to, false));
    bool Blocked(int x, int z, bool movement)
    {
        var cell = new Vector3Int(x,0,z);
        return Mountains.Contains(cell) || (movement && (Water.Contains(cell) || !MapTiles.Contains(cell)));
    }
    bool Trace(Vector3Int from, Vector3Int to, bool movement)
    {
        int x=from.x,z=from.z,nx=Mathf.Abs(to.x-x),nz=Mathf.Abs(to.z-z);
        int sx=System.Math.Sign(to.x-x),sz=System.Math.Sign(to.z-z),ix=0,iz=0;
        while(ix<nx || iz<nz)
        {
            int d=(1+2*ix)*nz-(1+2*iz)*nx;
            if(d==0) {
                if(Blocked(x+sx,z,movement)||Blocked(x,z+sz,movement)) return false;
                x+=sx; z+=sz; ix++; iz++;
            } else if(d<0) {x+=sx;ix++;} else {z+=sz;iz++;}
            if(Blocked(x,z,movement)) return false;
        }
        return !Mountains.Contains(from) && !(movement && Water.Contains(from));
    }

    // ---- 占有セル ----
    HashSet<Vector3Int> _occupiedCells;

    // ---- ターン数 ----
    public int TurnCount;

    // ================================================================
    //  生成: 実際のゲーム状態からスナップショットを作成
    // ================================================================
    public static SimBoardState CreateFromGame(AIBoardState realBoard, MoveGenerator moveGen,
        UnitSetting unitSet, CrystalSystem crystalSystem, APSystem apSystem)
    {
        var state = new SimBoardState();
        state.Units = new List<SimUnit>();
        state.TurnCount = realBoard.TurnCount;
        state.RealActorTeam = realBoard.ActorTeam;
        var runtime = apSystem != null ? apSystem.GetComponent<TurnGenerator>()?.Simultaneous : null;
        state.Simultaneous = runtime?.Enabled == true;
        if (state.Simultaneous)
        {
            state.FatigueMaximum = runtime.Settings.fatigueMaximum;
            state.SummonAPMultiplier = runtime.Settings.summonPolicy == SimultaneousSummonPolicy.DoubleAPUnlimited ? 2 : 1;
            state.EnemyAvailableSummons = runtime.Settings.summonPolicy == SimultaneousSummonPolicy.DoubleAPUnlimited ? int.MaxValue
                : apSystem.GetComponent<TurnGenerator>().Systems.SummonSystem.RemainingSummons(realBoard.ActorTeam);
            state.PlayerAvailableSummons = runtime.Settings.summonPolicy == SimultaneousSummonPolicy.DoubleAPUnlimited ? int.MaxValue : 1;
        }
        state.EnemySummons = realBoard.SummonsThisTurn;
        var rules = realBoard.PublicRewardSettings;
        if (rules != null)
        {
            state.ownArmyBonus = realBoard.OwnArmyBonus;
            state.recruitmentDepth = moveGen?.mapcreate?.maxZ ?? MapCreate.TacticalSize;
            state.standardSoulCost = rules.summonCost;
            state.defeatSouls = rules.defeatSouls; state.soulCap = rules.soulCap;
            state.ownSouls = realBoard.KnownSoulStock;
            // Conservative possible reply based only on publicly available reward rounds.
            state.possibleOpponentSouls = (int)System.Math.Min(rules.soulCap, rules.initialSouls + (long)(state.TurnCount / 5) * rules.soulReward);
        }
        if (unitSet?.UnitDataMap != null)
        {
            state.RecruitmentDefinitions = new Dictionary<Kind, SimRecruitmentDefinition>(unitSet.UnitDataMap.Count);
            foreach (var pair in unitSet.UnitDataMap)
                if (pair.Value != null && pair.Value.IsValidForAuthoring)
                    state.RecruitmentDefinitions[pair.Key] = new SimRecruitmentDefinition(pair.Value,
                        runtime?.Settings.combatVersion>=6 ? runtime.UnitTiming(pair.Value) : (RealtimeUnitTiming?)null);
            // Captured once and shared by clones; enum order keeps equivalent snapshots deterministic.
            var recruitmentKinds = new List<Kind>();
            foreach (var kind in UnitRoster.SummonableKinds)
                if (state.RecruitmentDefinitions.ContainsKey(kind)) recruitmentKinds.Add(kind);
            state.RecruitmentKinds = recruitmentKinds.ToArray();
        }
        if (state.RealActorTeam == Team.Player)
        {
            state.EnemySummonDirection = Direction.N;
            state.PlayerSummonDirection = Direction.S;
        }

        // マップタイル
        state.MapTiles = new HashSet<Vector3Int>();
        if (moveGen != null && moveGen.mapcreate != null)
        {
            foreach (var sp in realBoard.KnownTerrain())
            {
                state.MapTiles.Add(GridHelper.ToGridXZ(sp));
            }
        }

        if (moveGen != null && moveGen.mapcreate != null)
        {
            var map = moveGen.mapcreate;
            foreach (var cell in realBoard.ObservedTerrainCells) {
                if (cell.x < 0 || cell.z < 0 || cell.x >= map.maxX || cell.z >= map.maxZ) continue;
                if(map.IsHighMountain(cell.x,cell.z)) state.Mountains.Add(cell);
                if(map.IsRiver(cell.x,cell.z)) state.Water.Add(cell);
            }
        }
        // Own units become the maximizing side, regardless of their live team.
        int idCounter = 0;
        var capturedActors = new HashSet<Status>();
        foreach (var u in realBoard.AliveEnemyUnits)
        {
            if (u == null || !u.gameObject.activeInHierarchy) continue;
            state.Units.Add(CaptureObservedUnit(u, idCounter++, state.ToSimulationTeam(u.team),state.TurnCount,realBoard,state.Simultaneous));
            capturedActors.Add(u);
        }

        // Only observed opponents enter the snapshot. Neutral ownership is kept.
        foreach (var u in realBoard.AlivePlayerUnits)
        {
            if (u == null || !u.gameObject.activeInHierarchy) continue;
            state.Units.Add(CaptureObservedUnit(u, idCounter++, state.ToSimulationTeam(u.team),state.TurnCount,realBoard,state.Simultaneous));
            capturedActors.Add(u);
        }

        // クリスタル
        state.EnemyCrystalPos = ToCell(realBoard.EnemyCrystalPos);
        state.PlayerCrystalPos = ToCell(realBoard.PlayerCrystalPos);

        // クリスタルをユニットとして追加 (まだ追加されていなければ)
        var eCrystal = FindCrystalStatus(realBoard.OwnCrystalParent);
        if (eCrystal != null && !HasCrystal(state, Team.Enemy))
        {
            state.Units.Add(CaptureUnit(eCrystal, idCounter++, state.ToSimulationTeam(eCrystal.team),state.TurnCount,state.RealActorTeam == Team.Player));
            capturedActors.Add(eCrystal);
        }

        var pCrystal = realBoard.PlayerCrystalVisible ? FindCrystalStatus(realBoard.OpponentCrystalParent) : null;
        if (pCrystal != null && realBoard.PlayerCrystalVisible && !HasCrystal(state, Team.Player))
            state.Units.Add(CaptureUnit(pCrystal, idCounter++, state.ToSimulationTeam(pCrystal.team),state.TurnCount,state.RealActorTeam == Team.Player,!state.Simultaneous));

        // Owned structures also provide friendly vision. Only the board's observed snapshot is read.
        foreach (var observer in realBoard.SpecialObservedActors)
            if (observer.type != Type.Unit && (observer.team == realBoard.ActorTeam || observer.kind == Kind.SubCrystal)
                && capturedActors.Add(observer))
                state.Units.Add(CaptureUnit(observer, idCounter++, state.ToSimulationTeam(observer.team),state.TurnCount,state.RealActorTeam == Team.Player,
                    !state.Simultaneous || observer.team == state.RealActorTeam));

        // AP
        state.EnemyAPReset = apSystem.GetMaxAP(realBoard.ActorTeam);
        state.EnemyAP = Mathf.Clamp(realBoard.EnemyAP, 0, state.EnemyAPReset);
        // Opponent population is private. Keep the existing base estimate within authored limits.
        state.PlayerAPReset = Mathf.Clamp(30, 0, APSystem.MaximumAP);
        state.PlayerAP = state.PlayerAPReset;
        if (state.Simultaneous) state.CaptureTimeModel(runtime, capturedActors);

        // 建築カウント
        state.EnemyBuildingCounts = new Dictionary<FacilityKind, int>(realBoard.EnemyBuildingCounts);
        state.PlayerBuildingCounts = new Dictionary<FacilityKind, int>();

        state.CaptureCrystalCounterAreas(realBoard);
        state.RebuildOccupied();
        return state;
    }

    static bool HasCrystal(SimBoardState state, Team team)
    {
        for (int i = 0; i < state.Units.Count; i++)
            if (state.Units[i].Kind == Kind.Crystal && state.Units[i].Team == team)
                return true;
        return false;
    }

    static SimUnit CaptureUnit(Status s, int id, Team simulationTeam, int round, bool swapCounterTeams = false, bool allowPrivateClock = true)
    {
        var recovery = BarrierSystem.CopyState(s.BarrierRecovery);
        var su = new SimUnit
        {
            Id = id,
            Team = simulationTeam,
            Kind = s.kind,
            ActionProfile = BoardActionProfile.For(s),
            Timing = RealtimeUnitTimings.Resolve(s),
            Facility = s.facilityKind,
            Type = s.type,
            HP = s.HP,
            MaxHP = s.MaxHP,
            ATK = s.ATK,
            DEF = s.DEF,
            MaxBarrier = s.MaxBarrier,
            EngineerBarrierConfigured = s.kind == Kind.Engineer && BarrierSystem.UsesBarrier(s),
            Barrier = s.Barrier,
            BarrierSafeTurns = recovery.SafeTurns,
            BarrierLastRound = recovery.LastProcessedRound,
            BarrierDamaged = recovery.DamageSinceOwnTurn,
            BarrierLastDamagedRound = recovery.LastDamagedRound,
            BarrierHasRecovered = recovery.HasRecovered,
            BarrierHasOwnTurnBaseline = recovery.HasOwnTurnBaseline,
            BarrierRuleRevision = recovery.RuleRevision,
            BarrierFullHPObserved = recovery.FullHPObserved,
            SimulationRound = round,
            Position = GridHelper.ToGridXZ(s.transform.position),
            Direction = s.direction,
            IsBoss = s.IsBoss, IsWildBoss = s.isWildBoss, WildBossProtected = s.isWildBoss,
            IsPrimaryCommander = s.IsPrimaryCommander,
            AssignedSkillId = s.AssignedSkillId,
            SkillCooldown = s.SkillCooldown,
            SummonAttackLocked = allowPrivateClock && SummonTurnRules.AttackLocked(s),
            NormalAttacksThisTurn = s.NormalAttacksThisTurn,
            Fatigue = s.Fatigue,
            ShieldTurns = s.kind == Kind.Crystal ? 0 : s.ShieldTurns,
            ShieldActivated = s.kind != Kind.Crystal && s.ShieldActivated,
            LifeIdentity = s.ReflectionLifeId,
            CrystalCounter = s.kind == Kind.Crystal ? s.CrystalCounter?.Copy(swapCounterTeams,simulationTeam==Team.Enemy) : null,
            Passive = s.passiveskill,
            AssassinPassive = SpecialSkillRuntime.HasAssassinPassive(s),
            IceBindTurns = s.Special?.iceBindTurns ?? 0, DeathCurseTurns = s.Special?.deathCurseTurns ?? 0,
            MartyrWardTurns = s.Special?.martyrWardTurns ?? 0, ShieldStance = s.Special?.shieldStance == true,
            VisionZeroTurns = s.Special?.visionZeroTurns ?? 0,
            ScoutVisionPenaltyTurns = s.Special?.scoutVisionPenaltyTurns ?? 0,
            InnateVisionBonus = SpecialAbilitySystem.GetVisionBonus(s),
            CapturedVisionCells = CaptureVisionCells(s),
            AssassinLastEndRound = s.Special?.lastEndRound ?? -1,
            NaturalRecoverySafeTurns = Mathf.Clamp(s.NaturalRecovery?.ConsecutiveSafeTurns ?? 0, 0, NaturalRecoverySystem.SafeTurnThreshold),
            NaturalRecoveryLastRound = s.NaturalRecovery?.LastProcessedRound ?? -1,
            NaturalRecoveryHpLost = s.NaturalRecovery?.HpLostSinceLastOwnTurn ?? false,
            NaturalRecoveryHasBaseline = s.NaturalRecovery?.HasTurnBaseline ?? false,
        };

        // ステータス効果をコピー
        if (s.ActiveEffects != null)
        {
            for (int i = 0; i < s.ActiveEffects.Count; i++)
            {
                var e = s.ActiveEffects[i];
                if (e.IsDebuff)
                    su.Effects.Add(new SimEffect(e.debuffType, e.remainingTurns));
                else if (e.IsBuff)
                    su.Effects.Add(new SimEffect(e.buffType, e.remainingTurns));
            }
        }

        return su;
    }

    static SimUnit CaptureObservedUnit(Status actor,int id,Team simulationTeam,int round,AIBoardState board,bool simultaneous)
    {
        bool ownClock = actor.team == board.ActorTeam || !simultaneous;
        var result=CaptureUnit(actor,id,simulationTeam,round,board.ActorTeam == Team.Player,ownClock);
        if (actor.team == board.ActorTeam && actor.type == Type.Unit && actor.kind != Kind.Crystal) result.ArmyBonus = board.OwnArmyBonus;
        result.WildBossProtected=AIActionEvaluator.IsObservedWildBossProtected(board,actor);
        return result;
    }

    static Vector3Int[] CaptureVisionCells(Status observer)
    {
        if (observer.VisionCell == null) return null;
        var cells = new Vector3Int[observer.VisionCell.Count];
        int index = 0;
        foreach (var cell in observer.VisionCell) cells[index++] = new Vector3Int(cell.x, 0, cell.z);
        return cells;
    }

    static Status FindCrystalStatus(Transform parent)
    {
        if (parent == null) return null;
        foreach (Status s in parent.GetComponentsInChildren<Status>())
        {
            if (s.kind == Kind.Crystal && s.HP > 0) return s;
        }
        return null;
    }

    // ================================================================
    //  Clone — 完全な盤面コピー (探索のノード展開で使用)
    // ================================================================
    public SimBoardState Clone()
    {
        var copy = SimBoardPool.RentBoard();
        copy.RealActorTeam = RealActorTeam;
        CopyTimeModel(copy);
        copy.Simultaneous = Simultaneous; copy.FatigueMaximum = FatigueMaximum; copy.SummonAPMultiplier = SummonAPMultiplier;
        copy.EnemyAvailableSummons = EnemyAvailableSummons; copy.PlayerAvailableSummons = PlayerAvailableSummons;
        copy.EnemySummonDirection = EnemySummonDirection;
        copy.PlayerSummonDirection = PlayerSummonDirection;
        copy.RecruitmentDefinitions = RecruitmentDefinitions;
        copy.RecruitmentKinds = RecruitmentKinds;
        copy.Units = SimBoardPool.RentUnitList(Units.Count);
        for (int i = 0; i < Units.Count; i++)
            copy.Units.Add(Units[i].Clone());
        copy.EnemyAP = EnemyAP;
        copy.PlayerAP = PlayerAP;
        copy.ownArmyBonus = ownArmyBonus;
        copy.defeatSouls = defeatSouls; copy.soulCap = soulCap;
        copy.recruitmentDepth = recruitmentDepth;
        copy.standardSoulCost = standardSoulCost;
        copy.ownSouls = ownSouls; copy.possibleOpponentSouls = possibleOpponentSouls;
        copy.EnemySummons = EnemySummons; copy.PlayerSummons = PlayerSummons;
        copy.EnemyAPReset = EnemyAPReset;
        copy.PlayerAPReset = PlayerAPReset;
        copy.EnemyCrystalPos = EnemyCrystalPos;
        copy.PlayerCrystalPos = PlayerCrystalPos;
        // 辞書もプールから取得しコピー
        copy.EnemyBuildingCounts = SimBoardPool.RentDict();
        foreach (var kvp in EnemyBuildingCounts)
            copy.EnemyBuildingCounts[kvp.Key] = kvp.Value;
        copy.PlayerBuildingCounts = SimBoardPool.RentDict();
        foreach (var kvp in PlayerBuildingCounts)
            copy.PlayerBuildingCounts[kvp.Key] = kvp.Value;
        copy.Mountains = Mountains; copy.Water = Water;
        copy.MapTiles = MapTiles; // 共有参照 (変更しない)
        copy.PlayerCrystalCounterArea = PlayerCrystalCounterArea; copy.EnemyCrystalCounterArea = EnemyCrystalCounterArea;
        copy.TurnCount = TurnCount;
        copy.RebuildOccupied();
        return copy;
    }

    /// <summary>内部の占有セットHashSetをプールに返却</summary>
    public void ReturnOccupiedSet()
    {
        if (_occupiedCells != null)
        {
            SimBoardPool.ReturnHashSet(_occupiedCells);
            _occupiedCells = null;
        }
    }

    // ================================================================
    //  占有セル再構築
    // ================================================================
    public void RebuildOccupied()
    {
        if (_occupiedCells == null)
            _occupiedCells = SimBoardPool.RentHashSet();
        else
            _occupiedCells.Clear();

        _occupiedCells.Add(EnemyCrystalPos);
        _occupiedCells.Add(PlayerCrystalPos);
        for (int i = 0; i < Units.Count; i++)
        {
            if (Units[i].IsAlive && Units[i].Type == Type.Unit)
                _occupiedCells.Add(Units[i].Position);
        }
    }

    public bool IsOccupied(Vector3Int pos) => _occupiedCells.Contains(pos);

    // ================================================================
    //  ユニット検索
    // ================================================================
    public SimUnit GetUnit(int id)
    {
        for (int i = 0; i < Units.Count; i++)
            if (Units[i].Id == id) return Units[i];
        return null;
    }

    public List<SimUnit> GetAliveUnits(Team team)
    {
        var list = new List<SimUnit>();
        for (int i = 0; i < Units.Count; i++)
        {
            if (Units[i].IsAlive && Units[i].Team == team && Units[i].Type == Type.Unit)
                list.Add(Units[i]);
        }
        return list;
    }

    /// <summary>GCゼロ版: 呼び出し元が提供するリストに結果を書き込む</summary>
    public void GetAliveUnitsNonAlloc(Team team, List<SimUnit> result)
    {
        result.Clear();
        for (int i = 0; i < Units.Count; i++)
        {
            if (Units[i].IsAlive && Units[i].Team == team && Units[i].Type == Type.Unit)
                result.Add(Units[i]);
        }
    }

    public SimUnit GetCrystal(Team team)
    {
        for (int i = 0; i < Units.Count; i++)
        {
            if (Units[i].Kind == Kind.Crystal && Units[i].Team == team && Units[i].IsAlive)
                return Units[i];
        }
        return null;
    }

    public SimUnit GetKing(Team team)
    {
        for (int i = 0; i < Units.Count; i++)
        {
            if ((Units[i].Kind == Kind.King || Units[i].IsPrimaryCommander) && Units[i].Team == team && Units[i].IsAlive)
                return Units[i];
        }
        return null;
    }

    // ================================================================
    //  SimUnit作成ヘルパー (召喚用)
    // ================================================================
    SimUnit CreateSimUnitFromKind(Kind kind, Team team, Vector3Int pos, int id)
    {
        int hp = 10, atk = 5, def = 3;
        bool authored = TryGetRecruitment(kind, out var definition);
        if (authored)
        { hp = definition.HP; atk = definition.ATK; def = definition.DEF; }
        else if (UnitStaticData.Table.TryGetValue(kind, out var data))
        {
            hp = FixedUnitRules.BaseStat(kind, data.BaseHP);
            atk = FixedUnitRules.BaseStat(kind, data.BaseATK);
            def = FixedUnitRules.BaseStat(kind, data.BaseDEF);
        }

        int barrier = authored ? definition.Barrier : BarrierSystem.UsesBarrier(kind,Type.Unit) ? BarrierSystem.Initial(kind) : 0;
        return new SimUnit
        {
            Id = id,
            Team = team,
            Kind = kind,
            Type = Type.Unit,
            ArmyBonus = team == Team.Enemy ? ownArmyBonus : default,
            HP = hp,
            MaxHP = hp,
            ATK = atk,
            DEF = def,
            MaxBarrier = barrier,
            EngineerBarrierConfigured = authored && definition.EngineerBarrierConfigured,
            Barrier = barrier,
            BarrierRuleRevision = BarrierSystem.RecoveryRuleRevision,
            BarrierFullHPObserved = hp > 0,
            SimulationRound = TurnCount,
            Position = pos,
            Direction = team == Team.Enemy ? EnemySummonDirection : PlayerSummonDirection,
            IsBoss = false,
            AssignedSkillId = authored ? definition.SkillId : -1,
            SkillCooldown = 0,
            Fatigue = 0,
            ShieldTurns = 0,
            ShieldActivated = false,
            Passive = authored ? definition.Passive : PassiveSkill.None,
            AssassinPassive = authored && definition.AssassinPassive,
            ActionProfile = authored ? definition.ActionProfile : null,
            Timing = authored ? definition.Timing : RealtimeUnitTimings.Defaults(kind),
        };
    }

    // ================================================================
    //  ゲーム終了判定
    // ================================================================
    public bool IsTerminal()
    {
        // GetCrystal/GetKing intentionally return living actors; those helpers cannot prove death.
        // Only known simulated actors are checked. An unseen/missing opponent never implies victory.
        foreach (var unit in Units)
            if (unit != null && !unit.IsAlive && (unit.Team == Team.Enemy || unit.Team == Team.Player)
                && MatchObjectiveRules.IsDecisive(unit.Kind, unit.Team, unit.IsPrimaryCommander)) return true;
        return false;
    }

    // ================================================================
    //  ユーティリティ — GridHelper に委譲
    // ================================================================
    /// <summary>ワールド座標をXZ平面セル座標に変換（GridHelper.ToGridXZ のエイリアス）</summary>
    public static Vector3Int ToCell(Vector3 v) => GridHelper.ToGridXZ(v);

    public int GetAP(Team team) => Mathf.Max(0, (team == Team.Enemy ? EnemyAP - EnemyReservedAP : PlayerAP - PlayerReservedAP));

    public int NextUnitId()
    {
        int maxId = 0;
        for (int i = 0; i < Units.Count; i++)
            if (Units[i].Id >= maxId) maxId = Units[i].Id + 1;
        return maxId;
    }
}
