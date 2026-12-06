using System.Collections.Generic;
using UnityEngine;

// =====================================================================
//  AIActionExecutor — 行動実行の責務を担当
//  AICommander から分離: Move/Attack/Skill/Build/Summon/SubCrystal の実行
// =====================================================================
public class AIActionExecutor
{
    public Team ActorTeam { get; }
    readonly TurnGenerator _turnGen;
    readonly MoveGenerator _moveGen;
    readonly AttackGenerator _attackPoint;
    readonly BattleSystem _battleSystem;
    readonly APSystem _apSystem;
    readonly SkillSystem _skillSystem;
    readonly SubCrystalSystem _subCrystalSystem;
    BuildSystem _buildSystem;
    SummonSystem _summonSystem;

    // 外部から参照される学習・統計
    readonly AILearning _learning;
    int _totalKills;

    public int TotalKills { get => _totalKills; set => _totalKills = value; }
    public long CompletedNormalAttacks { get; private set; }
    public BuildSystem BuildSystem { get => _buildSystem; set => _buildSystem = value; }
    public SummonSystem SummonSystem { get => _summonSystem; set => _summonSystem = value; }
    /// <summary>Latest execution outcome. A blocked move reveals only its attempted cell, never its occupant.</summary>
    public string LastFailureReason { get; private set; }
    public Vector3 LastRequestedDestination { get; private set; }
    public bool LastMoveWasBlocked => LastFailureReason == "move_destination_occupied";

    bool Fail(string reason) { LastFailureReason = reason; return false; }

    public AIActionExecutor(
        TurnGenerator turnGen, MoveGenerator moveGen, AttackGenerator attackPoint,
        BattleSystem battleSystem, APSystem apSystem,
        SkillSystem skillSystem, SubCrystalSystem subCrystalSystem,
        BuildSystem buildSystem, SummonSystem summonSystem,
        AILearning learning, Team actorTeam = Team.Enemy)
    {
        if (actorTeam != Team.Player && actorTeam != Team.Enemy)
            throw new System.ArgumentOutOfRangeException(nameof(actorTeam), "AI supports player or enemy factions.");
        ActorTeam = actorTeam;
        _turnGen = turnGen;
        _moveGen = moveGen;
        _attackPoint = attackPoint;
        _battleSystem = battleSystem;
        _apSystem = apSystem;
        _skillSystem = skillSystem;
        _subCrystalSystem = subCrystalSystem;
        _buildSystem = buildSystem;
        _summonSystem = summonSystem;
        _learning = learning;
    }

    // ================================================================
    //  行動ディスパッチ
    // ================================================================
    public bool Execute(AIAction action, AIBoardState board)
    {
        LastFailureReason = null;
        LastRequestedDestination = action != null ? action.TargetPos : default;
        var simultaneous = _turnGen?.Simultaneous;
        if (simultaneous?.Enabled != true) return ExecuteCore(action, board);
        string reason;
        bool result = simultaneous.TryCommit(action?.Unit, () => {
            var vision = _turnGen.Systems.VisionGenerator;
            if (vision != null && _turnGen.Systems.CrystalSystem != null)
                vision.VisionPoint(_moveGen.mapcreate, _moveGen, _turnGen.Systems.CrystalSystem);
            board?.Refresh();
            return ExecuteCore(action, board);
        }, out reason);
        if (!result && LastFailureReason == null) LastFailureReason = reason;
        return result;
    }

