using UnityEngine;

public class PlayerMove : TurnState
{
    public enum AttackMode
    {
        None,
        Normal,
        Skill
    }

    public AttackMode CurrentAttackMode { get; set; }
    public bool MenuSwitch { get; set; }
    public Status SelectedUnit { get; set; }
    public Vector3 SelectedUnitPosition { get; set; }
    public Status ClickedUnit { get; set; }
    public RaycastHit LastHit { get; set; }
    private Vector3 oldcell;
    private Vector3 newcell;

    /// <summary>建築モード中かどうか</summary>
    public bool BuildMode => Systems.BuildSystem != null && Systems.BuildSystem.IsActive;

    /// <summary>召喚モード中かどうか</summary>
    public bool SummonMode => Systems.SummonSystem != null && Systems.SummonSystem.IsActive;

    private bool timerWired;
    private bool turnEnded;
    private readonly System.Collections.Generic.List<Status> cycleFallback = new System.Collections.Generic.List<Status>();
    private string _lastHintKey = "";
    long simultaneousRevision = -1;

    public PlayerMove(TurnGenerator turn) : base(turn) { }

    public override void Entry()
    {
        if (Systems.UnitClick != null && Systems.AttackGenerator != null)
            Systems.UnitClick.UC(this, Turn, Systems.AttackGenerator);
        else
            Debug.LogError("[PlayerMove] UnitClick / AttackGenerator が未初期化です（GameGenerator の初期化順を確認）");
        CurrentAttackMode = AttackMode.None;

        // タイマーのコールバック接続
        if (Systems.TimerSystem != null && !timerWired)
        {
            timerWired = true;
            Systems.TimerSystem.OnTurnTimeExpired += OnTurnTimeExpired;
            Systems.TimerSystem.OnTotalTimeExpired += OnTotalTimeExpired;
        }

        { if (DevelopmentLog.IsEnabled(AILogLevel.Verbose)) DevelopmentLog.Log("プレイヤーターン開始"); }

        if (Systems.InputHintUI != null)
            Systems.InputHintUI.SetHints(InputHintUI.Hints.PlayerMove);
    }

    public override void Update()
    {
        if (Turn.Simultaneous?.Enabled == true)
        {
            if (Turn.Simultaneous.Paused) return;
            RefreshSimultaneousSelection();
        }
        if (BuildMode)
        {
            SetHintsOnce(InputHintUI.Hints.BuildMode);
            HandleBuildMode();
            HandleTurnEnd();
            return;
        }

        if (SummonMode)
        {
            SetHintsOnce(InputHintUI.Hints.SummonMode);
            HandleSummonMode();
            HandleTurnEnd();
            return;
        }

        SetHintsOnce(InputHintUI.Hints.PlayerMove);

        HandleLeftClick();
        HandleRightClick();
        HandleTurnEnd();
        if (Turn.CurrentState != this) return;
        HandleAttackModeSelect();
        if (Turn.CurrentState != this) return;
        HandleDirectionToggle();
        HandleCameraFocus();
        HandleUnitCycle();
        HandleUndo();
    }

    public void RefreshSimultaneousSelection()
    {
        var selected = SelectedUnit;
        if (selected != null && !selected.IsAlive || selected == null && MenuSwitch)
        {
            Systems.MoveGenerator?.MoveReset();
            Systems.AttackGenerator?.AtkpDestroy();
            Reset();
            Systems.UnitPanelUI?.Hide();
        }
        if (Turn.Simultaneous == null || simultaneousRevision == Turn.Simultaneous.BoardRevision) return;
        simultaneousRevision = Turn.Simultaneous.BoardRevision;
        if (SelectedUnit == null || !SelectedUnit.IsAlive) return;
        SelectedUnitPosition = SelectedUnit.transform.position;
        Context.OldCell = SelectedUnitPosition;
        if (MenuSwitch && SelectedUnit.type == Type.Unit)
        {
            Systems.MoveGenerator.MoveReset();
            Systems.MoveGenerator.MoveCore(SelectedUnit, SelectedUnitPosition);
        }
        Systems.UnitPanelUI?.Refresh();
    }

