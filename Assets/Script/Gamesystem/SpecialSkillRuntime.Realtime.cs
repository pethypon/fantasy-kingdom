using System;
using System.Collections.Generic;
using UnityEngine;

public static partial class SpecialSkillRuntime
{
    static readonly Dictionary<string, Status> realtimeActors = new Dictionary<string, Status>();
    static readonly List<Status> realtimeActorBuffer = new List<Status>();
    static readonly List<string> realtimeDeadIds = new List<string>();
    static bool realtimeScheduleDirty = true;
    static long cachedRealtimeDeadline = long.MaxValue;
    static readonly Dictionary<string, RealtimeAbilityDefinitionTiming> realtimeDefinitionTimings
        = new Dictionary<string, RealtimeAbilityDefinitionTiming>(StringComparer.Ordinal);
    static bool realtimeDefinitionsCaptured;

    public static bool IsRealtime(Status actor)
        => actor?.RuntimeSystems?.TurnGenerator?.Simultaneous?.Settings.combatVersion >= 6;
    public static long RealtimeNowMs(Status actor)
        => Milliseconds(actor?.RuntimeSystems?.TurnGenerator?.Simultaneous?.Elapsed ?? 0);
    public static long Milliseconds(double seconds)
        => double.IsNaN(seconds) || seconds <= 0 ? 0 : seconds >= long.MaxValue / 1000.0
            ? long.MaxValue : (long)Math.Floor(seconds * 1000 + .000001);

    public static void ResetRealtimeTracking()
    {
        realtimeActors.Clear(); realtimeActorBuffer.Clear(); realtimeDeadIds.Clear();
        realtimeDefinitionTimings.Clear(); realtimeDefinitionsCaptured = false;
        realtimeScheduleDirty = true; cachedRealtimeDeadline = long.MaxValue;
    }
    public static void InvalidateRealtimeSchedule() => realtimeScheduleDirty = true;
    public static void InitializeRealtime(GameSystems systems)
    {
        if (systems?.TurnGenerator?.Simultaneous?.Settings.combatVersion < 6) return;
        var iterator = CombatRegistry.Enumerate();
        while (iterator.MoveNext()) TrackRealtimeActor(iterator.Current);
        iterator.Dispose();
    }

    static string AbilityDefinitionKey(UnitData data, Kind kind)
        => !string.IsNullOrEmpty(data?.definitionId) ? data.definitionId : "kind:" + kind;

    public static List<RealtimeAbilityDefinitionTiming> CaptureRealtimeDefinitions(GameSystems systems)
    {
        var values = new Dictionary<string, RealtimeAbilityDefinitionTiming>(StringComparer.Ordinal);
        void Add(UnitData data)
        {
            if (data == null || data.specialSkill == null) return;
            string id = AbilityDefinitionKey(data, data.kind);
            if (values.ContainsKey(id)) return;
            values.Add(id, new RealtimeAbilityDefinitionTiming { DefinitionId = id, Kind = data.kind,
                Ability = data.specialSkill.ability, Timing = RealtimeAbilityRules.For(data.specialSkill) });
        }
        var unitSetting = systems?.UnitSetting;
        if (unitSetting?.UnitDataMap != null) foreach (var data in unitSetting.UnitDataMap.Values) Add(data);
        if (unitSetting?.AuthoredDefinitions != null) foreach (var data in unitSetting.AuthoredDefinitions) Add(data);
        var result = new List<RealtimeAbilityDefinitionTiming>(values.Values);
        result.Sort((a, b) => string.CompareOrdinal(a.DefinitionId, b.DefinitionId));
        if (!RestoreRealtimeDefinitions(result)) throw new InvalidOperationException("リアルタイム能力定義の秒数・IDを確認してください");
        return result;
    }

    public static bool RestoreRealtimeDefinitions(IReadOnlyList<RealtimeAbilityDefinitionTiming> snapshot)
    {
        if (snapshot == null || snapshot.Count > 4096) return false;
        var values = new Dictionary<string, RealtimeAbilityDefinitionTiming>(StringComparer.Ordinal);
        foreach (var item in snapshot)
        {
            if (item == null || string.IsNullOrEmpty(item.DefinitionId) || item.DefinitionId.Length > 256
                || !Enum.IsDefined(typeof(UnitSpecialSkill), item.Ability) || !item.Timing.IsValid
                || values.ContainsKey(item.DefinitionId)) return false;
            values.Add(item.DefinitionId, new RealtimeAbilityDefinitionTiming { DefinitionId = item.DefinitionId,
                Kind = item.Kind, Ability = item.Ability, Timing = item.Timing });
        }
        realtimeDefinitionTimings.Clear();
        foreach (var item in values) realtimeDefinitionTimings.Add(item.Key, item.Value);
        realtimeDefinitionsCaptured = true; return true;
    }