    bool ExecuteCore(AIAction action, AIBoardState board)
    {
        LastFailureReason = null;
        LastRequestedDestination = action != null ? action.TargetPos : default;
        action?.ResetHousingExecutionAssessment();
        if (action == null) return Fail("action_missing");
        if (board == null) return Fail("board_missing");
        if (board.ActorTeam != ActorTeam) return Fail("actor_team_mismatch");
        if (_turnGen == null) return Fail("turn_generator_missing");
        if (_turnGen.IsGameOver) return Fail("game_over");
        if (board.Governor != null && !board.Governor.AllowExecution(action,board))
            return Fail("governor:" + (action.StrategicRejectReason ?? "rejected"));
        switch (action.ActionType)
        {
            case AIActionType.Move:
                return ExecuteMove(action, board);
            case AIActionType.Attack:
                return ExecuteAttack(action, board);
            case AIActionType.SkillUse:
                return ExecuteSkill(action, board);
            case AIActionType.Retreat:
            case AIActionType.Support:
            case AIActionType.Surround:
            case AIActionType.DefenseRepos:
                return ExecuteMove(action, board);
            case AIActionType.Build:
                return ExecuteBuild(action, board);
            case AIActionType.Upgrade:
                return ExecuteUpgrade(action, board);
            case AIActionType.Summon:
                return ExecuteSummon(action, board);
            case AIActionType.SubCrystal:
                return ExecuteSubCrystal(action, board);
            case AIActionType.Rotate:
                return ExecuteRotate(action, board);
            case AIActionType.Wait:
                return true;
            default:
                { if (DevelopmentLog.IsEnabled(AILogLevel.Verbose)) DevelopmentLog.Log($"[AIActionExecutor] 未知のアクション: {action.ActionType}"); }
                return Fail("unknown_action_type");
        }
    }

    // ================================================================
    //  移動実行
    // ================================================================
    bool ExecuteRotate(AIAction action, AIBoardState board)
    {
        var unit = action.Unit;
        if (!CanAct(unit) || unit.type != Type.Unit || unit.direction == action.TargetDirection
            || (action.TargetDirection != Direction.N && action.TargetDirection != Direction.S)
            || !board.RotatedUnits.Add(unit.GetInstanceID())) return false;
        unit.direction = action.TargetDirection;
        BoardActorAnimation.NotifyFacing(unit);
        var vision = _turnGen.Systems.VisionGenerator;
        if (vision != null && _turnGen.Systems.CrystalSystem != null)
        {
            vision.MarkVisionDirty();
            vision.VisionPoint(_moveGen.mapcreate, _moveGen, _turnGen.Systems.CrystalSystem);
        }
        board.Refresh();
        return true;
    }

    bool ExecuteMove(AIAction action, AIBoardState board)
    {
        var unit = action.Unit;
        var dest = action.TargetPos;
        if (!CanAct(unit)) return Fail("move_actor_cannot_act");
        if (StatusEffectSystem.IsMovementBlocked(unit)) return Fail("move_status_blocked");
        if (SpecialSkillRuntime.MovementBlocked(unit)) return Fail("move_special_blocked");
        if (!_moveGen.mapcreate.IsLegalMove(unit, unit.transform.position, dest)) return Fail("move_requested_destination_illegal");

        if (!_apSystem.CanAct(ActorTeam, APSystem.ActionType.Move, unit,
                unit.transform.position, dest))
            return Fail("move_ap_insufficient");

        Vector3 oldPos = unit.transform.position;
        Vector3 oldCell = _moveGen.Cell(oldPos);

        Vector3 actualDest = ResolveDestination(dest);
        _moveGen.UnitPointCore();
        if (_moveGen.IsOccupied(_moveGen.Cell(actualDest))) return Fail("move_destination_occupied");
        if (!_moveGen.mapcreate.HasTileAt(Mathf.RoundToInt(actualDest.x), Mathf.RoundToInt(actualDest.z)))
            return Fail("move_destination_tile_missing");
        if (!_moveGen.mapcreate.IsLegalMove(unit, oldPos, actualDest)) return Fail("move_resolved_destination_illegal");

        if (_moveGen.mapcreate.Environment.IsCaveMove(oldPos, actualDest))
        {
            if (!_moveGen.mapcreate.Environment.TryBeginCaveTransit(unit, actualDest, _turnGen.Context.Turn, _turnGen.Systems))
                return Fail("move_cave_transit_rejected");
            board.ConsumeMove(unit, actualDest);
            board.Refresh(); return true;
        }

        board.ConsumeMove(unit, actualDest);
        unit.transform.position = actualDest;
        _moveGen.MoveUpdate(oldCell, _moveGen.Cell(actualDest));

        unit.HasMovedThisTurn = true;
        SpecialSkillRuntime.OnMoved(unit, oldPos, actualDest, _turnGen.Systems);

        // A following action in this turn must see discoveries from this move.
        // Mark dirty because multiple actions may run in the same frame.
        var vision = _turnGen.Systems.VisionGenerator;
        var crystal = _turnGen.Systems.CrystalSystem;
        if (vision != null && crystal != null)
        {
            vision.MarkVisionDirty();
            vision.VisionPoint(_moveGen.mapcreate, _moveGen, crystal);
        }

        string moveType = GetMoveTypeName(action.ActionType);
        { if (DevelopmentLog.IsEnabled(AILogLevel.Verbose)) DevelopmentLog.Log($"[AIActionExecutor] {moveType}: {unit.kind} {oldCell}→{_moveGen.Cell(actualDest)}  残AP={board.EnemyAP}"); }

        // 学習記録
        if (_learning.IsActive && board.CanUsePlayerCrystalAsTarget())
        {
            float distBefore = Vector3.Distance(oldPos, board.PlayerCrystalPos);
            float distAfter = Vector3.Distance(actualDest, board.PlayerCrystalPos);
            if (distAfter < distBefore)
                _learning.RecordRouteResult(actualDest, true);
        }

        return true;
    }

