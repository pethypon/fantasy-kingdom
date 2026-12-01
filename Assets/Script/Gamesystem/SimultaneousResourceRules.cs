using System;

/// <summary>Game-time-only periodic resources, with constant memory independent of match duration.</summary>
public sealed class SimultaneousResourceRules
{
    [Serializable] public sealed class Snapshot
    {
        public double apFraction, fatigueFraction;
        public bool Valid => Finite(apFraction) && apFraction >= 0 && apFraction < 1
            && Finite(fatigueFraction) && fatigueFraction >= 0 && fatigueFraction <= 300;
        static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
    }
    double apFraction, fatigueFraction;
    public long Revision { get; private set; }
    public Snapshot Capture() => new Snapshot { apFraction = apFraction, fatigueFraction = fatigueFraction };
    public void Restore(Snapshot saved)
    {
        if (saved == null) { apFraction = fatigueFraction = 0; return; }
        if (!saved.Valid) throw new ArgumentException("Invalid simultaneous resource clock",nameof(saved));
        apFraction = saved.apFraction; fatigueFraction = saved.fatigueFraction;
    }
    public void Tick(GameSystems game, SimultaneousSettings settings, double delta)
    {
        if (game?.FactionState == null || settings == null || delta <= 0 || double.IsNaN(delta) || double.IsInfinity(delta)) return;
        apFraction += delta;
        long seconds = (long)Math.Min(int.MaxValue,Math.Floor(apFraction));
        if (seconds > 0)
        {
            apFraction %= 1;
            Revision++;
            int income = (int)Math.Min(int.MaxValue,seconds * settings.apPerSecond);
            game.FactionState.ModifyAP(Team.Player,income);
            game.FactionState.ModifyAP(Team.Enemy,income);
        }
        fatigueFraction += delta;
        int recovered = (int)Math.Min(int.MaxValue,Math.Floor(fatigueFraction / settings.fatigueRecoverySeconds));
        if (recovered <= 0) return;
        fatigueFraction %= settings.fatigueRecoverySeconds;
        Revision++;
        var actors = CombatRegistry.Enumerate();
        while (actors.MoveNext())
        {
            var actor = actors.Current;
            if (actor != null && actor.IsAlive && actor.type == Type.Unit)
                actor.Fatigue = Math.Max(0,Math.Min(settings.fatigueMaximum,actor.Fatigue) - recovered);
        }
    }
    public static SimultaneousRuntime Runtime(Status actor) => actor?.RuntimeSystems?.TurnGenerator?.Simultaneous;
    public static bool Enabled(Status actor) => Runtime(actor)?.Enabled == true;
    public static int Fatigue(Status actor, int fatigue) => Enabled(actor) ? Math.Max(0,Math.Min(Runtime(actor).Settings.fatigueMaximum,fatigue)) : Math.Max(0,fatigue);
    public static void AddFatigue(Status actor, int amount)
    {
        if (actor == null) return;
        actor.Fatigue = (int)Math.Min(int.MaxValue,(long)Math.Max(0,actor.Fatigue)+amount);
        if (Enabled(actor)) actor.Fatigue = Math.Min(Runtime(actor).Settings.fatigueMaximum,actor.Fatigue);
    }
}