    private void SetHintsOnce(string hints)
    {
        if (_lastHintKey == hints) return;
        _lastHintKey = hints;
        if (Systems.InputHintUI != null)
            Systems.InputHintUI.SetHints(hints);
    }

    public override void Exit()
    {
        if (Systems.BuildSystem != null && Systems.BuildSystem.IsActive)
            Systems.BuildSystem.CancelBuildMode();
        if (Systems.SummonSystem != null && Systems.SummonSystem.IsActive)
            Systems.SummonSystem.CancelSummonMode();

        if (Systems.TimerSystem != null && timerWired)
        {
            Systems.TimerSystem.OnTurnTimeExpired -= OnTurnTimeExpired;
            Systems.TimerSystem.OnTotalTimeExpired -= OnTotalTimeExpired;
            timerWired = false;
        }
    }

    public void Reset()
    {
        Context.SelectUnit = null;
        SelectedUnit = null;
        ClickedUnit = null;
        MenuSwitch = false;
        if (Systems.BuildSystem != null && Systems.BuildSystem.IsActive)
            Systems.BuildSystem.CancelBuildMode();
        if (Systems.SummonSystem != null && Systems.SummonSystem.IsActive)
            Systems.SummonSystem.CancelSummonMode();
    }

    // ---- 建築モード処理 ----
    private void HandleBuildMode()
    {
        if (Systems.BuildSystem == null) return;

        Systems.BuildSystem.UpdateCursor();

        if (Context.LeftClickDown)
        {
            if (Systems.BuildSystem.TryPlace())
                RefreshVision();
        }

        if (Context.RightClickDown)
            Systems.BuildSystem.CancelBuildMode();
    }

    // ---- 召喚モード処理 ----
    private void HandleSummonMode()
    {
        if (Systems.SummonSystem == null) return;

        Systems.SummonSystem.UpdateCursor();

        if (Context.LeftClickDown)
        {
            if (Systems.SummonSystem.TryPlace())
                RefreshVision();
        }

        if (Context.RightClickDown)
            Systems.SummonSystem.CancelSummonMode();
    }

    // ---- Q/Eキー：ユニット方向反転 (N↔S) ----
    private void HandleDirectionToggle()
    {
        if (!Context.ToggleNSDown) return;
        if (Context.SelectUnit == null) return;

        Status unit = Context.SelectUnit;
        var simultaneous = Turn.Simultaneous;
        if (simultaneous?.Enabled == true)
        {
            if (!simultaneous.TryCommit(unit, () => {
                unit.direction = unit.direction == Direction.N ? Direction.S : Direction.N;
                BoardActorAnimation.NotifyFacing(unit); return true;
            }, out var reason)) { ToastMessageUI.Show(reason, ToastMessageUI.MessageType.Warning); return; }
        }
        else
        {
            unit.direction = (unit.direction == Direction.N) ? Direction.S : Direction.N;
            BoardActorAnimation.NotifyFacing(unit);
        }

        if (MenuSwitch)
        {
            Systems.MoveGenerator.MoveReset();
            Systems.MoveGenerator.MoveCore(unit, unit.transform.position);
        }

        RefreshVision();

        // 方向変更をパネルに即反映（▲N / ▼S の表示を更新）
        Systems.UnitPanelUI?.Refresh();

        string dirName = unit.direction == Direction.N ? "北" : "南";
        ToastMessageUI.Show($"向き変更: {dirName}", ToastMessageUI.MessageType.Info);
    }

    // ---- 左クリック ----
    private void HandleLeftClick()
    {
        if (!Context.LeftClickDown) return;

        if (!MenuSwitch)
        {
            Systems.UnitClick.Click1();
        }
        else
        {
            // UnitClick refreshes vision after a successful move. Reselection and
            // rejected clicks do not change the board and need no full rebuild.
            Systems.UnitClick.Click2();
        }
    }