    /// <summary>SetPosからY座標を含む正確な位置を解決する</summary>
    Vector3 ResolveDestination(Vector3 dest)
    {
        var grid = GridHelper.ToGridXZ(dest);
        if (_moveGen.mapcreate != null && _moveGen.mapcreate.TryGetHeight(grid.x, grid.z, out float y))
        {
            return new Vector3(grid.x, y, grid.z);
        }
        return dest;
    }

    // ================================================================
    //  攻撃実行
    // ================================================================
    bool ExecuteAttack(AIAction action, AIBoardState board)
    {
        var unit = action.Unit;
        var target = action.TargetUnit;

        if (!CanAct(unit) || SpecialSkillRuntime.AttackBlocked(unit) || target == null || !target.IsAlive || !target.gameObject.activeInHierarchy
            || !SpecialSkillRuntime.CanNormalAttackTarget(unit, target)) return false;
        bool lockedAttack = SpecialSkillRuntime.TryGetSniperTarget(unit, out var lockedTarget);
        if (AISpecialSkillKnowledge.SniperRestrictsTargets(unit) && (!lockedAttack || lockedTarget != target)) return false;
        var vision = _turnGen.Systems.VisionGenerator;
        if (!lockedAttack && target.team != ActorTeam
            && (vision == null || !vision.IsActorVisibleTo(ActorTeam, target))) return false;
        if (!lockedAttack && (!AttackPatterns.CanAttack(unit, unit.direction,
            target.transform.position.x-unit.transform.position.x, target.transform.position.z-unit.transform.position.z)
            || !_moveGen.mapcreate.CanAttackAcrossTerrain(unit, target.transform.position))) return false;
        if (!_apSystem.CanAct(ActorTeam, APSystem.ActionType.Attack, unit)) return false;

        if(_turnGen.Simultaneous?.CombatV03 == true)
        {
            bool started=_turnGen.Simultaneous.TryStartAttackDetailed(unit,target,out var rejected,(success,loss)=> {
                if(success) CompletedNormalAttacks++;
                if(!success || target == null) return;
                if(target.team != ActorTeam && _turnGen.Systems.VisionGenerator?.IsActorVisibleTo(ActorTeam,target) != true) return;
                bool killed=!target.IsAlive && target.team != ActorTeam;
                if(killed) _totalKills++;
                RecordAttackLearning(unit,target,(int)System.Math.Min(int.MaxValue,(long)target.HP+loss),target.HP,killed,loss);
            });
            if(!started) return Fail(rejected ?? "attack_command_rejected");
            return true;
        }

        int hpBefore = target.HP;
        int expectedHpLoss = AIActionEvaluator.EstimateEffectiveSpecialDamage(unit, target, board, out var expectedVictim);
        if (expectedVictim != target) expectedHpLoss = 0;
        board.ConsumeAttack(unit);
        if (!_battleSystem.ProcessDamage(_turnGen, unit, target)) return Fail("attack_revalidation_failed");

        int hpAfter = target.HP;
        bool killed = hpAfter <= 0 && target.team != ActorTeam;

        if (killed)
        {
            _totalKills++;
            { if (DevelopmentLog.IsEnabled(AILogLevel.Verbose)) DevelopmentLog.Log($"[AIActionExecutor] ★撃破! {unit.kind}→{target.kind}  DMG={hpBefore - hpAfter}"); }
        }
        else
        {
            { if (DevelopmentLog.IsEnabled(AILogLevel.Verbose)) DevelopmentLog.Log($"[AIActionExecutor] 攻撃: {unit.kind}→{target.kind}  DMG={hpBefore - hpAfter}  残HP={hpAfter}"); }
        }

        RecordAttackLearning(unit, target, hpBefore, hpAfter, killed, expectedHpLoss);
        return true;
    }

