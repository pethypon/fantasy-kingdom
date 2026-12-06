using System;

/// <summary>Pure, serializable active-occupation ledger. Control changes never reset shared credit.</summary>
[Serializable]
public sealed class RealtimeDungeonCycle
{
    public const long DurationMs = 120000;
    public bool Initialized;
    public long LastAccruedAtMs, ProgressMs, CycleId, LastGrantedCycleId = -1;
    public int ArtifactCredit = 3;
    public bool PendingCompletion;
    public Team PendingCompletionTeam;

    public void Initialize(double now)
    { if (!Initialized) { Initialized = true; LastAccruedAtMs = SpecialSkillRuntime.Milliseconds(now); } }

    public static RealtimeDungeonCycle MigrateLegacy(int remainingTurns, double now)
    {
        long remaining = (long)Math.Ceiling(Math.Max(0, Math.Min(10, remainingTurns)) * DurationMs / 10.0);
        // An ambiguous completed old cycle is not replayed as a free reward.
        if (remaining == 0) remaining = DurationMs;
        return new RealtimeDungeonCycle { Initialized = true, LastAccruedAtMs = SpecialSkillRuntime.Milliseconds(now),
            ProgressMs = DurationMs - remaining, ArtifactCredit = 0 };
    }

    public void Accrue(long now, Team controller, bool contested)
    {
        if (!Initialized) { Initialized = true; LastAccruedAtMs = now; return; }
        long delta = Math.Max(0, now - LastAccruedAtMs); LastAccruedAtMs = Math.Max(LastAccruedAtMs, now);
        if (PendingCompletion || contested || controller == Team.None) return;
        ProgressMs = Math.Min(DurationMs, ProgressMs + delta);
        if (ProgressMs < DurationMs) return;
        PendingCompletion = true; PendingCompletionTeam = controller;
    }

    public bool TryClaim(Team controller, bool contested, out bool artifact)
    {
        artifact = false;
        if (!PendingCompletion || controller == Team.None || contested || LastGrantedCycleId == CycleId) return false;
        ArtifactCredit += 2;
        artifact = ArtifactCredit >= 5;
        if (artifact) ArtifactCredit -= 5;
        LastGrantedCycleId = CycleId; CycleId++;
        PendingCompletion = false; PendingCompletionTeam = Team.None; ProgressMs = 0;
        return true;
    }
}

public partial class DungeonSystem
{
    public bool IsRealtimeMode => turnGenerator?.Simultaneous?.Settings.combatVersion >= 6;

    public void InitializeRealtime(double now)
    {
        foreach (var dungeon in _dungeons)
        {
            if (dungeon.Realtime == null) dungeon.Realtime = new RealtimeDungeonCycle();
            dungeon.Realtime.Initialize(now); RefreshController(dungeon);
        }
    }

    /// <summary>Priority 1: settle the old controller up to this timestamp, before destruction.</summary>
    public void SettleRealtime(double now)
    {
        long milliseconds = SpecialSkillRuntime.Milliseconds(now);
        foreach (var dungeon in _dungeons)
        {
            if (dungeon.Realtime == null) dungeon.Realtime = new RealtimeDungeonCycle();
            dungeon.Realtime.Accrue(milliseconds, dungeon.ClaimingTeam, dungeon.Contested);
            dungeon.SharedRemainingTurns = Math.Max(1, (int)Math.Ceiling(
                (RealtimeDungeonCycle.DurationMs - dungeon.Realtime.ProgressMs) * ClaimTurns / (double)RealtimeDungeonCycle.DurationMs));
        }
    }

    /// <summary>Priority 3 / dirty event: determine control only after damage and construction resolve.</summary>
    public void RefreshRealtimeControl(double now)
    { SettleRealtime(now); foreach (var dungeon in _dungeons) RefreshController(dungeon); }

    /// <summary>Priority 4: a destroyed/contested source cannot claim a completed interval.</summary>
    public void DistributeRealtimeRewards(double now)
    {
        foreach (var dungeon in _dungeons)
        {
            var cycle = dungeon.Realtime;
            if (cycle == null || !cycle.PendingCompletion) continue;
            // If that interval ended under a different owner, keep the completion until
            // another explicit control refresh instead of granting through destruction.
            if (cycle.PendingCompletionTeam != Team.None && cycle.PendingCompletionTeam != dungeon.ClaimingTeam)
            { cycle.PendingCompletionTeam = Team.None; continue; }
            if (!cycle.TryClaim(dungeon.ClaimingTeam, dungeon.Contested, out bool artifact)) continue;
            Team team = dungeon.ClaimingTeam;
            if (MatchStats.Instance != null && team == Team.Player) MatchStats.Instance.DungeonsClaimed++;
            if (!artifact)
            {
                var resources = factionState?.GetResources(team);
                if (resources != null) resources.MagicOre = (int)Math.Min(int.MaxValue, (long)resources.MagicOre + 6);
                if (team == Team.Player) ToastMessageUI.Show("ダンジョン占有：魔石6", ToastMessageUI.MessageType.Info);
                continue;
            }
            if (!ArtifactPresentation.Available(dungeon.Reward)) dungeon.Reward = RollArtifact();
            GrantArtifact(team, dungeon.Reward);
            if (dungeon.Reward != Artifact.None && factionState != null)
                AIReflectionEvents.RecordArtifact(turnGenerator, team,
                    "dungeon:" + dungeon.Position.x + ":" + dungeon.Position.z + ":cycle:" + cycle.LastGrantedCycleId + ":" + dungeon.Reward);
            if (MatchStats.Instance != null && team == Team.Player) MatchStats.Instance.ArtifactsAcquired++;
            if (team == Team.Player) AchievementSystem.GetOrCreate().OnDungeonCleared();
            dungeon.Reward = RollArtifact();
        }
    }

    public double NextRealtimeDeadline(double now)
    {
        double next = double.PositiveInfinity;
        foreach (var dungeon in _dungeons)
        {
            var cycle = dungeon.Realtime;
            if (cycle == null || !cycle.Initialized || cycle.PendingCompletion || dungeon.Contested || dungeon.ClaimingTeam == Team.None) continue;
            next = Math.Min(next, (cycle.LastAccruedAtMs + Math.Max(0, RealtimeDungeonCycle.DurationMs - cycle.ProgressMs)) / 1000.0);
        }
        return next;
    }
}