    static RealtimeAbilityTiming CapturedAbilityTiming(Status actor, SpecialSkillDefinition definition)
    {
        if (!realtimeDefinitionsCaptured) return RealtimeAbilityRules.For(definition);
        string key = AbilityDefinitionKey(actor.GrowthData, actor.kind);
        return realtimeDefinitionTimings.TryGetValue(key, out var entry) && entry.Ability == definition.ability
            ? entry.Timing : default; // An unregistered mid-match definition is not silently made playable.
    }

    /// <summary>Called by actor state access/activation, not a frame-wide scene query.</summary>
    public static void TrackRealtimeActor(Status actor)
    {
        if (actor == null || !actor.IsAlive || !IsRealtime(actor)) return;
        string id = actor.ReflectionLifeId;
        if (string.IsNullOrEmpty(id)) return;
        if (!realtimeActors.TryGetValue(id, out var tracked) || tracked != actor)
        { realtimeActors[id] = actor; realtimeScheduleDirty = true; }
        var state = actor.Special ?? (actor.Special = new SpecialState());
        if (state.realtimeInitialized) return;
        state.realtimeInitialized = true;
        realtimeScheduleDirty = true;
        long now = RealtimeNowMs(actor);
        state.lastMoveAtMs = now;
        state.lastAttackAtMs = now;
        state.nextPassiveAtMs = now + 30000;
        if (actor.SkillCooldown > 0 && state.legacySkillReadyAtMs == 0)
            state.legacySkillReadyAtMs = now + Math.Min(actor.SkillCooldown * 30000L, LegacySkillCooldownMs(actor));
        if (actor.ShieldTurns > 0 && state.legacyShieldExpiresAtMs == 0)
            state.legacyShieldExpiresAtMs = now + actor.ShieldTurns * 10000L;
        if (actor.FirstSkillUsedThisTurn && state.firstSkillReadyAtMs == 0) state.firstSkillReadyAtMs = now + 30000;
        if (actor.DebuffNullifiedThisTurn && state.debuffNullReadyAtMs == 0) state.debuffNullReadyAtMs = now + 30000;
        if (actor.InterceptUsedThisTurn && state.interceptReadyAtMs == 0) state.interceptReadyAtMs = now + 30000;
        if (state.cooldown > 0)
        {
            var definition = Definition(actor); var clock = AbilityClock(actor);
            if (definition != null && clock != null)
            {
                double remaining = definition.cooldown > 0
                    ? state.cooldown * clock.timing.CooldownSeconds / definition.cooldown
                    : Math.Min(state.cooldown * 30.0, clock.timing.CooldownSeconds);
                clock.nextReadyAtMs = now + Milliseconds(remaining);
            }
        }
        ConvertCounter(ref state.visionZeroExpiresAtMs, state.visionZeroTurns, 6000, now);
        ConvertCounter(ref state.scoutPenaltyExpiresAtMs, state.scoutVisionPenaltyTurns, 6000, now);
        ConvertCounter(ref state.damageNullExpiresAtMs, state.damageNullTurns, 10000, now);
        ConvertCounter(ref state.martyrWardExpiresAtMs, state.martyrWardTurns, 10000, now);
        ConvertCounter(ref state.deathCurseExpiresAtMs, state.deathCurseTurns, 6000, now);
        ConvertCounter(ref state.iceBindExpiresAtMs, state.iceBindTurns, 3000, now);
        ConvertCounter(ref state.archerEscapeExpiresAtMs, state.archerEscapeTurns, 3000, now);
        ConvertCounter(ref state.tauntExpiresAtMs, state.tauntTurns, 2000, now);
        ConvertCounter(ref state.samuraiGaugeExpiresAtMs, state.samuraiMaxTurns, 30000, now);
        if (state.ritualActive && state.ritualDueAtMs == 0) state.ritualDueAtMs = now + Math.Max(0, state.ritualFireTurn - state.ownerTurn) * 30000L;
        if (state.sniperActive && state.sniperReadyAtMs == 0) state.sniperReadyAtMs = now + Math.Max(0, state.sniperFireTurn - state.ownerTurn) * 30000L;
        if (!string.IsNullOrEmpty(state.bombCasterId) && state.bombDueAtMs == 0) state.bombDueAtMs = now + SpecialSkillDefinition.BombDelay * 30000L;
        if (state.holyKnightTurns > 0 && state.sanctuaryExpiresAtMs == 0)
        { state.sanctuaryExpiresAtMs = now + state.holyKnightTurns * 30000L; state.sanctuaryNextHealAtMs = now + 30000; }
        if (!string.IsNullOrEmpty(state.stakeAId) && state.stakeAAppliedAtMs == 0)
            state.stakeAAppliedAtMs = Math.Max(0, now - Math.Max(0, state.ownerTurn - state.stakeAAppliedTurn) * 30000L);
        if (!string.IsNullOrEmpty(state.stakeBId) && state.stakeBAppliedAtMs == 0)
            state.stakeBAppliedAtMs = Math.Max(0, now - Math.Max(0, state.ownerTurn - state.stakeBAppliedTurn) * 30000L);
        foreach (var cycle in state.paladinCycles)
        {
            if (cycle == null || cycle.realtimeInitialized) continue;
            cycle.realtimeInitialized = true;
            long age = Math.Max(0, state.ownerTurn - cycle.startOwnerTurn) * 30000L;
            cycle.benefitAtMs = now + Math.Max(0, 30000 - age);
            cycle.returnAtMs = now + Math.Max(0, 60000 - age);
            cycle.expiresAtMs = now + Math.Max(0, 90000 - age);
        }
    }

