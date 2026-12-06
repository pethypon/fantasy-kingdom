using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Serialization;

public class UnitClick : MonoBehaviour
{
    [SerializeField] private PlayerMove playermove;
    [FormerlySerializedAs("turngenerater")]
    [SerializeField] private TurnGenerator turnGenerator;
    [SerializeField] private PlayerAttack playerattack;
    [SerializeField] private BattleSystem battlesystem;
    [FormerlySerializedAs("attackpoint")]
    [SerializeField] private AttackGenerator attackGenerator;
    [FormerlySerializedAs("ATKC")]
    public Status AttackTarget;

    public RaycastHit attackhit;
    private const float RayDistance = GameConstants.DefaultRayDistance;
    private readonly List<Status> skillActors = new List<Status>();
    private readonly UnitSelectionPicker selectionPicker = new UnitSelectionPicker();
    private bool CanPick(Status candidate) => UnitSelectionPicker.IsVisibleActor(candidate, turnGenerator.Systems.VisionGenerator)
        && !(candidate.team == Team.Player && candidate.type == Type.Unit && StatusEffectSystem.IsStunned(candidate));

    public void UC(PlayerMove playermove, TurnGenerator turnGenerator, AttackGenerator attackGenerator)
    {
        this.playermove = playermove;
        this.turnGenerator = turnGenerator;
        this.attackGenerator = attackGenerator;
        SimultaneousSelectionGroups.Ensure(this,turnGenerator);
    }

    // ---- 左クリック：プレイヤーユニットまたは建築物選択 ----
    public void Click1()
    {
        if (playermove != null && playermove.BuildMode) return;
        if (!TryGetMouseRay(out Ray ray)) return;
        if (!selectionPicker.Pick(ray, Mouse.current.position.ReadValue(), UnitPanelUI.SelectedStatus, CanPick, out var candidate, out var hit)) return;
        SelectCandidate(candidate, hit);
    }

    private void SelectCandidate(Status candidate, RaycastHit hit)
    {
        if (candidate == null || !candidate.IsAlive) return;
        if (candidate.team == Team.Player && !CanSelectPlayer(candidate)) return;
        if (SimultaneousSelectionGroups.TryAddClick(this,candidate)) return;
        SimultaneousSelectionGroups.NotePrimary(this,candidate);
        turnGenerator.Systems.MoveGenerator.MoveReset();
        playermove.MenuSwitch = false;
        turnGenerator.Context.SelectUnit = null;
        playermove.LastHit = hit;
        playermove.SelectedUnit = candidate;
        playermove.SelectedUnitPosition = playermove.SelectedUnit.transform.position;

        // 敵ユニット/建築物をクリック → 情報パネルのみ表示（操作不可）
        if (playermove.SelectedUnit.team != Team.Player)
        {
            if (IsVisibleHostile(playermove.SelectedUnit) && turnGenerator.Systems.UnitPanelUI != null)
                turnGenerator.Systems.UnitPanelUI.Show(playermove.SelectedUnit);
            playermove.SelectedUnit = null; // 選択状態にはしない
            return;
        }

        // 建築物・壁クリック（移動ポイントは生成しない）
        if (playermove.SelectedUnit.type == Type.Building || playermove.SelectedUnit.type == Type.Wall)
        {
            turnGenerator.Context.SelectUnit = playermove.SelectedUnit;
            if (turnGenerator.Systems.UnitPanelUI != null)
                turnGenerator.Systems.UnitPanelUI.Show(playermove.SelectedUnit);
            Debug.Log("<color=#00ff00ff>[Controller]</color> 建築物選択");
            return;
        }

        if (playermove.SelectedUnit.type != Type.Unit) return;

        turnGenerator.Systems.MoveGenerator.MoveCore(playermove.SelectedUnit, playermove.SelectedUnitPosition);
        turnGenerator.Context.SelectUnit = playermove.SelectedUnit;
        turnGenerator.Context.OldCell = turnGenerator.Context.SelectUnit.transform.position;
        playermove.MenuSwitch = true;

        if (turnGenerator.Systems.UnitPanelUI != null)
            turnGenerator.Systems.UnitPanelUI.Show(playermove.SelectedUnit);

        // ユニット選択成功
    }

