#if UNITY_EDITOR
using System;
using UnityEngine;

/// <summary>Native production clock tests with synthetic fixture actors; not balance match evidence.</summary>
public static class CombatV03RecoveryTests
{
    static int checks;
    static void Check(bool ok, string message)
    { if (!ok) throw new InvalidOperationException("[CombatV03Recovery] FAIL " + message); checks++; Debug.Log("[CombatV03Recovery] PASS " + message); }
    public static void Run(TurnGenerator turn)
    {
        checks = 0;
        var settings = ScriptableObject.CreateInstance<SimultaneousSettings>();
        var root = new GameObject("Combat v0.3 recovery fixtures");
        var data = ScriptableObject.CreateInstance<UnitData>();
        try
        {
            settings.individualFatigue = settings.nonCombatRecovery = settings.passiveSouls = true;
            var faction = root.AddComponent<FactionState>();
            faction.PlayerNation = Child(root, "Player nation").AddComponent<NationState>();
            faction.EnemyNation = Child(root, "Enemy nation").AddComponent<NationState>();
            var rewards = CampaignRewards.Start(); rewards.player.souls = rewards.enemy.souls = 0;
            typeof(FactionState).GetProperty("Rewards").SetValue(faction, rewards);
            var game = new GameSystems { FactionState = faction };
            faction.SetAP(Team.Player, 0);
            var slicedAP = new SimultaneousResourceRules();
            for (int step = 0; step < 10; step++) slicedAP.Tick(game, settings, .1);
            Check(faction.GetAP(Team.Player) == 2, "C07 ten0.1second slices grant exactly twoAP atone second");
            slicedAP.Tick(game, settings, .0001);
            Check(faction.GetAP(Team.Player) == 2, "C07 fractional precision never duplicates AP recovery");
            var a = Actor(root, "A", Kind.Knight); var b = Actor(root, "B", Kind.Knight);
            var resources = new SimultaneousResourceRules();
            resources.Tick(game, settings, .1); a.Fatigue = 1; resources.NotifyFatigueAdded(a, 0, .1, settings);
            resources.Tick(game, settings, 4.8); b.Fatigue = 1; resources.NotifyFatigueAdded(b, 0, 4.9, settings);
            a.Fatigue = 2; resources.NotifyFatigueAdded(a, 1, 4.9, settings);
            resources.Tick(game, settings, .2);
            Check(a.Fatigue == 1 && b.Fatigue == 1 && Near(resources.FatigueRecoveryRemaining(b), 4.8), "C08 independent first deadlines; additional action does not restart clock");
            resources.Tick(game, settings, 4.8);
            Check(a.Fatigue == 1 && b.Fatigue == 0, "C08 B recovers at9.9; A next recovery remains10.1");
            var savedResources = resources.Capture();
            var restoredResources = new SimultaneousResourceRules(); restoredResources.Restore(savedResources);
            Check(Near(restoredResources.FatigueRecoveryRemaining(a), .2) && restoredResources.Capture().fatigueClocks.Count == 1, "C13 saved fatigue remaining survives immediate recapture");
            restoredResources.Tick(game, settings, .2); Check(a.Fatigue == 0, "C08 no stored excess recovery after fatigue reaches zero");
            var lifeFatigue = new SimultaneousResourceRules(); a.Fatigue = 1;
            lifeFatigue.NotifyFatigueAdded(a, 0, 0, settings);
            a.RestoreReflectionLifeId(Guid.NewGuid().ToString("N"));
            Check(lifeFatigue.Capture().fatigueClocks.Count == 0, "C13 previous-life fatigue clock is not saved for recycled Status");
            lifeFatigue.Tick(game, settings, 5);
            Check(a.Fatigue == 1, "C08 previous-life fatigue clock cannot recover a new life");
            var recovery = new SimultaneousRecoveryRules();
            data.kind = Kind.Knight; data.baseBarrier = 5;
            a.GrowthData = data; a.MaxHP = 7; a.HP = 3; a.Barrier = 0;
            recovery.RegisterActor(a, settings);
            recovery.Tick(game, settings, 14.99, _ => false);
            Check(a.HP == 3 && a.Barrier == 0, "C15 no premature recovery");
            recovery.Tick(game, settings, .01, _ => false);
            Check(a.Barrier == 1 && a.HP == 3, "C15 barrier restores at15 seconds even below full HP");
            recovery.Tick(game, settings, 5, _ => false);
            Check(a.HP == 4, "C15 HP7 restores minimum one at20 seconds");
            recovery.ResetQuiet(a, settings);
            Check(Near(recovery.HPRecoveryRemaining(a), 20) && Near(recovery.BarrierRecoveryRemaining(a), 15), "C15 actual loss or hostile acceptance resets both clocks");
            var recoveredSave = recovery.Capture();
            var recoveredLoad = new SimultaneousRecoveryRules(); recoveredLoad.Restore(recoveredSave);
            Check(recoveredLoad.Capture().actors.Count == recoveredSave.actors.Count, "C13 recovery immediate save/load retains unbound IDs");
            recoveredLoad.Tick(game, settings, 20, _ => true);
            Check(a.HP == 4, "C15 windup suppresses natural healing");
            a.Special.holyKnightRecoveryLock = true; recovery.ResetQuiet(a, settings);
            recovery.Tick(game, settings, 20, _ => false);
            Check(a.HP == 4, "C15 special recovery lock respected");
            a.Special.holyKnightRecoveryLock = false;
            var pooled = Actor(root, "Recycled actor", Kind.Knight); pooled.HP = 5;
            var lifeRecovery = new SimultaneousRecoveryRules(); lifeRecovery.RegisterActor(pooled, settings);
            lifeRecovery.Tick(game, settings, 10, _ => false);
            string previousLife = pooled.ReflectionLifeId;
            pooled.RestoreReflectionLifeId(Guid.NewGuid().ToString("N")); lifeRecovery.RegisterActor(pooled, settings);
            lifeRecovery.Tick(game, settings, 10, _ => false);
            Check(pooled.HP == 5 && Near(lifeRecovery.HPRecoveryRemaining(pooled), 10)
                && !lifeRecovery.Capture().actors.Exists(clock => clock.actor == previousLife), "C15 recycled Status starts a new quiet clock and discards the previous life");
            var crystal = Actor(root, "Crystal", Kind.Crystal);
            var boss = Actor(root, "Wild boss", Kind.Knight); boss.isWildBoss = true;
            var third = Actor(root, "Third faction", Kind.Knight); third.team = Team.Obstacle;
            Check(!SimultaneousRecoveryRules.Eligible(crystal) && !SimultaneousRecoveryRules.Eligible(boss) && !SimultaneousRecoveryRules.Eligible(third), "C16 objectives, wild bosses and third faction excluded");
            var souls = new SimultaneousRecoveryRules();
            souls.Tick(game, settings, 89.99, _ => false);
            Check(rewards.player.souls == 0 && rewards.enemy.souls == 0, "C17 no soul before90seconds");
            souls.Tick(game, settings, .01, _ => false);
            Check(rewards.player.souls == 1 && rewards.enemy.souls == 1, "C17 symmetric90second supply");
            var soulSnapshot = souls.Capture(); var soulReload = new SimultaneousRecoveryRules(); soulReload.Restore(soulSnapshot);
            soulReload.Tick(game, settings, 180, _ => false);
            Check(rewards.player.souls == 3 && rewards.enemy.souls == 3, "C17 saved clock pays180/270once each");
            rewards.player.souls = rewards.enemy.souls = rewards.settings.soulCap;
            soulReload.Tick(game, settings, 90, _ => false);
            Check(rewards.player.souls == rewards.settings.soulCap && rewards.enemy.souls == rewards.settings.soulCap, "C17 soul cap cannot overflow");
            var bad = new SimultaneousRecoveryRules.Snapshot { soulRemaining = double.NaN };
            Check(!bad.Valid, "C13 nonfinite recovery save rejected");
            if (turn?.Simultaneous?.Settings.nonCombatRecovery == true)
            {
                var live = turn.Simultaneous.Recovery;
                var liveBefore = live.Capture();
                try
                {
                live.RegisterActor(a, turn.Simultaneous.Settings);
                var diagnostic = live.Capture();
                foreach (var timer in diagnostic.actors)
                    if (timer.actor == a.ReflectionLifeId) { timer.hpRemaining = 12; timer.barrierRemaining = 8; }
                live.Restore(diagnostic); live.Tick(game, turn.Simultaneous.Settings, 0, _ => false);
                double before = live.HPRecoveryRemaining(a);
                a.ShieldTurns = 1;
                SpecialSkillRuntime.ApplyHpChange(b, a, 1, HpChangeKind.NormalDamage);
                Check(Near(live.HPRecoveryRemaining(a), before), "C15 zero-loss shield hit keeps clock");
                a.ShieldTurns = 0; a.Barrier = 1;
                SpecialSkillRuntime.ApplyHpChange(b, a, 1, HpChangeKind.NormalDamage);
                Check(Near(live.HPRecoveryRemaining(a), turn.Simultaneous.Settings.hpQuietSeconds), "C15 real barrier-loss notification resets runtime clock");
                }
                finally { live.Restore(liveBefore); }
            }
        }
        finally { UnityEngine.Object.DestroyImmediate(root); UnityEngine.Object.DestroyImmediate(data); UnityEngine.Object.DestroyImmediate(settings); }
        Debug.Log("[CombatV03Recovery] COMPLETE checks=" + checks);
    }
    static bool Near(double a, double b) => Math.Abs(a - b) < .0001;
    static GameObject Child(GameObject root, string name) { var child = new GameObject(name); child.transform.SetParent(root.transform); return child; }
    static Status Actor(GameObject root, string name, Kind kind)
    { var actor = Child(root, name).AddComponent<Status>(); actor.team = Team.Player; actor.type = Type.Unit; actor.kind = kind; actor.MaxHP = 10; actor.HP = 10; return actor; }
}
#endif