    static void ConvertCounter(ref long deadline, int count, int scale, long now)
    { if (deadline == 0 && count > 0) deadline = now + (long)count * scale; }

    static RealtimeAbilityClock AbilityClock(Status actor)
    {
        if (actor == null) return null;
        var state = actor.Special ?? (actor.Special = new SpecialState());
        var definition = Definition(actor); if (definition == null) return null;
        if (state.realtimeAbilityClocks == null) state.realtimeAbilityClocks = new List<RealtimeAbilityClock>();
        foreach (var existing in state.realtimeAbilityClocks)
            if (existing != null && existing.ability == definition.ability) return existing;
        var clock = new RealtimeAbilityClock { ability = definition.ability,
            timingCaptured = true, timing = CapturedAbilityTiming(actor, definition) };
        state.realtimeAbilityClocks.Add(clock); return clock;
    }

    public static RealtimeAbilityTiming AbilityTiming(Status actor)
    {
        var clock = AbilityClock(actor);
        if (clock == null) return RealtimeAbilityRules.For(UnitSpecialSkill.None);
        if (!clock.timingCaptured) { clock.timing = CapturedAbilityTiming(actor, Definition(actor)); clock.timingCaptured = true; }
        return clock.timing;
    }

    public static double CooldownRemaining(Status actor)
    {
        if (!IsRealtime(actor)) return Math.Max(0, State(actor)?.cooldown ?? 0) * 30.0;
        TrackRealtimeActor(actor); var clock = AbilityClock(actor);
        return clock == null ? 0 : clock.lifetimeConsumed ? double.PositiveInfinity
            : Math.Max(0, clock.nextReadyAtMs - RealtimeNowMs(actor)) / 1000.0;
    }