    // ---- 左クリック（移動確定 or 再選択） ----
    internal void SelectFromGroup(Status actor) => SelectCandidate(actor,default);

    public void Click2()
    {
        if (playermove != null && playermove.BuildMode) return;
        // Click2処理
        if (!TryGetMouseRay(out Ray ray)) return;

        // A repeated click over overlapping actors changes selection, even if the
        // current actor's move markers also intersect that ray.
        if (selectionPicker.Pick(ray, Mouse.current.position.ReadValue(), UnitPanelUI.SelectedStatus, CanPick,
            out var next, out var nextHit, true))
        {
            SelectCandidate(next, nextHit);
            return;
        }

        // Use the same visible-marker hit test as the AP preview.
        if (turnGenerator.Systems.MoveGenerator.TryGetMoveDestination(ray, out RaycastHit hit, out var destination))
        {
            playermove.LastHit = hit;
            // MovePointレイヤーにヒット
            HandleMovePointClick(destination);
            selectionPicker.Reset();
            return;
        }

        // MovePoint に当たらなかった場合、全レイヤーでユニット再選択を試みる
        if (selectionPicker.Pick(ray, Mouse.current.position.ReadValue(), UnitPanelUI.SelectedStatus, CanPick, out var candidate, out hit))
            SelectCandidate(candidate, hit);
    }

    // ---- 攻撃クリック ----
    public void AttackClick(
        BattleSystem battlesystem,
        PlayerAttack playerattack,
        AttackGenerator attackGenerator,
        PlayerMove playermove)
    {
        this.playermove = playermove;
        this.battlesystem = battlesystem;
        this.playerattack = playerattack;
        this.attackGenerator = attackGenerator;

        if (!TryGetMouseRay(out Ray ray)) return;
        if (!Physics.Raycast(ray, out attackhit, RayDistance)) return;
        if (attackGenerator.AttackP == null) return;

        // スキルモード判定
        bool isSkillMode = playerattack.attackmode == PlayerMove.AttackMode.Skill
            && playermove.SelectedUnit != null
            && playermove.SelectedUnit.AssignedSkillId >= 0
            && SkillData.Table.ContainsKey(playermove.SelectedUnit.AssignedSkillId)
            && turnGenerator.Systems.SkillSystem != null;

        if (isSkillMode)
        {
            HandleSkillClick(attackhit);
        }
        else
        {
            HandleNormalAttackClick(attackhit);
        }
    }

    // ---- 通常攻撃クリック処理 ----
    private bool IsVisibleHostile(Status target) => target != null && target.IsAlive
        && target.team != Team.Player && target.team != Team.None
        && turnGenerator.Systems.VisionGenerator != null
        && turnGenerator.Systems.VisionGenerator.IsActorVisibleTo(Team.Player, target);

    private void HandleNormalAttackClick(RaycastHit hit)
    {
        AttackTarget = hit.transform.GetComponentInParent<Status>();
        TryPlayerNormalAttack(AttackTarget);
    }

    public bool TryPlayerNormalAttack(Status target)
    {
        var actor = playermove?.SelectedUnit;
        if (turnGenerator == null || actor == null || actor.team != Team.Player || turnGenerator.DeveloperPlayerAIEnabled) return false;
        var simultaneous = turnGenerator.Simultaneous;
        if (simultaneous?.Enabled == true)
        {
            if(simultaneous.CombatV03)
            {
                bool started=simultaneous.TryStartAttack(actor,target,out var why);
                if(!started && why != null) ToastMessageUI.Show(why,ToastMessageUI.MessageType.Warning);
                if(started && playerattack != null) playerattack.AttackSuccess=true;
                return started;
            }
            bool success = simultaneous.TryCommit(actor, () => CommitPlayerNormalAttack(actor, target), out var reason);
            if (!success && reason != null) ToastMessageUI.Show(reason, ToastMessageUI.MessageType.Warning);
            return success;
        }
        return CommitPlayerNormalAttack(actor, target);
    }