    // ---- 右クリック ----
    private void HandleRightClick()
    {
        if (!Context.RightClickDown) return;
        if(Turn.Simultaneous?.IsWindingUp(SelectedUnit) == true) Turn.Simultaneous.CancelAttack(SelectedUnit);

        Systems.MoveGenerator.MoveReset();
        RefreshVision();
        Reset();

        if (Systems.UnitPanelUI != null)
            Systems.UnitPanelUI.Hide();
    }

    // ---- ターン終了 ----
    private void HandleTurnEnd()
    {
        if (Turn.Simultaneous?.Enabled == true || !Context.TurnEndDown) return;

        if (Systems.TimerSystem != null)
            Systems.TimerSystem.StopTurn();

        ExecuteTurnEnd();
    }

    // ---- 攻撃モード選択 ----
    private void HandleAttackModeSelect()
    {
        if (!MenuSwitch) return;

        if (Context.SelectNormalDown)
            StartAttack(AttackMode.Normal);
        else if (Context.SelectSkillDown)
            StartAttack(AttackMode.Skill);
    }

    // ---- 攻撃ステートへ遷移 ----
    private void StartAttack(AttackMode mode)
    {
        if (!(mode == AttackMode.Skill) && NormalAttackTurnRules.Exhausted(SelectedUnit))
            { ToastMessageUI.Show(NormalAttackTurnRules.ExhaustedReason, ToastMessageUI.MessageType.Warning); return; }
        if (SummonTurnRules.ModeBlocked(SelectedUnit, mode == AttackMode.Skill))
        { ToastMessageUI.Show(SummonTurnRules.AttackReasonFor(SelectedUnit), ToastMessageUI.MessageType.Warning); return; }
        var profile = BoardActionProfile.For(SelectedUnit);
        if (profile != null && (mode == AttackMode.Skill ? !profile.CanUseSkills : !profile.CanAttack))
        { ToastMessageUI.Show("この駒の行動設定では使用できません", ToastMessageUI.MessageType.Warning); return; }
        if (mode == AttackMode.Skill && PlayerAttack.BeginSpecialTargeting(SelectedUnit, Systems)) return;
        Systems.MoveGenerator.MoveReset();
        ClickedUnit = null;
        CurrentAttackMode = mode;
        Turn.ChangeState(new PlayerAttack(Turn, this, CurrentAttackMode));
    }

    // ---- タイマー自動ターン終了 ----
    private void OnTurnTimeExpired()
    {
        ToastMessageUI.Show("ターン制限時間終了", ToastMessageUI.MessageType.Warning);
        ForceEndTurn();
    }

    private void OnTotalTimeExpired(GameResult result)
    {
        ToastMessageUI.Show("持ち時間終了", ToastMessageUI.MessageType.Error);
        Systems.MoveGenerator.MoveReset();
        Reset();
        Turn.ChangeState(new GameEndState(Turn, result));
    }

    private void ForceEndTurn()
    {
        ExecuteTurnEnd();
    }

    /// <summary>ターン終了の共通処理（PlayerAttack のタイマー切れからも呼ばれる）</summary>
    public void ExecuteTurnEnd()
    {
        if (Turn.Simultaneous?.Enabled == true || turnEnded || Turn.IsGameOver) return;
        if (Turn.CurrentState != this && !(Turn.CurrentState is PlayerAttack attack && attack.move == this)) return;
        turnEnded = true;
        Systems.TimerSystem?.StopTurn();
        Systems.MoveGenerator.MoveReset();
        RefreshVision();
        Reset();

        if (Systems.UnitPanelUI != null)
            Systems.UnitPanelUI.Hide();

        if (Systems.UnitSetting != null)
            SpecialAbilitySystem.OnTurnEnd(Systems.UnitSetting.PlayerUnit);

        if (Systems.EconomySystem != null)
            Systems.EconomySystem.ProcessTurn(Team.Player);

        if (Systems.BuildingAttackSystem != null)
            Systems.BuildingAttackSystem.ProcessAttacks(Team.Player);
        if (!Turn.IsGameOver) SpecialSkillRuntime.OnOwnerTurnEnd(Systems, Team.Player, Context.Turn);

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        Turn.PlayerAI?.Commander?.EndReflectionTurn();
        Turn.PlayerAI?.Commander?.EndExplorationTurn();
#endif
        if (!Turn.IsGameOver) Turn.ChangeState(new EnemyStart(Turn));
    }

