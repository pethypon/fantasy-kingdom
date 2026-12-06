using System;

public static partial class StatusEffectSystem
{
    public static int RealtimeSecondsPerTurn(StatusEffectType type)
        => type == StatusEffectType.Poison ? 30 : type == StatusEffectType.Stun || type == StatusEffectType.Freeze ? 3 : 6;

    public static long RealtimeDurationMs(ActiveEffect effect, int turns)
        => Math.Max(0L, (long)turns) * (effect.IsDebuff ? RealtimeSecondsPerTurn(effect.debuffType) : 10) * 1000;

    static void InitializeRealtimeEffect(Status target, ActiveEffect effect)
    {
        if (!SpecialSkillRuntime.IsRealtime(target) || effect.realtimeInitialized) return;
        effect.realtimeInitialized = true;
        long now = SpecialSkillRuntime.RealtimeNowMs(target);
        effect.expiresAtMs = now + RealtimeDurationMs(effect, effect.remainingTurns);
        if (effect.debuffType == StatusEffectType.Poison) effect.nextTickAtMs = now + 10000;
        SpecialSkillRuntime.TrackRealtimeActor(target);
        SpecialSkillRuntime.InvalidateRealtimeSchedule();
    }

    static void ExtendRealtimeEffect(Status target, ActiveEffect effect, int turns)
    {
        InitializeRealtimeEffect(target, effect);
        effect.expiresAtMs = Math.Max(effect.expiresAtMs,
            SpecialSkillRuntime.RealtimeNowMs(target) + RealtimeDurationMs(effect, turns));
        SpecialSkillRuntime.InvalidateRealtimeSchedule();
        // The pending poison tick and its carried division remainder deliberately keep their phase.
    }

    static bool RealtimeEffectActive(Status target, ActiveEffect effect)
        => !SpecialSkillRuntime.IsRealtime(target) || !effect.realtimeInitialized
            || SpecialSkillRuntime.RealtimeNowMs(target) < effect.expiresAtMs;

    public static double RemainingSeconds(Status target, ActiveEffect effect)
        => effect == null ? 0 : SpecialSkillRuntime.IsRealtime(target) && effect.realtimeInitialized
            ? Math.Max(0, effect.expiresAtMs - SpecialSkillRuntime.RealtimeNowMs(target)) / 1000.0
            : Math.Max(0, effect.remainingTurns) * (effect.IsDebuff ? RealtimeSecondsPerTurn(effect.debuffType) : 10);

    /// <summary>Exact integer carry: an authored packet of 8 becomes 2,3,3, not 3,3,3.</summary>
    public static int NextPoisonSlice(int authoredDamage, ref int carriedRemainder)
    {
        long numerator = Math.Max(0, authoredDamage) + (long)Math.Max(0, carriedRemainder);
        carriedRemainder = (int)(numerator % 3);
        return (int)(numerator / 3);
    }

    public static long NextRealtimeDeadlineMs(Status target, long now)
    {
        long next = long.MaxValue;
        if (target == null || !target.IsAlive) return next;
        foreach (var effect in target.ActiveEffects)
        {
            InitializeRealtimeEffect(target, effect);
            next = Math.Min(next, Math.Max(now, effect.expiresAtMs));
            if (effect.debuffType == StatusEffectType.Poison && effect.nextTickAtMs <= effect.expiresAtMs)
                next = Math.Min(next, Math.Max(now, effect.nextTickAtMs));
        }
        return next;
    }

    public static void AdvanceRealtime(Status target, long now)
    {
        if (target == null || !target.IsAlive) return;
        for (int i = target.ActiveEffects.Count - 1; i >= 0; i--)
        {
            var effect = target.ActiveEffects[i];
            InitializeRealtimeEffect(target, effect);
            // Final poison tick at the expiry is resolved once before expiry removal.
            if (effect.debuffType == StatusEffectType.Poison && effect.nextTickAtMs > 0)
                while (target.IsAlive && now >= effect.nextTickAtMs && effect.nextTickAtMs <= effect.expiresAtMs)
                {
                    int slice = NextPoisonSlice(GameConstants.PoisonDamagePerTurn, ref effect.dotRemainder);
                    effect.dotSlices++;
                    effect.nextTickAtMs += 10000;
                    if (slice > 0) SpecialSkillRuntime.ApplyHpChange(null, target, slice, HpChangeKind.NormalDamage,
                        respectShield: false, cause: HpChangeCause.Poison);
                }
            if (now >= effect.expiresAtMs) target.ActiveEffects.Remove(effect);
            else effect.remainingTurns = (int)Math.Min(int.MaxValue,
                (effect.expiresAtMs - now + 29999) / 30000); // Migration/display only; legality uses deadlines.
        }
    }
}