    void RecordAttackLearning(Status unit, Status target, int hpBefore, int hpAfter, bool killed, int expectedDmg)
    {
        if (!_learning.IsActive || target == null || target.team == ActorTeam) return;

        if (killed)
        {
            Vector3 diff = unit.transform.position - target.transform.position;
            if (Mathf.Abs(diff.x) > Mathf.Abs(diff.z))
                _learning.RecordFlankSuccess(target.transform.position);
        }
        else
        {
            int dmgDealt = hpBefore - hpAfter;
            if (dmgDealt < expectedDmg * 0.5f)
                _learning.RecordFrontalFailure(target.transform.position);
        }
    }

    // ================================================================
    //  スキル実行
    // ================================================================
    bool ExecuteSkill(AIAction action, AIBoardState board)
    {
        if (action.SpecialCommand != null)
        {
            if (!CanAct(action.Unit) || action.SpecialCommand.Caster != action.Unit) return false;
            bool used = SpecialSkillRuntime.TryExecute(action.SpecialCommand, _turnGen.Systems, out _);
            CombatRuleTelemetry.Record(used ? "ai_skill_candidate" : "ai_skill_reject", action.Unit,
                action.TargetUnit, used ? "executed" : "execution_revalidation", candidateValue: action.Score, chosen: used);
            if (used) board.Refresh();
            return used;
        }
        var unit = action.Unit;
        var skill = action.Skill;
        if (!CanAct(unit) || !AttackPatterns.CanUseSkills(unit) || skill == null || SummonTurnRules.SkillBlocked(unit, skill)
            || _skillSystem == null || unit.SkillCooldown > 0
            || StatusEffectSystem.HasDebuff(unit, StatusEffectType.Seal)) return false;
        if (!SkillData.Table.TryGetValue(unit.AssignedSkillId, out var assigned) || assigned != skill) return false;
        if (!_apSystem.CanUseSkill(ActorTeam, board.CalcSkillCost(unit, skill))) return false;
        if (action.TargetUnit != null && (!action.TargetUnit.IsAlive || !action.TargetUnit.gameObject.activeInHierarchy)) return false;
        if (!CanUseSkillTarget(action, unit, skill)) return false;
        if (action.TargetUnit != null && action.TargetUnit != unit
            && (skill.Target == SkillTarget.AllySingle || skill.Target == SkillTarget.EnemySingle
                || skill.Target == SkillTarget.EnemyOrBuilding || skill.Target == SkillTarget.LowHPEnemy || skill.Target == SkillTarget.FlyingEnemy)
            && (!board.GetSkillTargets(unit, skill).Contains(action.TargetUnit)
                || !_moveGen.mapcreate.CanAttackAcrossTerrain(unit, action.TargetUnit.transform.position))) return false;

        bool success = ExecuteSkillByTarget(action, board, unit, skill);

        if (success)
        {
            int cooldown = GetSkillCooldown(skill);
            unit.SkillCooldown = cooldown; if(_turnGen.Simultaneous?.RealtimeV06==true) SpecialSkillRuntime.MarkLegacySkillConsumed(unit,cooldown);
            { if (DevelopmentLog.IsEnabled(AILogLevel.Verbose)) DevelopmentLog.Log($"[AIActionExecutor] スキルクールダウン設定: {unit.kind} '{skill.Name}' → {cooldown}ターン"); }
        }

        return success;
    }