    // ---- カメラフォーカス（Cキー） ----
    private void HandleCameraFocus()
    {
        if (!Context.FocusSelectedDown) return;

        Status target = Context.SelectUnit;
        if (target == null || Context.CameraObject == null) return;

        Context.CameraObject.position = TurnCameraController.FocusPosition(
            Context.CameraObject.position, Context.CameraObject.forward, target.transform.position);
    }

    // ---- ユニット巡回（Tabキー） ----
    private void HandleUnitCycle()
    {
        if (!Context.CycleUnitDown) return;
        if (Systems.UnitSetting == null) return;

        var playerParent = Systems.UnitSetting.PlayerUnit;
        if (playerParent == null) return;

        // UnitRegistry キャッシュ経由でスキャン（GetComponentsInChildren の代替）
        var reg = UnitRegistry.Instance;
        if (reg == null) playerParent.GetComponentsInChildren<Status>(false, cycleFallback);
        var source = reg != null ? reg.PlayerUnits : cycleFallback;
        bool backwards = Context.CycleUnitBackwards;
        Status next = FindCycleTarget(source, Context.SelectUnit, backwards);
        if (next == null || next == Context.SelectUnit) return;

        Systems.MoveGenerator.MoveReset();
        SelectedUnit = next;
        SelectedUnitPosition = next.transform.position;
        Systems.MoveGenerator.MoveCore(next, SelectedUnitPosition);
        Context.SelectUnit = next;
        Context.OldCell = next.transform.position;
        MenuSwitch = true;

        if (Systems.UnitPanelUI != null)
            Systems.UnitPanelUI.Show(next);

        if (Context.CameraObject != null)
        {
            Context.CameraObject.position = TurnCameraController.FocusPosition(
                Context.CameraObject.position, Context.CameraObject.forward, next.transform.position);
        }
    }

    // Use the actual selection, including mouse selection, rather than a stale list index.
    internal static Status FindCycleTarget(System.Collections.Generic.IReadOnlyList<Status> units, Status selected, bool backwards)
    {
        if (units == null || units.Count == 0) return null;
        int current = -1;
        for (int i = 0; i < units.Count; i++)
            if (units[i] == selected && selected != null) { current = i; break; }
        if (current < 0) current = backwards ? 0 : -1;
        int step = backwards ? -1 : 1;
        for (int offset = 1; offset <= units.Count; offset++)
        {
            int index = (current + step * offset + units.Count) % units.Count;
            Status candidate = units[index];
            if (candidate != null && candidate.IsAlive && candidate.gameObject.activeInHierarchy
                && candidate.team == Team.Player && candidate.type == Type.Unit
                && !StatusEffectSystem.IsStunned(candidate)) return candidate;
        }
        return null;
    }

    // ---- 移動取り消し（Zキー） ----
    private void HandleUndo()
    {
        if (!Context.UndoMoveDown) return;
        if (Turn.Simultaneous?.Enabled == true)
        { ToastMessageUI.Show("同時行動中は移動取消を使えません", ToastMessageUI.MessageType.Info); return; }
        if (Systems.MoveUndoSystem == null) return;
        if (!Systems.MoveUndoSystem.CanUndo) return;

        Systems.MoveGenerator.MoveReset();
        Systems.MoveUndoSystem.Undo(Turn, this,
            Systems.VisionGenerator, Systems.MapCreate, Systems.CrystalSystem);

        if (Systems.UnitPanelUI != null)
            Systems.UnitPanelUI.Hide();
    }
}