    bool CommitPlayerNormalAttack(Status actor, Status target)
    {
        if (actor == null || !actor.IsAlive || target == null || !target.IsAlive || !CanTargetNormalAttack(target)) return false;
        var systems = turnGenerator.Systems;
        if (!systems.APSystem.CanAct(Team.Player, APSystem.ActionType.Attack, actor))
        { ToastMessageUI.Show("AP不足：攻撃できません", ToastMessageUI.MessageType.Warning); return false; }
        int hpBefore = target.HP;
        int apBefore = systems.APSystem.GetAP(Team.Player), fatigueBefore = actor.Fatigue;
        var specialBefore = SpecialSkillRuntime.CopyState(actor.Special);
        systems.APSystem.Consume(Team.Player, APSystem.ActionType.Attack, actor);
        if (!systems.BattleSystem.ProcessDamage(turnGenerator, actor, target))
        {
            // The formal battle gate can reject a stale crossbow/sniper reservation.
            // No other command runs inside this synchronous commit.
            systems.FactionState.SetAP(Team.Player, apBefore); actor.Fatigue = fatigueBefore; actor.Special = specialBefore;
            return false;
        }
        playermove.MenuSwitch = false;
        ActionLogUI.LogAttack(KindNameJP.Get(actor), KindNameJP.Get(target), hpBefore - target.HP, target.HP <= 0);
        if (playerattack != null) playerattack.AttackSuccess = true;
        return true;
    }

    // ---- スキル攻撃クリック処理 ----
    private void HandleSkillClick(RaycastHit hit)
    {
        var simultaneous = turnGenerator.Simultaneous;
        if (simultaneous?.Enabled == true)
        {
            if (!simultaneous.TryCommit(playermove.SelectedUnit, () => CommitLegacySkillClick(hit), out var reason) && reason != null)
                ToastMessageUI.Show(reason, ToastMessageUI.MessageType.Warning);
        }
        else CommitLegacySkillClick(hit);
    }