    static long LegacySkillCooldownMs(Status actor)
    {
        if (actor == null || !SkillData.Table.TryGetValue(actor.AssignedSkillId, out var skill)) return 8000;
        return !SummonTurnRules.IsAttackSkill(skill) ? 8000 : skill.Area == SkillAreaShape.Single ? 12000 : 20000;
    }
    public static void MarkLegacySkillConsumed(Status actor, int oldCooldownTurns)
    {
        if (!IsRealtime(actor)) return;
        TrackRealtimeActor(actor); actor.Special.legacySkillReadyAtMs = RealtimeNowMs(actor) + LegacySkillCooldownMs(actor);
        InvalidateRealtimeSchedule();
    }
    public static void MarkLegacyFirstSkillConsumed(Status actor)
    {
        if (!IsRealtime(actor)) return;
        TrackRealtimeActor(actor); actor.Special.firstSkillReadyAtMs = RealtimeNowMs(actor) + 30000;
        InvalidateRealtimeSchedule();
    }
    public static double LegacySkillCooldownRemaining(Status actor)
    {
        if (actor == null) return 0;
        if (!IsRealtime(actor)) return Math.Max(0, actor.SkillCooldown) * 30.0;
        TrackRealtimeActor(actor);
        return Math.Max(0, actor.Special.legacySkillReadyAtMs - RealtimeNowMs(actor)) / 1000.0;
    }
    public static double LegacyShieldRemaining(Status actor)
    {
        if (actor == null) return 0;
        if (!IsRealtime(actor)) return Math.Max(0, actor.ShieldTurns) * 10.0;
        TrackRealtimeActor(actor);
        return Math.Max(0, actor.Special.legacyShieldExpiresAtMs - RealtimeNowMs(actor)) / 1000.0;
    }

    public static void MarkRealtimeSkillAccepted(Status actor)
    {
        TrackRealtimeActor(actor); var clock = AbilityClock(actor); if (clock == null) return;
        clock.nextReadyAtMs = RealtimeNowMs(actor) + Milliseconds(AbilityTiming(actor).CooldownSeconds);
        realtimeScheduleDirty = true;
    }

    public static void MarkRealtimeSkillCancelled(Status actor)
    {
        var clock = AbilityClock(actor); if (clock == null || !clock.timing.Lifetime) return;
        // Lifetime permission is consumed only by a successful effect, not its cancelled warning.
        clock.nextReadyAtMs = RealtimeNowMs(actor) + 1000;
        realtimeScheduleDirty = true;
    }

    public static bool TryExecuteResolved(SpecialSkillCommand command, GameSystems systems, out string reason)
        => TryExecuteCore(command, systems, out reason);

    static void MarkRealtimeSkillResolved(SpecialSkillCommand command)
    {
        realtimeScheduleDirty = true;
        var actor = command.Caster; TrackRealtimeActor(actor); var clock = AbilityClock(actor);
        if (clock != null && clock.timing.Lifetime) clock.lifetimeConsumed = true;
        long now = RealtimeNowMs(actor); var state = actor.Special; var target = command.Target;
        var targetState = target != null ? State(target) : null;
        switch (Definition(actor).ability)
        {
            case UnitSpecialSkill.ArcherStationary: state.archerEscapeExpiresAtMs = now + 6000; break;
            case UnitSpecialSkill.SamuraiCounter: if (targetState != null) targetState.tauntExpiresAtMs = now + 6000; break;
            case UnitSpecialSkill.AssassinVisionSeal: if (targetState != null) targetState.visionZeroExpiresAtMs = now + 12000; break;
            case UnitSpecialSkill.ScoutVisionGuard:
                state.scoutPenaltyExpiresAtMs = now + 12000;
                foreach (var id in state.affectedUnitIds) { var ally = FindActor(id); if (ally != null) State(ally).damageNullExpiresAtMs = now + 20000; }
                break;
            case UnitSpecialSkill.MagicRitual: state.ritualDueAtMs = now + 30000; break;
            case UnitSpecialSkill.MagicSniperLock: state.sniperReadyAtMs = now + 30000; break;
            case UnitSpecialSkill.LifeBomb: if (targetState != null) targetState.bombDueAtMs = now + SpecialSkillDefinition.BombDelay * 30000L; break;
            case UnitSpecialSkill.HolyKnightSanctuary:
                state.sanctuaryExpiresAtMs = now + 90000; state.sanctuaryNextHealAtMs = now + 30000; break;
            case UnitSpecialSkill.ShieldStance: state.shieldStanceExpiresAtMs = state.shieldStance ? now + 10000 : 0; break;
            case UnitSpecialSkill.MartyrWard: if (targetState != null) targetState.martyrWardExpiresAtMs = now + 20000; break;
            case UnitSpecialSkill.DeathCurse: if (targetState != null) targetState.deathCurseExpiresAtMs = now + 12000; break;
            case UnitSpecialSkill.IceBind: if (targetState != null) targetState.iceBindExpiresAtMs = now + 3000; break;
        }
    }

