#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Collections;
using UnityEngine;

/// <summary>Editor/development-only driver. Uses the ordinary player turn and legal AI actions.</summary>
public sealed class DeveloperPlayerAIController : IDisposable
{
    public const int ThreatLevel = 30;
    static string Hints => $"自動操作・脅威度{ThreatLevel}　[F8] 手動へ　[中ドラッグ] カメラ";
    readonly TurnGenerator turn;
    AICommander commander;
    EnemyTerritoryIntelState pendingTerritoryIntel;
    AIObservedMemoryState pendingObservedMemory;
    AIUnitPreservationState pendingPreservation;
    public AIUnitPreservationState CapturePreservationState()
        => AIUnitPreservationState.CopyForOwner(commander?.CapturePreservationState() ?? pendingPreservation, Team.Player);
    public void RestorePreservationState(AIUnitPreservationState state)
    {
        pendingPreservation = AIUnitPreservationState.CopyForOwner(state, Team.Player);
        if (commander != null) { commander.RestorePreservationState(pendingPreservation); pendingPreservation = null; }
    }
    public AIObservedMemoryState CaptureObservedMemory() => commander?.CaptureObservedMemory() ?? pendingObservedMemory;
    public void RestoreObservedMemory(AIObservedMemoryState state)
    {
        pendingObservedMemory = state;
        if (commander != null)
        {
            commander.SaveTurnCount = Mathf.Max(0, turn.Context.Turn);
            commander.RestoreObservedMemory(state);
            pendingObservedMemory = null;
        }
    }
    public EnemyTerritoryIntelState CaptureTerritoryState() => commander?.CaptureTerritoryState() ?? pendingTerritoryIntel;
    public void RestoreTerritoryState(EnemyTerritoryIntelState state)
    {
        pendingTerritoryIntel = state;
        commander?.RestoreTerritoryState(state);
    }
    IEnumerator steps;
    PlayerMove owner;
    bool stepping, stopPending, menuPaused;
    bool budgetSynchronized;
    double completionDeadlineMs;
    long previousBudgetSequence;
    // Real elapsed active time: a malformed/synthetic deltaSeconds cannot poison or refund the watchdog.
    readonly System.Diagnostics.Stopwatch elapsed = new System.Diagnostics.Stopwatch();
    public bool Enabled { get; private set; }
    public bool WasUsed { get; private set; }
    public AICommander Commander => commander;

    public DeveloperPlayerAIController(TurnGenerator value) { turn = value; }

    public void SetEnabled(bool enabled, bool notify = true)
    {
        if (enabled && (turn.IsGameOver || turn.Systems.UnitSetting == null || turn.CurrentState == null)) return;
        if (Enabled == enabled) return;
        Enabled = enabled;
        if (enabled)
        {
            WasUsed = true; turn.MarkDeveloperMatch();
            if (turn.CurrentState is PlayerAttack attack)
            {
                attack.Reset();
                turn.ChangeState(attack.move);
            }
            ClearInteraction();
        }
        else
        {
            commander?.StopSimultaneous();
            Stop();
            turn.Context.ConsumeUICommand();
            if (turn.CurrentState is PlayerMove)
                turn.Systems.InputHintUI?.SetHints(InputHintUI.Hints.PlayerMove);
        }
        if (notify) ToastMessageUI.Show(enabled ? $"開発者用プレイヤーAI ON（脅威度{ThreatLevel}）" : "プレイヤーAI OFF・手動操作に戻りました", ToastMessageUI.MessageType.Info);
    }

    void ClearInteraction()
    {
        if (turn.CurrentState is PlayerMove move) move.Reset();
        turn.Systems.BuildSystem?.CancelBuildMode();
        turn.Systems.SummonSystem?.CancelSummonMode();
        turn.Systems.MoveGenerator?.MoveReset();
        turn.Systems.AttackGenerator?.AtkpDestroy();
        turn.Systems.UnitPanelUI?.Hide();
        turn.Context.ClearSelection();
        turn.Context.ConsumeUICommand();
    }

