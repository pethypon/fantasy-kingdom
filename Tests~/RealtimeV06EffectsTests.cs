#if UNITY_EDITOR
using System;
using UnityEngine;

/// <summary>Deterministic timing arithmetic; this does not claim native combat or ability coverage.</summary>
public static class RealtimeV06EffectsTests
{
    static int checks;
    static void Check(bool ok, string label)
    { if (!ok) throw new InvalidOperationException("[RealtimeV06Effects] FAIL " + label); checks++; Debug.Log("[RealtimeV06Effects] PASS " + label); }
    public static void Core()
    {
        checks = 0;
        int carry = 0, total = 0;
        var expected = new[] { 2, 3, 3, 2, 3, 3 };
        for (int i = 0; i < expected.Length; i++)
        { int value = StatusEffectSystem.NextPoisonSlice(8, ref carry); Check(value == expected[i], "T15 poison slice " + i); total += value; }
        Check(total == 16 && carry == 0, "T15 poison60seconds conserves authored8x2");
        carry = 0; Check(StatusEffectSystem.NextPoisonSlice(0, ref carry) == 0, "T15 zero slice remains zero");
        Check(StatusEffectSystem.RealtimeDurationMs(new ActiveEffect(StatusEffectType.Stun, 2), 2) == 6000, "T14 stun2 means6seconds");
        Check(StatusEffectSystem.RealtimeDurationMs(new ActiveEffect(StatusEffectType.Poison, 2), 2) == 60000, "T15 poison2 means60seconds");
        Check(StatusEffectSystem.RealtimeDurationMs(new ActiveEffect(BuffType.Offensive, 2), 2) == 20000, "T14 buff2 means20seconds");
        foreach (UnitSpecialSkill skill in Enum.GetValues(typeof(UnitSpecialSkill)))
            if (skill != UnitSpecialSkill.None) Check(RealtimeAbilityRules.For(skill).IsValid, "T65 authored timing for " + skill);
        Check(RealtimeAbilityRules.For(UnitSpecialSkill.BerserkerRage).CooldownSeconds == 8, "T66 former zeroCD rage has positive8seconds");
        Check(RealtimeAbilityRules.For(UnitSpecialSkill.DragonKnightPierce).WindupSeconds == .8f, "T66 pierce warning0.8seconds");
        Check(RealtimeAbilityRules.For(UnitSpecialSkill.SpiritPurify).Lifetime && !RealtimeAbilityRules.For(UnitSpecialSkill.SpiritPurify).Hostile, "T67 lifetime support stays support");
        Check(RealtimeAbilityRules.For(UnitSpecialSkill.DeathCurse).Lifetime && RealtimeAbilityRules.For(UnitSpecialSkill.DeathCurse).Hostile, "T67 hostile lifetime classification");
        DungeonCore();
        Debug.Log("[RealtimeV06Effects] COMPLETE checks=" + checks);
    }

    static void DungeonCore()
    {
        var cycle = new RealtimeDungeonCycle(); cycle.Initialize(0);
        cycle.Accrue(119999, Team.Player, false);
        Check(!cycle.PendingCompletion && cycle.ProgressMs == 119999, "T75 no early120second dungeon reward");
        cycle.Accrue(120000, Team.Player, false);
        Check(cycle.PendingCompletion && cycle.TryClaim(Team.Player, false, out bool first) && first, "T75 first formal artifact at120seconds");
        Check(!cycle.TryClaim(Team.Player, false, out _), "T75 same completion cannot claim twice");
        int artifacts = 1, small = 0;
        for (int time = 240000; time <= 600000; time += 120000)
        {
            cycle.Accrue(time, Team.Player, false);
            Check(cycle.TryClaim(Team.Player, false, out bool artifact), "T76 cycle due at " + time);
            if (artifact) artifacts++; else small++;
        }
        Check(artifacts == 2 && small == 3 && cycle.ArtifactCredit == 3, "T76 600seconds formal2 small3 magic18");
        cycle = new RealtimeDungeonCycle(); cycle.Initialize(0);
        cycle.Accrue(60000, Team.Player, false);
        cycle.Accrue(120000, Team.None, true);
        Check(cycle.ProgressMs == 60000, "T75 contested pauses shared progress");
        cycle.Accrue(180000, Team.Enemy, false);
        Check(cycle.TryClaim(Team.Enemy, false, out bool swapped) && swapped, "T75 new controller inherits progress and credit");
        cycle = new RealtimeDungeonCycle(); cycle.Initialize(0); cycle.Accrue(120000, Team.Player, false);
        Check(!cycle.TryClaim(Team.None, false, out _) && cycle.PendingCompletion, "T77 no control preserves completion right");
        Check(cycle.TryClaim(Team.Enemy, false, out _), "T77 later solo controller claims once");
        cycle = RealtimeDungeonCycle.MigrateLegacy(5, 42);
        Check(cycle.ProgressMs == 60000 && cycle.LastAccruedAtMs == 42000 && cycle.ArtifactCredit == 0, "T86 migration ratio and no duplicate initialcredit");
        cycle = RealtimeDungeonCycle.MigrateLegacy(0, 42);
        Check(cycle.ProgressMs == 0 && !cycle.PendingCompletion, "T86 ambiguous oldzero cannot replay reward");
        var copy = JsonUtility.FromJson<RealtimeDungeonCycle>(JsonUtility.ToJson(cycle));
        Check(copy.LastAccruedAtMs == cycle.LastAccruedAtMs && copy.LastGrantedCycleId == cycle.LastGrantedCycleId, "T86 dungeon timer snapshot roundtrip");
    }
}
#endif
