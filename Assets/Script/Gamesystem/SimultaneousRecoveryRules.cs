using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Match-owned game-time recovery. No wall clock, scene searches, or owner-round healing.</summary>
public sealed class SimultaneousRecoveryRules
{
    [Serializable] public sealed class ActorClock
    {
        public string actor;
        public double hpRemaining, barrierRemaining;
        [NonSerialized] internal Status owner;
    }
    [Serializable] public sealed class Snapshot
    {
        public double soulRemaining;
        public bool soulClockStarted;
        public List<ActorClock> actors = new List<ActorClock>();
        public bool Valid
        {
            get
            {
                if (!Finite(soulRemaining) || soulRemaining < 0 || soulRemaining > 86400 || actors == null || actors.Count > 65536) return false;
                var ids = new HashSet<string>();
                foreach (var clock in actors)
                    if (clock == null || string.IsNullOrEmpty(clock.actor) || clock.actor.Length > 128 || !ids.Add(clock.actor)
                        || !Finite(clock.hpRemaining) || clock.hpRemaining < 0 || clock.hpRemaining > 86400
                        || !Finite(clock.barrierRemaining) || clock.barrierRemaining < 0 || clock.barrierRemaining > 86400) return false;
                return true;
            }
        }
    }
    readonly Dictionary<string, ActorClock> clocks = new Dictionary<string, ActorClock>();
    readonly List<string> expired = new List<string>();
    double soulRemaining;
    bool soulClockStarted, initialized;
    public long Revision { get; private set; }
    public long CombatRevision { get; private set; }
    static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
    public static bool Eligible(Status actor) => actor != null && actor.IsAlive && actor.type == Type.Unit
        && !actor.isWildBoss && (actor.team == Team.Player || actor.team == Team.Enemy)
        && actor.kind != Kind.Crystal && actor.kind != Kind.SubCrystal && actor.MaxHP > 0;
    public static bool Active(Status actor) => Eligible(actor)
        && SimultaneousResourceRules.Runtime(actor)?.Enabled == true
        && SimultaneousResourceRules.Runtime(actor).Settings.nonCombatRecovery;
    public static int FractionAmount(int maximum, float fraction)
        => maximum <= 0 || fraction <= 0 ? 0 : (int)Math.Max(1, Math.Min(int.MaxValue, Math.Floor(maximum * (double)fraction + 1e-7)));
    public static bool HealingBlocked(Status actor)
    {
        var state = actor?.Special;
        return actor == null || !actor.IsAlive || state != null && (state.holyKnightTurns > 0 || state.holyKnightRecoveryLock || state.ritualActive);
    }
    public void RegisterActor(Status actor, SimultaneousSettings settings)
    {
        if (!settings.nonCombatRecovery || !Eligible(actor)) return;
        if (clocks.TryGetValue(actor.ReflectionLifeId, out var clock)) { clock.owner = actor; return; }
        clocks.Add(actor.ReflectionLifeId, new ActorClock { actor = actor.ReflectionLifeId, owner = actor,
            hpRemaining = settings.hpQuietSeconds, barrierRemaining = settings.barrierQuietSeconds });
    }
    public void RecordLoss(Status actor)
    {
        var runtime = SimultaneousResourceRules.Runtime(actor);
        if (runtime?.Enabled != true || !runtime.Settings.nonCombatRecovery || !Eligible(actor)) return;
        RegisterActor(actor, runtime.Settings);
        ResetQuiet(actor, runtime.Settings);
    }
    public void ResetQuiet(Status actor, SimultaneousSettings settings)
    {
        if (!settings.nonCombatRecovery || !Eligible(actor)) return;
        RegisterActor(actor, settings);
        var clock = clocks[actor.ReflectionLifeId];
        clock.hpRemaining = settings.hpQuietSeconds;
        clock.barrierRemaining = settings.barrierQuietSeconds;
        Revision++;
    }
    public void RecordHostile(Status actor) => RecordLoss(actor);
    public double HPRecoveryRemaining(Status actor)
        => actor != null && clocks.TryGetValue(actor.ReflectionLifeId, out var clock) ? Math.Max(0, clock.hpRemaining) : 0;
    public double BarrierRecoveryRemaining(Status actor)
        => actor != null && clocks.TryGetValue(actor.ReflectionLifeId, out var clock) ? Math.Max(0, clock.barrierRemaining) : 0;
    public double NextSoulRemaining(SimultaneousSettings settings)
        => !settings.passiveSouls ? 0 : soulClockStarted ? Math.Max(0, soulRemaining) : settings.passiveSoulIntervalSeconds;
    public double NextDeadline(SimultaneousSettings settings)
    {
        double next = settings.passiveSouls ? NextSoulRemaining(settings) : double.PositiveInfinity;
        if (settings.nonCombatRecovery)
            foreach (var clock in clocks.Values) next = Math.Min(next, Math.Min(clock.hpRemaining, clock.barrierRemaining));
        return Math.Max(0, next);
    }
    public Snapshot Capture()
    {
        var saved = new Snapshot { soulRemaining = soulRemaining, soulClockStarted = soulClockStarted };
        foreach (var clock in clocks.Values)
            if (Eligible(clock.owner) && clock.owner.ReflectionLifeId == clock.actor || clock.owner == null && !initialized) saved.actors.Add(new ActorClock { actor = clock.actor,
                hpRemaining = Math.Max(0, clock.hpRemaining), barrierRemaining = Math.Max(0, clock.barrierRemaining) });
        return saved;
    }
    public void Restore(Snapshot saved)
    {
        clocks.Clear(); initialized = false; soulRemaining = 0; soulClockStarted = false;
        if (saved == null) return;
        if (!saved.Valid) throw new ArgumentException("Invalid simultaneous recovery clock", nameof(saved));
        soulRemaining = saved.soulRemaining; soulClockStarted = saved.soulClockStarted;
        foreach (var clock in saved.actors) clocks.Add(clock.actor, new ActorClock { actor = clock.actor,
            hpRemaining = clock.hpRemaining, barrierRemaining = clock.barrierRemaining });
    }
    public void Tick(GameSystems game, SimultaneousSettings settings, double delta, Func<Status, bool> isWindingUp)
    {
        Accrue(game,settings,delta);
        SettleRecovery(settings,isWindingUp);
        SettleSouls(game,settings);
    }
    /// <summary>Phase 1 accrues quiet time; phase 2 damage may reset it before phase 3 healing.</summary>
    public void Accrue(GameSystems game, SimultaneousSettings settings, double delta)
    {
        if (game == null || settings == null || !Finite(delta) || delta < 0) return;
        if(settings.nonCombatRecovery && !initialized)
        {
            var actors=CombatRegistry.Enumerate();
            while(actors.MoveNext()) RegisterActor(actors.Current,settings);
            initialized=true;
        }
        if(settings.nonCombatRecovery) foreach(var clock in clocks.Values)
        { clock.hpRemaining-=delta; clock.barrierRemaining-=delta; }
        if(settings.passiveSouls)
        {
            if(!soulClockStarted) { soulClockStarted=true; soulRemaining=settings.passiveSoulIntervalSeconds; }
            soulRemaining-=delta;
        }
    }
    public void SettleRecovery(SimultaneousSettings settings, Func<Status,bool> isWindingUp)
    {
        if(settings==null) return;
        if(settings.nonCombatRecovery)
        {
            expired.Clear();
            foreach (var clock in clocks.Values)
            {
                var actor = clock.owner;
                if (!Eligible(actor) || actor.ReflectionLifeId != clock.actor) { expired.Add(clock.actor); continue; }
                if (clock.hpRemaining <= 1e-8)
                {
                    int periods = 1 + (int)Math.Min(int.MaxValue - 1, Math.Floor(Math.Max(0, -clock.hpRemaining) / settings.hpHealIntervalSeconds));
                    clock.hpRemaining += periods * settings.hpHealIntervalSeconds;
                    if (!HealingBlocked(actor) && isWindingUp?.Invoke(actor) != true)
                    {
                        int amount = FractionAmount(actor.MaxHP, settings.hpHealPercent);
                        amount = Mathf.Max(0, Mathf.FloorToInt(amount * StatusEffectSystem.GetHealModifier(actor)));
                        long requested = (long)amount * periods;
                        int actual = actor.ApplyHeal((int)Math.Min(int.MaxValue, requested));
                        if (actual > 0) { Revision++; CombatRevision++; CombatRuleTelemetry.Record("sim_hp_recovery", actor, actor, candidateValue: actual); }
                    }
                }
                if (clock.barrierRemaining <= 1e-8)
                {
                    int periods = 1 + (int)Math.Min(int.MaxValue - 1, Math.Floor(Math.Max(0, -clock.barrierRemaining) / settings.barrierHealIntervalSeconds));
                    clock.barrierRemaining += periods * settings.barrierHealIntervalSeconds;
                    if (actor.MaxBarrier <= 0 || HealingBlocked(actor) || isWindingUp?.Invoke(actor) == true) continue;
                    int amount = FractionAmount(actor.MaxBarrier, settings.barrierHealPercent);
                    amount = Mathf.Max(0, Mathf.FloorToInt(amount * StatusEffectSystem.GetHealModifier(actor)));
                    int before = actor.Barrier;
                    actor.Barrier = (int)Math.Min(actor.MaxBarrier, (long)before + (long)amount * periods);
                    if (actor.Barrier > before)
                    {
                        Revision++; CombatRevision++; FloatingDamageUI.ShowBarrierRecovery(actor, actor.Barrier - before);
                        CombatRuleTelemetry.Record("sim_barrier_recovery", actor, actor, candidateValue: actor.Barrier - before);
                    }
                }
            }
            foreach (var id in expired) clocks.Remove(id);
        }
    }
    public void SettleSouls(GameSystems game, SimultaneousSettings settings)
    {
        if (settings==null || !settings.passiveSouls || !soulClockStarted) return;
        if (soulRemaining > 1e-8) return;
        long count = (long)Math.Min(int.MaxValue, 1 + Math.Floor(Math.Max(0, -soulRemaining) / settings.passiveSoulIntervalSeconds));
        soulRemaining += count * settings.passiveSoulIntervalSeconds;
        var rewards = game.FactionState?.Rewards;
        if (rewards == null) return;
        int amountSoul = (int)Math.Min(int.MaxValue, count * settings.passiveSoulAmount);
        rewards.GrantSouls(Team.Player, amountSoul); rewards.GrantSouls(Team.Enemy, amountSoul);
        Revision++;
        CombatRuleTelemetry.Record("sim_passive_souls", candidateValue: amountSoul);
    }
}