    private bool CommitLegacySkillClick(RaycastHit hit)
    {
        var actor = playermove?.SelectedUnit;
        if (actor == null || !actor.IsAlive || actor.team != Team.Player || !AttackPatterns.CanUseSkills(actor)
            || StatusEffectSystem.IsStunned(actor) || StatusEffectSystem.HasDebuff(actor, StatusEffectType.Seal)) return false;
        if (!SkillData.Table.TryGetValue(actor.AssignedSkillId, out var skill)) return false;
        if (turnGenerator.Simultaneous?.Enabled == true && actor.SkillCooldown > 0) return false;
        if (SpecialSkillRuntime.AttackBlocked(actor)) return false;
        attackGenerator.SkillAttackPData(actor, actor.transform.position);
        if (SummonTurnRules.SkillBlocked(playermove.SelectedUnit, skill))
        { ToastMessageUI.Show(SummonTurnRules.AttackReasonFor(playermove.SelectedUnit), ToastMessageUI.MessageType.Warning); return false; }

        // APチェック
        if (!turnGenerator.Systems.APSystem.CanUseSkill(Team.Player, skill.APCost))
        {
            ToastMessageUI.Show("AP不足：スキルを使用できません", ToastMessageUI.MessageType.Warning);
            return false;
        }

        // クリック対象の Status を取得
        Status clickTarget = hit.transform.GetComponentInParent<Status>();
        if (clickTarget != null && (!clickTarget.IsAlive || clickTarget != actor
            && !turnGenerator.Systems.MapCreate.CanAttackAcrossTerrain(actor,clickTarget.transform.position))) return false;
        // A model's collider may be offset from the actor's board cell.
        Vector3 clickPos = clickTarget != null ? clickTarget.transform.position : hit.transform.position;

        // 攻撃ポイント範囲内チェック
        bool isInRange = IsInAttackRangeRounded(attackGenerator.AttackP, clickPos);
        if (!isInRange) return false;

        switch (skill.Target)
        {
            case SkillTarget.EnemySingle:
                if (clickTarget == null || !IsVisibleHostile(clickTarget) || clickTarget.type != Type.Unit) return false;
                AttackTarget = clickTarget;
                turnGenerator.Systems.SkillSystem.ExecuteSkill(playermove.SelectedUnit, AttackTarget, skill);
                break;

            case SkillTarget.EnemyOrBuilding:
                if (clickTarget == null) return false;
                if (!IsVisibleHostile(clickTarget)) return false;
                if (clickTarget.type != Type.Unit && clickTarget.type != Type.Building) return false;
                AttackTarget = clickTarget;
                turnGenerator.Systems.SkillSystem.ExecuteSkill(playermove.SelectedUnit, AttackTarget, skill);
                break;

            case SkillTarget.AllySingle:
                if (clickTarget == null || !clickTarget.IsAlive || clickTarget.team != Team.Player || clickTarget.type != Type.Unit) return false;
                AttackTarget = clickTarget;
                turnGenerator.Systems.SkillSystem.ExecuteSkill(playermove.SelectedUnit, AttackTarget, skill);
                break;

            case SkillTarget.LowHPEnemy:
                if (clickTarget == null || !IsVisibleHostile(clickTarget) || clickTarget.type != Type.Unit) return false;
                if (clickTarget.MaxHP <= 0 || (float)clickTarget.HP / clickTarget.MaxHP > 0.5f)
                {
                    ToastMessageUI.Show("HP50%以下の敵のみ対象です", ToastMessageUI.MessageType.Warning);
                    return false;
                }
                AttackTarget = clickTarget;
                turnGenerator.Systems.SkillSystem.ExecuteSkill(playermove.SelectedUnit, AttackTarget, skill);
                break;

            case SkillTarget.FlyingEnemy:
                if (clickTarget == null || !IsVisibleHostile(clickTarget) || clickTarget.type != Type.Unit) return false;
                AttackTarget = clickTarget;
                turnGenerator.Systems.SkillSystem.ExecuteSkill(playermove.SelectedUnit, AttackTarget, skill);
                break;

            case SkillTarget.DesignatedTile:
            case SkillTarget.AdjacentCenter:
                // クリック位置を中心に範囲内の敵を収集して範囲攻撃
                {
                    Vector3Int center = GridHelper.ToGridXZ(clickPos);
                    List<Status> targets = FindEnemiesInSkillArea(skill, center, playermove.SelectedUnit.direction);
                    turnGenerator.Systems.SkillSystem.ExecuteAreaSkill(playermove.SelectedUnit, skill, targets);
                }
                break;

            case SkillTarget.DirectionLine:
            case SkillTarget.DesignatedRow:
                // ライン攻撃: 攻撃者の位置を基準にライン上の敵を収集
                {
                    Vector3Int lineOrigin = GridHelper.ToGridXZ(playermove.SelectedUnitPosition);
                    List<Status> targets = FindEnemiesInSkillArea(skill, lineOrigin, playermove.SelectedUnit.direction);
                    turnGenerator.Systems.SkillSystem.ExecuteAreaSkill(playermove.SelectedUnit, skill, targets);
                }
                break;

            default:
                if (clickTarget == null || !IsVisibleHostile(clickTarget)) return false;
                AttackTarget = clickTarget;
                turnGenerator.Systems.SkillSystem.ExecuteSkill(playermove.SelectedUnit, AttackTarget, skill);
                break;
        }

        playermove.MenuSwitch = false;
        turnGenerator.Systems.APSystem.ConsumeSkill(Team.Player, skill.APCost, playermove.SelectedUnit);
        playerattack.AttackSuccess = true;
        if (turnGenerator.Simultaneous?.Enabled == true) { actor.SkillCooldown = AIActionExecutor.GetSkillCooldown(skill); if(turnGenerator.Simultaneous.RealtimeV06) SpecialSkillRuntime.MarkLegacySkillConsumed(actor,actor.SkillCooldown); }

        // ---- ML観測: プレイヤーのスキル使用をMLシステムに記録 ----
        if (turnGenerator.Systems.AICommander != null)
        {
            turnGenerator.Systems.AICommander.MLIntegration?.ObservePlayerSkill(
                playermove.SelectedUnit, turnGenerator.Context.Turn);
        }
        return true;
    }