    bool CanUseSkillTarget(AIAction action, Status unit, SkillData skill)
    {
        if (skill.Target == SkillTarget.Self || skill.Target == SkillTarget.SelfArea) return true;
        var target = action.TargetUnit;
        if (target == null) return false;
        if (skill.Target == SkillTarget.AllySingle)
            return target.team == ActorTeam && target != unit
                && Vector3.Distance(unit.transform.position, target.transform.position) <= 4f;
        var vision = _turnGen.Systems.VisionGenerator;
        return NeutralFactionSystem.AreHostile(unit, target)
            && vision != null && vision.IsActorVisibleTo(ActorTeam, target);
    }

    bool ExecuteSkillByTarget(AIAction action, AIBoardState board, Status unit, SkillData skill)
    {
        switch (skill.Target)
        {
            case SkillTarget.Self:
                board.ConsumeSkill(unit, skill.APCost);
                _skillSystem.ExecuteSkill(unit, unit, skill);
                { if (DevelopmentLog.IsEnabled(AILogLevel.Verbose)) DevelopmentLog.Log($"[AIActionExecutor] スキル(自己): {unit.kind} '{skill.Name}'  残AP={board.EnemyAP}"); }
                return true;

            case SkillTarget.SelfArea:
                board.ConsumeSkill(unit, skill.APCost);
                if (skill.Multiplier > 0)
                {
                    var enemies = board.GetEnemiesInSkillArea(unit, skill, unit.transform.position);
                    _skillSystem.ExecuteAreaSkill(unit, skill, enemies);
                    { if (DevelopmentLog.IsEnabled(AILogLevel.Verbose)) DevelopmentLog.Log($"[AIActionExecutor] スキル(自己範囲攻撃): {unit.kind} '{skill.Name}' 対象{enemies.Count}体  残AP={board.EnemyAP}"); }
                }
                else
                {
                    var allies = board.GetAlliesInSkillArea(unit, skill, unit.transform.position);
                    _skillSystem.ExecuteAreaSupportSkill(unit, skill, allies);
                    { if (DevelopmentLog.IsEnabled(AILogLevel.Verbose)) DevelopmentLog.Log($"[AIActionExecutor] スキル(自己範囲支援): {unit.kind} '{skill.Name}' 対象{allies.Count}体  残AP={board.EnemyAP}"); }
                }
                return true;

            case SkillTarget.AllySingle:
                if (action.TargetUnit == null) return false;
                board.ConsumeSkill(unit, skill.APCost);
                _skillSystem.ExecuteSkill(unit, action.TargetUnit, skill);
                { if (DevelopmentLog.IsEnabled(AILogLevel.Verbose)) DevelopmentLog.Log($"[AIActionExecutor] スキル(味方): {unit.kind}→{action.TargetUnit.kind} '{skill.Name}'  残AP={board.EnemyAP}"); }
                return true;

            case SkillTarget.EnemySingle:
            case SkillTarget.EnemyOrBuilding:
            case SkillTarget.LowHPEnemy:
            case SkillTarget.FlyingEnemy:
                return ExecuteEnemyTargetSkill(action, board, unit, skill);

            case SkillTarget.DesignatedTile:
            case SkillTarget.AdjacentCenter:
            case SkillTarget.DirectionLine:
            case SkillTarget.DesignatedRow:
                return ExecuteAreaTargetSkill(action, board, unit, skill);

            default:
                return false;
        }
    }

