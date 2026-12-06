using System;
using System.Collections.Generic;

public sealed partial class SpecialState
{
    public List<RealtimeAbilityClock> realtimeAbilityClocks = new List<RealtimeAbilityClock>();
    public bool realtimeInitialized;
    public long lastMoveAtMs, lastAttackAtMs, nextPassiveAtMs;
    public long ritualDueAtMs, sniperReadyAtMs, bombDueAtMs;
    public long sanctuaryExpiresAtMs, sanctuaryNextHealAtMs;
    public long visionZeroExpiresAtMs, scoutPenaltyExpiresAtMs, damageNullExpiresAtMs;
    public long martyrWardExpiresAtMs, deathCurseExpiresAtMs, iceBindExpiresAtMs;
    public long archerEscapeExpiresAtMs, tauntExpiresAtMs, samuraiGaugeExpiresAtMs;
    public long shieldStanceExpiresAtMs, assassinIsolationDueAtMs;
    public long freeMoveReadyAtMs, freeAttackReadyAtMs, guardianAttackResetAtMs;
    public long stakeAAppliedAtMs, stakeBAppliedAtMs;
    public long legacySkillReadyAtMs, legacyShieldExpiresAtMs;
    public long firstSkillReadyAtMs, debuffNullReadyAtMs, interceptReadyAtMs;
}

[Serializable]
public sealed class RealtimeAbilityClock
{
    public UnitSpecialSkill ability;
    public long nextReadyAtMs;
    public bool lifetimeConsumed;
    public bool timingCaptured;
    public RealtimeAbilityTiming timing;
}

public partial class ActiveEffect
{
    // Absolute game-clock milliseconds; old remainingTurns is a migration/display adapter.
    public bool realtimeInitialized;
    public long expiresAtMs, nextTickAtMs;
    public int dotSlices, dotRemainder;
}