    static long Due(long next, long candidate) => candidate > 0 ? Math.Min(next, candidate) : next;
    public static double NextRealtimeDeadline(GameSystems systems, double nowSeconds)
    {
        long now = Milliseconds(nowSeconds), next = long.MaxValue;
        if (!realtimeScheduleDirty && cachedRealtimeDeadline > now)
            return cachedRealtimeDeadline == long.MaxValue ? double.PositiveInfinity : cachedRealtimeDeadline / 1000.0;
        foreach (var actor in realtimeActors.Values)
        {
            if (actor == null || !actor.IsAlive) continue;
            var s = actor.Special; if (s == null) continue;
            next = Due(next, s.nextPassiveAtMs);
            if (HasAbility(actor, UnitSpecialSkill.ArcherStationary))
                next = Due(next, s.lastMoveAtMs + (Math.Max(0, now - s.lastMoveAtMs) / 10000 + 1) * 10000);
            next = Due(next, s.ritualDueAtMs); next = Due(next, s.bombDueAtMs);
            next = Due(next, s.sanctuaryNextHealAtMs); next = Due(next, s.sanctuaryExpiresAtMs);
            next = Due(next, s.visionZeroExpiresAtMs); next = Due(next, s.scoutPenaltyExpiresAtMs);
            next = Due(next, s.damageNullExpiresAtMs); next = Due(next, s.martyrWardExpiresAtMs);
            next = Due(next, s.deathCurseExpiresAtMs); next = Due(next, s.iceBindExpiresAtMs);
            next = Due(next, s.archerEscapeExpiresAtMs); next = Due(next, s.tauntExpiresAtMs);
            next = Due(next, s.samuraiGaugeExpiresAtMs); next = Due(next, s.shieldStanceExpiresAtMs);
            next = Due(next, s.assassinIsolationDueAtMs); next = Due(next, s.freeMoveReadyAtMs);
            next = Due(next, s.freeAttackReadyAtMs); next = Due(next, s.guardianAttackResetAtMs);
            next = Due(next, s.legacySkillReadyAtMs); next = Due(next, s.legacyShieldExpiresAtMs);
            next = Due(next, s.firstSkillReadyAtMs); next = Due(next, s.debuffNullReadyAtMs); next = Due(next, s.interceptReadyAtMs);
            if (s.moved && now < s.lastMoveAtMs + 30000) next = Due(next, s.lastMoveAtMs + 30000);
            if (!string.IsNullOrEmpty(s.stakeAId)) next = Due(next, s.stakeAAppliedAtMs + SpecialSkillDefinition.StakeLifetime * 30000L);
            if (!string.IsNullOrEmpty(s.stakeBId)) next = Due(next, s.stakeBAppliedAtMs + SpecialSkillDefinition.StakeLifetime * 30000L);
            foreach (var cycle in s.paladinCycles)
            {
                if (cycle == null) continue;
                if (cycle.benefitAtMs > now) next = Due(next, cycle.benefitAtMs);
                if (!cycle.returned) next = Due(next, cycle.returnAtMs);
                next = Due(next, cycle.expiresAtMs);
            }
            next = Math.Min(next, StatusEffectSystem.NextRealtimeDeadlineMs(actor, now));
        }
        realtimeScheduleDirty = false; cachedRealtimeDeadline = Math.Max(now, next);
        return next == long.MaxValue ? double.PositiveInfinity : cachedRealtimeDeadline / 1000.0;
    }