    /// <summary>
    /// 指定スキルの範囲内にいる敵ユニット/建物を収集する。
    /// エリア攻撃・ライン攻撃で共用（重複排除済み）。
    /// </summary>
    private List<Status> FindEnemiesInSkillArea(SkillData skill, Vector3Int origin, Direction dir)
    {
        var positions = SkillSystem.GetAreaPositions(skill.Area, origin, dir);
        positions = SkillSystem.FilterLineSkillBlocked(positions, skill.Area, origin,
            turnGenerator.Systems.MapCreate, turnGenerator.Systems.MoveGenerator);
        var posSet = new HashSet<Vector3Int>(positions);
        var targets = new List<Status>();

        Transform enemyParent = turnGenerator.Systems.UnitSetting?.EnemyUnit;
        if (enemyParent == null) return targets;

        CombatRegistry.Collect(skillActors);
        foreach (Status s in skillActors)
        {
            if (!s.gameObject.activeSelf || !IsVisibleHostile(s)) continue;
            if (s.type != Type.Unit && s.type != Type.Building) continue;
            Vector3Int cell = GridHelper.ToGridXZ(s.transform.position);
            if (posSet.Contains(cell))
                targets.Add(s);
        }
        return targets;
    }

    // ---- 移動先(MovePoint)クリック時の処理 ----
    private void HandleMovePointClick(Vector3 to)
    {
        if(SimultaneousSelectionGroups.TryMoveGroup(this,to))return;
        var simultaneous = turnGenerator.Simultaneous;
        if (simultaneous?.Enabled == true)
        {
            if (!simultaneous.TryCommit(playermove.SelectedUnit, () => CommitMoveDestination(to), out var reason) && reason != null)
                ToastMessageUI.Show(reason, ToastMessageUI.MessageType.Warning);
        }
        else CommitMoveDestination(to);
    }
    // Group commands reuse the exact single-unit move commit, with selection restored synchronously.
    internal bool TryGroupSingleMove(Status actor,Vector3 destination)
    {
        if(playermove==null||turnGenerator?.Simultaneous?.Enabled!=true||actor==null||actor.team!=Team.Player||turnGenerator.DeveloperPlayerAIEnabled)return false;
        Status primary=playermove.SelectedUnit,contextSelection=turnGenerator.Context.SelectUnit,clicked=playermove.ClickedUnit;
        Vector3 position=playermove.SelectedUnitPosition,old=turnGenerator.Context.OldCell,next=turnGenerator.Context.NewCell;
        bool menu=playermove.MenuSwitch;
        try
        {
            playermove.SelectedUnit=actor;playermove.SelectedUnitPosition=actor.transform.position;turnGenerator.Context.SelectUnit=actor;
            return turnGenerator.Simultaneous.TryCommit(actor,()=>CommitMoveDestination(destination),out _);
        }
        finally
        {
            playermove.SelectedUnit=primary!=null&&primary.IsAlive?primary:null;
            turnGenerator.Context.SelectUnit=contextSelection!=null&&contextSelection.IsAlive?contextSelection:null;
            playermove.SelectedUnitPosition=primary!=null&&primary.IsAlive?primary.transform.position:position;
            playermove.ClickedUnit=clicked!=null&&clicked.IsAlive?clicked:null;
            playermove.MenuSwitch=menu&&playermove.SelectedUnit!=null;
            turnGenerator.Context.OldCell=turnGenerator.Context.SelectUnit!=null?turnGenerator.Context.SelectUnit.transform.position:old;
            turnGenerator.Context.NewCell=next;
            if(!turnGenerator.IsGameOver)
            {
                turnGenerator.Systems.MoveGenerator.MoveReset();
                if(playermove.MenuSwitch)turnGenerator.Systems.MoveGenerator.MoveCore(playermove.SelectedUnit,playermove.SelectedUnitPosition);
                if(primary!=null&&primary.IsAlive)turnGenerator.Systems.UnitPanelUI?.Show(primary);
                else turnGenerator.Systems.UnitPanelUI?.Hide();
            }
        }
    }