    bool ExecuteEnemyTargetSkill(AIAction action, AIBoardState board, Status unit, SkillData skill)
    {
        if (action.TargetUnit == null) return false;

        board.ConsumeSkill(unit, skill.APCost);
        int hpBefore = action.TargetUnit.HP;
        _skillSystem.ExecuteSkill(unit, action.TargetUnit, skill);
        int hpAfter = action.TargetUnit.HP;
        bool killed = hpAfter <= 0;

        if (killed)
        {
            _totalKills++;
            { if (DevelopmentLog.IsEnabled(AILogLevel.Verbose)) DevelopmentLog.Log($"[AIActionExecutor] ★スキル撃破! {unit.kind}→{action.TargetUnit.kind} '{skill.Name}' DMG={hpBefore - hpAfter}"); }
        }
        else
        {
            { if (DevelopmentLog.IsEnabled(AILogLevel.Verbose)) DevelopmentLog.Log($"[AIActionExecutor] スキル攻撃: {unit.kind}→{action.TargetUnit.kind} '{skill.Name}' DMG={hpBefore - hpAfter} 残HP={hpAfter}  残AP={board.EnemyAP}"); }
        }
        return true;
    }

    bool ExecuteAreaTargetSkill(AIAction action, AIBoardState board, Status unit, SkillData skill)
    {
        var enemies = board.GetEnemiesInSkillArea(unit, skill, action.TargetPos);
        if (enemies.Count == 0) return false;

        board.ConsumeSkill(unit, skill.APCost);
        _skillSystem.ExecuteAreaSkill(unit, skill, enemies);
        { if (DevelopmentLog.IsEnabled(AILogLevel.Verbose)) DevelopmentLog.Log($"[AIActionExecutor] スキル(範囲): {unit.kind} '{skill.Name}' @{action.TargetPos} 対象{enemies.Count}体  残AP={board.EnemyAP}"); }
        return true;
    }

    // ================================================================
    //  建築実行
    // ================================================================
    public bool ExecuteUpgrade(AIAction action, AIBoardState board)
    {
        action?.ResetHousingExecutionAssessment();
        if (action == null || action.ActionType != AIActionType.Upgrade || board == null || board.ActorTeam != ActorTeam || _buildSystem == null
            || _turnGen == null || _turnGen.IsGameOver) return false;
        var building = action.Unit;
        if (building == null || !building.IsAlive || building.team != ActorTeam
            || (building.type != Type.Building && building.type != Type.Wall)) return false;
        action.Facility = building.facilityKind;
        action.FacilityDefinition = building.AuthoredFacility;
        action.TargetPos = building.transform.position;
        action.APCost = FacilityData.GetLevel(building, Mathf.Max(1, building.Level) + 1).UpgradeAP;
        if (board.Governor != null && !board.Governor.AllowExecution(action, board)) return false;
        action.CaptureHousingExecutionAssessment(board);
        if (!_buildSystem.TryUpgrade(building)) return false;
        board.Refresh();
        board.Governor?.Evaluate(board);
        return true;
    }

    public bool ExecuteBuild(AIAction action, AIBoardState board)
    {
        action?.ResetHousingExecutionAssessment();
        if (action == null || board == null || board.ActorTeam != ActorTeam || _turnGen == null || _turnGen.IsGameOver) return false;
        if (_buildSystem == null)
        {
            Debug.LogWarning("[AIActionExecutor] ExecuteBuild: _buildSystem==null!");
            return false;
        }

        if (board.Governor != null && !board.Governor.AllowExecution(action, board)) return false;
        action.CaptureHousingExecutionAssessment(board);
        var pos = AIBoardState.ToCell(action.TargetPos);
        { if (DevelopmentLog.IsEnabled(AILogLevel.Verbose)) DevelopmentLog.Log($"[AIActionExecutor] ExecuteBuild: {action.Facility} @({pos.x},{pos.y},{pos.z}) AP={_apSystem.GetAP(ActorTeam)}"); }

        bool engineerBuild = AIConstructionEconomy.IsEngineer(action);
        if (action.Unit != null && !engineerBuild) return Fail("build_actor_not_engineer");
        if (engineerBuild && (!CanAct(action.Unit) || action.Unit.team != ActorTeam)) return Fail("engineer_cannot_act");
        bool success = engineerBuild
            ? action.FacilityDefinition != null ? _buildSystem.TryEngineerPlace(action.Unit, pos, action.FacilityDefinition)
                : _buildSystem.TryEngineerPlace(action.Unit, pos, action.Facility)
            : action.FacilityDefinition != null ? _buildSystem.TryPlaceDefinition(pos, action.FacilityDefinition, ActorTeam)
                : _buildSystem.AIPlaceBuilding(pos, action.Facility, ActorTeam);
        if (success)
        {
            board.Refresh();
            board.Governor?.Evaluate(board);
            { if (DevelopmentLog.IsEnabled(AILogLevel.Verbose)) DevelopmentLog.Log($"[AIActionExecutor] ★建築成功: {action.Facility} @({pos.x},{pos.y},{pos.z})  残AP={board.EnemyAP}"); }
        }
        else
        {
            Debug.LogWarning($"[AIActionExecutor] ✗建築失敗: {action.Facility} @({pos.x},{pos.y},{pos.z})");
        }
        return success;
    }