    public static void AdvanceRealtime(GameSystems systems, double nowSeconds)
    {
        if (!realtimeScheduleDirty && cachedRealtimeDeadline > Milliseconds(nowSeconds)) return;
        realtimeScheduleDirty = true;
        long now = Milliseconds(nowSeconds); realtimeActorBuffer.Clear(); realtimeDeadIds.Clear();
        foreach (var item in realtimeActors)
            if (item.Value == null || !item.Value.IsAlive || item.Value.ReflectionLifeId != item.Key) realtimeDeadIds.Add(item.Key);
            else realtimeActorBuffer.Add(item.Value);
        foreach (string id in realtimeDeadIds) realtimeActors.Remove(id);
        // Stable order keeps simultaneous aura and isolation checks independent of registry insertion.
        realtimeActorBuffer.Sort((a, b) => string.CompareOrdinal(a.ReflectionLifeId, b.ReflectionLifeId));
        foreach (var actor in realtimeActorBuffer)
        {
            if (!actor.IsAlive) continue;
            var s = actor.Special;
            StatusEffectSystem.AdvanceRealtime(actor, now);
            if (!actor.IsAlive) continue;
            PruneStakes(actor);
            Expire(ref s.visionZeroTurns, ref s.visionZeroExpiresAtMs, now);
            Expire(ref s.scoutVisionPenaltyTurns, ref s.scoutPenaltyExpiresAtMs, now);
            if (Expire(ref s.damageNullTurns, ref s.damageNullExpiresAtMs, now)) s.damageNullUnused = false;
            Expire(ref s.martyrWardTurns, ref s.martyrWardExpiresAtMs, now);
            Expire(ref s.deathCurseTurns, ref s.deathCurseExpiresAtMs, now);
            Expire(ref s.iceBindTurns, ref s.iceBindExpiresAtMs, now);
            if (Expire(ref s.archerEscapeTurns, ref s.archerEscapeExpiresAtMs, now)) s.archerSnapshotIds.Clear();
            if (Expire(ref s.tauntTurns, ref s.tauntExpiresAtMs, now)) s.tauntedById = null;
            if (Expire(ref s.samuraiMaxTurns, ref s.samuraiGaugeExpiresAtMs, now)) s.samuraiGauge = 0;
            if (s.shieldStanceExpiresAtMs > 0 && now >= s.shieldStanceExpiresAtMs) { s.shieldStance = false; s.shieldStanceExpiresAtMs = 0; }
            if (s.freeMoveReadyAtMs > 0 && now >= s.freeMoveReadyAtMs) { s.scoutFreeMoveUsed = false; s.freeMoveReadyAtMs = 0; }
            if (s.freeAttackReadyAtMs > 0 && now >= s.freeAttackReadyAtMs) { s.scoutFreeAttackUsed = false; s.freeAttackReadyAtMs = 0; }
            if (s.guardianAttackResetAtMs > 0 && now >= s.guardianAttackResetAtMs) { s.guardianAttackCount = 0; s.guardianAttackResetAtMs = 0; }
            if (s.legacySkillReadyAtMs > 0 && now >= s.legacySkillReadyAtMs) { actor.SkillCooldown = 0; s.legacySkillReadyAtMs = 0; }
            if (s.legacyShieldExpiresAtMs > 0 && now >= s.legacyShieldExpiresAtMs) { actor.ShieldTurns = 0; s.legacyShieldExpiresAtMs = 0; }
            if (s.firstSkillReadyAtMs > 0 && now >= s.firstSkillReadyAtMs) { actor.FirstSkillUsedThisTurn = false; s.firstSkillReadyAtMs = 0; }
            if (s.debuffNullReadyAtMs > 0 && now >= s.debuffNullReadyAtMs) { actor.DebuffNullifiedThisTurn = false; s.debuffNullReadyAtMs = 0; }
            if (s.interceptReadyAtMs > 0 && now >= s.interceptReadyAtMs) { actor.InterceptUsedThisTurn = false; s.interceptReadyAtMs = 0; }
            for (int i = s.paladinCycles.Count - 1; i >= 0; i--)
            {
                var cycle = s.paladinCycles[i];
                if (cycle == null || now >= cycle.expiresAtMs || FindActor(cycle.targetId) == null)
                { s.paladinCycles.RemoveAt(i); continue; }
                if (!cycle.returned && now >= cycle.returnAtMs)
                { cycle.returnedAttack = BoundedFloor(EffectiveATK(actor) * SpecialSkillDefinition.PaladinReturnFraction); cycle.returned = true; }
            }
            s.stationaryTurns = (int)Math.Min(100000, Math.Max(0, now - s.lastMoveAtMs) / 10000);
            actor.HasMovedThisTurn = now - s.lastMoveAtMs < 30000 && s.moved;
            if (HasAssassinPassive(actor))
            {
                if (HasOtherFriendlyVision(actor, realtimeActorBuffer)) s.assassinIsolationDueAtMs = 0;
                else if (s.assassinIsolationDueAtMs == 0) s.assassinIsolationDueAtMs = now + 30000;
                else if (now >= s.assassinIsolationDueAtMs)
                { s.assassinIsolationDueAtMs += 30000; ApplyHpChange(actor, actor, AssassinIsolationDamage(actor), HpChangeKind.DirectHpReduction, cause: HpChangeCause.AssassinIsolation); }
            }
            if (systems?.TurnGenerator?.IsGameOver == true) break;
        }
    }