    // The preview marker is a convenience, never authorization to spend AP.
    internal bool CommitMoveDestination(Vector3 to)
    {
        var selected = playermove?.SelectedUnit;
        var systems = turnGenerator.Systems;
        var map = systems.MapCreate;
        var moves = systems.MoveGenerator;
        if (selected == null || !selected.IsAlive || selected.team != Team.Player || turnGenerator.Context.SelectUnit != selected) return false;
        Vector3 from = selected.transform.position;
        moves.UnitPointCore();
        if (SpecialSkillRuntime.MovementBlocked(selected) || !map.IsLegalMove(selected, from, to) || moves.IsOccupied(moves.Cell(to)))
        { ToastMessageUI.Show("移動できません：地形または駒の配置が変わりました", ToastMessageUI.MessageType.Warning); return false; }
        if (!systems.APSystem.CanAct(Team.Player, APSystem.ActionType.Move, selected, from, to))
        { ToastMessageUI.Show("AP不足：移動できません", ToastMessageUI.MessageType.Warning); return false; }
        turnGenerator.Context.OldCell = from;
        if (map.Environment.IsCaveMove(from, to))
        {
            if (!map.Environment.TryBeginCaveTransit(selected, to, turnGenerator.Context.Turn, systems)) return false;
            systems.APSystem.Consume(Team.Player, APSystem.ActionType.Move, selected, from, to);
            systems.MoveUndoSystem?.Clear();
            playermove.Reset(); moves.MoveReset(); systems.RefreshVision(); return true;
        }
        int moveCost = systems.APSystem.CalcCost(APSystem.ActionType.Move, selected, from, to);
        if (turnGenerator.Simultaneous?.Enabled != true) systems.MoveUndoSystem?.Record(selected, from, to, moveCost);
        systems.APSystem.Consume(Team.Player, APSystem.ActionType.Move, selected, from, to);
        selected.transform.position = to;
        turnGenerator.Context.NewCell = to;
        moves.MoveUpdate(from, to); moves.MoveReset();
        selected.HasMovedThisTurn = true;
        SpecialSkillRuntime.OnMoved(selected, from, to, systems);
        if (!selected.IsAlive)
        { playermove.Reset(); systems.UnitPanelUI?.Hide(); systems.RefreshVision(); return true; }
        ActionLogUI.LogMove(KindNameJP.Get(selected), from, to);
        var ml = systems.AICommander?.MLIntegration;
        if (ml != null) ml.ObservePlayerMove(selected, from, to, systems.CrystalSystem.ECP, turnGenerator.Context.Turn);
        turnGenerator.Context.OldCell = to;
        playermove.ClickedUnit = null; playermove.SelectedUnitPosition = to; playermove.MenuSwitch = true;
        systems.RefreshVision(); moves.MoveCore(selected, to); systems.UnitPanelUI?.Refresh();
        return true;
    }