    // ================================================================
    //  召喚実行
    // ================================================================
    public bool ExecuteSummon(AIAction action, AIBoardState board)
    {
        if (action == null || board == null || board.ActorTeam != ActorTeam || _turnGen == null || _turnGen.IsGameOver) return false;
        if (_summonSystem == null) return false;
        if(board.Governor != null && !board.Governor.AllowExecution(action,board))return false;

        var pos = AIBoardState.ToCell(action.TargetPos);
        bool success = action.SummonDefinition != null ? _summonSystem.AISummonUnit(pos,action.SummonDefinition,ActorTeam)
            : _summonSystem.AISummonUnit(pos, action.SummonKind, ActorTeam);
        if (success)
        {
            board.Refresh();
            board.Governor?.Evaluate(board);
            { if (DevelopmentLog.IsEnabled(AILogLevel.Verbose)) DevelopmentLog.Log($"[AIActionExecutor] 召喚: {action.SummonKind} @({pos.x},{pos.y},{pos.z})  残AP={board.EnemyAP}"); }
        }
        return success;
    }

    // ================================================================
    //  サブクリスタル展開実行
    // ================================================================
    bool ExecuteSubCrystal(AIAction action, AIBoardState board)
    {
        if (board.ExpansionCommitted) return false;
        if (_subCrystalSystem == null || _buildSystem == null) return false;

        var pos = AIBoardState.ToCell(action.TargetPos);
        if (!_subCrystalSystem.CanPlaceSubCrystal(pos, ActorTeam))
            return false;

        bool success = _buildSystem.AIPlaceBuilding(pos, FacilityKind.SubCrystal, ActorTeam);
        if (success)
        {
            board.ExpansionCommitted = true;
            board.RefreshAP();
            { if (DevelopmentLog.IsEnabled(AILogLevel.Verbose)) DevelopmentLog.Log($"[AIOutpost] {board.Outposts.Describe(action.TargetPos)} score={board.Outposts.Score(action.TargetPos):F1}"); }
            { if (DevelopmentLog.IsEnabled(AILogLevel.Verbose)) DevelopmentLog.Log($"[AIActionExecutor] サブクリ展開: @({pos.x},{pos.y},{pos.z})  残AP={board.EnemyAP}"); }
        }
        return success;
    }

    // ================================================================
    //  ヘルパー
    // ================================================================
    bool CanAct(Status unit) => unit != null && unit.IsAlive && unit.gameObject.activeInHierarchy
        && unit.team == ActorTeam && !StatusEffectSystem.IsStunned(unit);

    public static int GetSkillCooldown(SkillData skill)
    {
        switch (skill.Rarity)
        {
            case SkillRarity.Normal:    return 1;
            case SkillRarity.Rare:      return 2;
            case SkillRarity.SuperRare: return 3;
            case SkillRarity.Legendary: return 4;
            default: return 2;
        }
    }

    static string GetMoveTypeName(AIActionType type)
    {
        switch (type)
        {
            case AIActionType.Retreat:      return "撤退";
            case AIActionType.Support:      return "援護";
            case AIActionType.Surround:     return "包囲";
            case AIActionType.DefenseRepos: return "防衛再配置";
            default:                        return "移動";
        }
    }
}