    /// <summary>Priority 2: previously accepted delayed hostile effects, before recovery.</summary>
    public static void ResolveRealtimeDelayed(GameSystems systems, double nowSeconds)
    {
        long now = Milliseconds(nowSeconds);
        foreach (var actor in realtimeActorBuffer)
        {
            if (actor == null || !actor.IsAlive) continue;
            var s = actor.Special;
            if (s.ritualDueAtMs > 0 && now >= s.ritualDueAtMs)
            {
                realtimeScheduleDirty = true; s.ritualDueAtMs = 0; var locked = FindActor(s.ritualTargetId); int amount = s.storedSacrificeDamage;
                s.ritualTargetId = null; s.storedSacrificeDamage = 0;
                if (locked != null && locked.IsAlive) ApplyScheduledDamage(actor, locked, amount, HpChangeKind.IgnoreDefenceDamage);
            }
            if (actor.IsAlive && s.bombDueAtMs > 0 && now >= s.bombDueAtMs)
            { realtimeScheduleDirty = true; s.bombDueAtMs = 0; ExplodeBomb(actor, systems); }
            if (systems?.TurnGenerator?.IsGameOver == true) break;
        }
    }

    /// <summary>Priority 3: recovery and completed passive intervals after damage/deaths.</summary>
    public static void CompleteRealtimeRecovery(GameSystems systems, double nowSeconds)
    {
        long now = Milliseconds(nowSeconds); bool changed = false;
        foreach (var actor in realtimeActorBuffer)
        {
            if (actor == null || !actor.IsAlive) continue;
            var s = actor.Special;
            if (s.sanctuaryNextHealAtMs > 0 && now >= s.sanctuaryNextHealAtMs)
            {
                changed = true;
                if (s.holyKnightTurns > 0 && Definition(actor) != null) HealSanctuary(actor, Definition(actor));
                s.sanctuaryNextHealAtMs += 30000;
            }
            if (s.sanctuaryExpiresAtMs > 0 && now >= s.sanctuaryExpiresAtMs)
            { changed = true; s.holyKnightTurns = 0; s.holyKnightRecoveryLock = false; s.sanctuaryExpiresAtMs = s.sanctuaryNextHealAtMs = 0; }
            if (s.nextPassiveAtMs > 0 && now >= s.nextPassiveAtMs)
            { changed = true; s.nextPassiveAtMs += 30000; AdvanceRealtimePassives(actor, systems, now); }
            if (systems?.TurnGenerator?.IsGameOver == true) break;
        }
        if (changed) realtimeScheduleDirty = true;
    }

    static bool Expire(ref int counter, ref long deadline, long now)
    {
        if (deadline <= 0 || now < deadline) return false;
        deadline = 0; counter = 0; return true;
    }

    static void AdvanceRealtimePassives(Status actor, GameSystems systems, long now)
    {
        var s = actor.Special;
        SpecialAbilitySystem.ProcessRealtimePassive(actor, realtimeActorBuffer);
        s.ninjaCharge = now - s.lastAttackAtMs >= 30000 ? Math.Min(5, s.ninjaCharge + 1) : 0;
        if (HasAbility(actor, UnitSpecialSkill.PriestPurification))
            foreach (var target in realtimeActorBuffer)
                if (target != null && target.IsAlive && OrdinaryUnit(target)
                    && Distance3D(actor.transform.position, target.transform.position) <= 1)
                    target.ApplyHeal(FractionOfMaximum(target, SpecialSkillDefinition.PriestAuraFraction));
        if (UsesCrossbowMagazine(actor)) OnCrossbowOwnerTurnStart(actor, 1);
        if (HasAbility(actor, UnitSpecialSkill.LifeBomb))
        {
            s.bomberIdleTurns = s.dealtDamage ? 0 : Math.Min(SpecialSkillDefinition.BomberIdleLimit, s.bomberIdleTurns + 1);
            s.dealtDamage = false;
            if (s.bomberIdleTurns >= SpecialSkillDefinition.BomberIdleLimit) ExplodeIdleBomber(actor, systems);
        }
    }
}