    // ---- プレイヤーユニット再選択時の処理 ----
    private void HandlePlayerUnitReselect()
    {
        // Validate before changing selection or clearing the previous move markers.
        if (!CanSelectPlayer(playermove.ClickedUnit)) return;
        turnGenerator.Systems.MoveGenerator.MoveReset();
        playermove.SelectedUnit = playermove.ClickedUnit;
        playermove.SelectedUnitPosition = playermove.SelectedUnit.transform.position;
        turnGenerator.Systems.MoveGenerator.MoveCore(playermove.SelectedUnit, playermove.SelectedUnitPosition);
        turnGenerator.Context.SelectUnit = playermove.SelectedUnit;
        // 注意: ここで旧選択ユニットのセルを RemoveOccupied してはいけない。
        // 旧ユニットはまだその位置に立っており、除去すると同一マスに2駒重なれてしまう。
        turnGenerator.Context.OldCell = turnGenerator.Context.SelectUnit.transform.position;

        if (turnGenerator.Systems.UnitPanelUI != null)
            turnGenerator.Systems.UnitPanelUI.Show(playermove.SelectedUnit);

        // ユニット選択成功
    }

    private static bool CanSelectPlayer(Status candidate)
    {
        if (candidate == null || !candidate.IsAlive || candidate.team != Team.Player) return false;
        if (candidate.type == Type.Unit && StatusEffectSystem.IsStunned(candidate))
        {
            ToastMessageUI.Show("スタン中のため行動できません", ToastMessageUI.MessageType.Warning);
            return false;
        }
        return candidate.type == Type.Unit || candidate.type == Type.Building || candidate.type == Type.Wall;
    }

    /// <summary>Shared target eligibility for normal attack clicks and their preview.</summary>
    public bool CanTargetNormalAttack(Status target)
    {
        var generator = turnGenerator?.Systems?.AttackGenerator ?? attackGenerator;
        var attacker = turnGenerator?.Context?.SelectUnit ?? generator?.TargetUnit;
        if (generator == null || attacker == null || target == null || !SpecialSkillRuntime.CanNormalAttackTarget(attacker,target)) return false;
        if (SpecialSkillRuntime.TryGetSniperTarget(attacker,out var locked) && locked == target) return true;
        if (!(IsVisibleHostile(target) || SpecialSkillRuntime.IsAssassinAllyTarget(attacker,target))) return false;
        Vector3 offset = target.transform.position - attacker.transform.position;
        return AttackPatterns.CanAttack(attacker,attacker.direction,offset.x,offset.z)
            && turnGenerator.Systems.MapCreate.CanAttackAcrossTerrain(attacker,target.transform.position);
    }

    // ---- LINQ排除: 攻撃範囲内判定 ----
    private static bool IsInAttackRange(List<Vector3> attackP, Vector3 pos)
    {
        if (attackP == null) return false;
        for (int i = 0, count = attackP.Count; i < count; i++)
        {
            if (attackP[i].x == pos.x && attackP[i].z == pos.z)
                return true;
        }
        return false;
    }

    private static bool IsInAttackRangeRounded(List<Vector3> attackP, Vector3 pos)
    {
        if (attackP == null) return false;
        var target = GridHelper.ToGridXZ(pos);
        for (int i = 0, count = attackP.Count; i < count; i++)
        {
            if (GridHelper.MatchXZ(attackP[i], target))
                return true;
        }
        return false;
    }

    // ---- マウス位置からRayを生成（新入力システム対応） ----
    private bool TryGetMouseRay(out Ray ray)
    {
        ray = default;
        var camera = Camera.main;
        if (Mouse.current == null || camera == null) return false;
        Vector2 mousePos = Mouse.current.position.ReadValue();
        ray = camera.ScreenPointToRay(mousePos);
        return true;
    }
}
