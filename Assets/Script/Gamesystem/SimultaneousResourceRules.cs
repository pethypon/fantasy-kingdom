using System;
using System.Collections.Generic;

/// <summary>Game-time-only periodic resources, with constant memory independent of match duration.</summary>
public sealed class SimultaneousResourceRules
{
    [Serializable] public sealed class FatigueClock { public string actor; public double remaining; [NonSerialized] internal Status owner; }
    [Serializable] public sealed class Snapshot
    {
        public double apFraction, fatigueFraction;
        public List<FatigueClock> fatigueClocks = new List<FatigueClock>();
        public bool Valid => Finite(apFraction) && apFraction >= 0 && apFraction < 1
            && Finite(fatigueFraction) && fatigueFraction >= 0 && fatigueFraction <= 300 && ValidClocks(fatigueClocks);
        static bool ValidClocks(List<FatigueClock> clocks)
        {
            if (clocks == null || clocks.Count > 65536) return false;
            var ids = new HashSet<string>();
            foreach (var clock in clocks)
                if (clock == null || string.IsNullOrEmpty(clock.actor) || clock.actor.Length > 128 || !ids.Add(clock.actor)
                    || !Finite(clock.remaining) || clock.remaining <= 0 || clock.remaining > 300) return false;
            return true;
        }
        static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
    }
    double apFraction, fatigueFraction;
    readonly Dictionary<string, FatigueClock> clocks = new Dictionary<string, FatigueClock>();
    readonly List<string> expired = new List<string>();
    bool resolvePending;
    public long Revision { get; private set; }
    public double APRecoveryFraction => apFraction;
    public double FatigueRecoveryFraction => fatigueFraction;
    public double APRecoveryRemaining => 1 - apFraction;
    public Snapshot Capture()
    {
        var result = new Snapshot { apFraction = apFraction, fatigueFraction = fatigueFraction };
        foreach (var clock in clocks.Values)
            if (clock.owner != null && clock.owner.IsAlive && clock.owner.ReflectionLifeId == clock.actor && clock.owner.Fatigue > 0
                || clock.owner == null && resolvePending)
                result.fatigueClocks.Add(new FatigueClock { actor = clock.actor, remaining = clock.remaining });
        return result;
    }
    public void Restore(Snapshot saved)
    {
        clocks.Clear(); resolvePending = false;
        if (saved == null) { apFraction = fatigueFraction = 0; return; }
        if (!saved.Valid) throw new ArgumentException("Invalid simultaneous resource clock",nameof(saved));
        apFraction = saved.apFraction; fatigueFraction = saved.fatigueFraction;
        foreach (var clock in saved.fatigueClocks)
            clocks.Add(clock.actor, new FatigueClock { actor = clock.actor, remaining = clock.remaining });
        resolvePending = clocks.Count > 0;
    }
    public double NextDeadline(SimultaneousSettings settings)
    {
        double next = APRecoveryRemaining;
        if (!settings.individualFatigue) return Math.Min(next, settings.fatigueRecoverySeconds - fatigueFraction);
        foreach (var clock in clocks.Values) next = Math.Min(next, clock.remaining);
        return Math.Max(0, next);
    }
    public double FatigueRecoveryRemaining(Status actor)
        => actor != null && clocks.TryGetValue(actor.ReflectionLifeId, out var clock) ? Math.Max(0, clock.remaining) : 0;
    public void NotifyFatigueAdded(Status actor, int previous, double now, SimultaneousSettings settings)
    {
        if (!settings.individualFatigue || !MainActor(actor) || actor.Fatigue <= 0) return;
        if (previous <= 0 || !clocks.ContainsKey(actor.ReflectionLifeId))
            clocks[actor.ReflectionLifeId] = new FatigueClock { actor = actor.ReflectionLifeId, owner = actor, remaining = settings.fatigueRecoverySeconds };
    }
    static bool MainActor(Status actor) => actor != null && actor.IsAlive && actor.type == Type.Unit
        && !actor.isWildBoss && actor.kind != Kind.Crystal && actor.kind != Kind.SubCrystal
        && (actor.team == Team.Player || actor.team == Team.Enemy);
    public void Tick(GameSystems game, SimultaneousSettings settings, double delta)
    {
        if (game?.FactionState == null || settings == null || delta <= 0 || double.IsNaN(delta) || double.IsInfinity(delta)) return;
        apFraction += delta;
        double wholeSeconds = Math.Floor(apFraction + 1e-8);
        long seconds = (long)Math.Min(int.MaxValue, wholeSeconds);
        if (seconds > 0)
        {
            apFraction = Math.Max(0, apFraction - wholeSeconds);
            Revision++;
            int income = (int)Math.Min(int.MaxValue,seconds * settings.apPerSecond);
            game.FactionState.ModifyAP(Team.Player,income);
            game.FactionState.ModifyAP(Team.Enemy,income);
        }
        if (settings.individualFatigue)
        {
            TickIndividual(settings, delta); return;
        }
        fatigueFraction += delta;
        double intervals = Math.Floor((fatigueFraction + 1e-8) / settings.fatigueRecoverySeconds);
        int recovered = (int)Math.Min(int.MaxValue, intervals);
        if (recovered <= 0) return;
        fatigueFraction = Math.Max(0, fatigueFraction - intervals * settings.fatigueRecoverySeconds);
        Revision++;
        var actors = CombatRegistry.Enumerate();
        while (actors.MoveNext())
        {
            var actor = actors.Current;
            if (actor != null && actor.IsAlive && actor.type == Type.Unit)
                actor.Fatigue = Math.Max(0,Math.Min(settings.fatigueMaximum,actor.Fatigue) - recovered);
        }
    }
    void TickIndividual(SimultaneousSettings settings, double delta)
    {
        // Resolve saved life IDs once. Successful actions register newly fatigued actors directly.
        if (resolvePending)
        {
            var actors = CombatRegistry.Enumerate();
            while (actors.MoveNext())
            {
                var actor = actors.Current;
                if (MainActor(actor) && clocks.TryGetValue(actor.ReflectionLifeId, out var existing)) existing.owner = actor;
            }
            resolvePending = false;
        }
        expired.Clear();
        foreach (var clock in clocks.Values)
        {
            var actor = clock.owner;
            if (!MainActor(actor) || actor.ReflectionLifeId != clock.actor || actor.Fatigue <= 0) { expired.Add(clock.actor); continue; }
            clock.remaining -= delta;
            if (clock.remaining > 1e-8) continue;
            int recover = (int)Math.Min(int.MaxValue, 1 + Math.Floor(Math.Max(0, -clock.remaining) / settings.fatigueRecoverySeconds));
            actor.Fatigue = Math.Max(0, Math.Min(settings.fatigueMaximum, actor.Fatigue) - recover);
            Revision++;
            if (actor.Fatigue == 0) expired.Add(clock.actor);
            else clock.remaining += recover * settings.fatigueRecoverySeconds;
        }
        foreach (var id in expired) clocks.Remove(id);
    }
    public static SimultaneousRuntime Runtime(Status actor) => actor?.RuntimeSystems?.TurnGenerator?.Simultaneous;
    public static bool Enabled(Status actor) => Runtime(actor)?.Enabled == true
        && (Runtime(actor).Settings.combatVersion < 3 || actor.team == Team.Player || actor.team == Team.Enemy);
    public static int Fatigue(Status actor, int fatigue) => Enabled(actor) ? Math.Max(0,Math.Min(Runtime(actor).Settings.fatigueMaximum,fatigue)) : Math.Max(0,fatigue);
    public static void AddFatigue(Status actor, int amount)
    {
        if (actor == null) return;
        int before = actor.Fatigue;
        actor.Fatigue = (int)Math.Min(int.MaxValue,(long)Math.Max(0,actor.Fatigue)+amount);
        if (Enabled(actor))
        {
            var runtime = Runtime(actor);
            actor.Fatigue = Math.Min(runtime.Settings.fatigueMaximum,actor.Fatigue);
            runtime.Resources.NotifyFatigueAdded(actor, before, runtime.Elapsed, runtime.Settings);
        }
    }
}