    /// <summary>Creates the ordinary player commander without borrowing a player-turn state.</summary>
    public AICommander EnsureCommander()
    {
        if (commander == null)
        {
            var s = turn.Systems;
            commander = new AICommander(turn, s.MoveGenerator, s.AttackGenerator, s.BattleSystem,
                s.VisionGenerator, s.APSystem, s.UnitSetting, s.CrystalSystem, s.MapCreate,
                MajorPersonality.Intellect, s.BuildSystem, s.SummonSystem, s.FactionState,
                s.SkillSystem, s.SubCrystalSystem, ThreatLevel, 15015, Team.Player);
            commander.RestoreTerritoryState(pendingTerritoryIntel);
            pendingTerritoryIntel = null;
            commander.SaveTurnCount = Mathf.Max(0, turn.Context.Turn);
            commander.RestoreObservedMemory(pendingObservedMemory);
            pendingObservedMemory = null;
            commander.RestorePreservationState(pendingPreservation);
            pendingPreservation = null;
        }
        return commander;
    }

    public void PauseForMenu()
    {
        if (steps == null || menuPaused) return;
        menuPaused = true;
        elapsed.Stop();
        AITurnBudget.SuspendWaitLimit();
    }

    public bool Tick(float deltaSeconds)
    {
        if (turn.Simultaneous?.Enabled == true) return false;
        if (!Enabled || turn.IsGameOver) { Stop(); return false; }
        if (!(turn.CurrentState is PlayerMove move)) { Stop(); return false; }
        if (GameMenuUI.Instance != null && GameMenuUI.Instance.IsOpen) { PauseForMenu(); return true; }
        if (menuPaused) { menuPaused = false; elapsed.Start(); AITurnBudget.ResumeWaitLimit(); }
        turn.Context.ConsumeUICommand();
        turn.Systems.InputHintUI?.SetHints(Hints);
        if (steps == null)
        {
            elapsed.Restart();
            ClearInteraction();
            var s = turn.Systems;
            EnsureCommander();
            commander.SearchSliceBudgetMs = 3;
            owner = move;
            budgetSynchronized = false;
            previousBudgetSequence = commander.ThinkingBudgetSequence;
            completionDeadlineMs = AITurnBudget.ClampCompletionDeadline(
                AIThinkingBudgetConfig.MaximumMilliseconds + AIThinkingBudgetConfig.MaximumCompletionGraceMilliseconds,
                s.TimerSystem != null ? s.TimerSystem.AvailableAIThinkingMilliseconds(Team.Player) : double.PositiveInfinity);
            steps = commander.ExecuteTurnSteps();
        }
        bool done = elapsed.Elapsed.TotalMilliseconds >= completionDeadlineMs
            || budgetSynchronized && AITurnBudget.ElapsedMs >= completionDeadlineMs;
        try
        {
            if (!done)
            {
                stepping = true;
                AITurnBudget.Resume();
                done = !steps.MoveNext();
                if (!budgetSynchronized && commander.TryGetPreparedThinkingBudget(previousBudgetSequence, Team.Player, out var decision))
                {
                    completionDeadlineMs = AITurnBudget.ClampCompletionDeadline(decision.CompletionDeadlineMilliseconds);
                    budgetSynchronized = true;
                }
            }
        }
        catch (Exception error)
        {
            Debug.LogException(error);
            SetEnabled(false);
        }
        finally
        {
            AITurnBudget.Pause();
            stepping = false;
            if (stopPending) Stop();
        }
        if (done && Enabled && turn.CurrentState == owner)
        {
            var endingMove = owner;
            Stop();
            endingMove.ExecuteTurnEnd();
        }
        return true;
    }

    public void OnStateChanging() { Stop(); }
    void Stop()
    {
        if (stepping) { stopPending = true; return; }
        stopPending = false;
        elapsed.Stop();
        if (menuPaused) { menuPaused = false; AITurnBudget.ResumeWaitLimit(); }
        var current = steps;
        steps = null;
        owner = null;
        budgetSynchronized = false;
        try { (current as IDisposable)?.Dispose(); }
        catch (Exception error) { Debug.LogException(error); }
    }
    public void RestoreUsedFlag(bool used) { WasUsed |= used; turn.MarkDeveloperMatch(used); }
    public void Dispose() { Enabled = false; Stop(); commander?.StopSimultaneous(); commander?.ReleaseRuntimeReferences(); pendingPreservation = null; }
}
#endif
