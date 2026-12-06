#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;

/// <summary>Controlled native clocks and commands. The boundary placement is artificial; these are not balance matches.</summary>
public static class CombatV03BoundaryContracts
{
    const BindingFlags Hidden=BindingFlags.Instance|BindingFlags.NonPublic;
    static int checks;
    static void Check(bool ok,string label)
    { if(!ok)throw new InvalidOperationException("[CombatV03Boundary] FAIL "+label);checks++;Debug.Log("[CombatV03Boundary] PASS "+label); }
    public static void Run(TurnGenerator turn)
    {
        checks=0;
        Check(turn?.Simultaneous?.CombatV03==true&&!turn.Simultaneous.Paused,"live P0/P1 profile required");
        using(var fixture=new Fixture(turn))
        {
            Identity(fixture);Visibility(fixture);LowFrameRate(fixture);CrossRound(fixture);Summoning(fixture);V15Compatibility(turn);
        }
        Debug.Log("[CombatV03Boundary] COMPLETE checks="+checks);
    }
    static void Identity(Fixture f)
    {
        var actor=f.Actor;var target=f.Target;var clock=f.Clock;
        foreach(string change in new[]{"target-life","actor-life","target-team","actor-team"})
        {
            f.Ready();int hp=target.HP,fatigue=actor.Fatigue;int playerAP=f.Game.FactionState.PlayerAP.Current,enemyAP=f.Game.FactionState.EnemyAP.Current;
            int callbacks=0;bool? outcome=null;
            Check(clock.TryStartAttack(actor,target,out var reason,ok=>{callbacks++;outcome=ok;}),"C03 identity fixture accepted "+change+": "+reason);
            string actorId=actor.ReflectionLifeId,targetId=target.ReflectionLifeId;
            if(change=="target-life")target.RestoreReflectionLifeId(Guid.NewGuid().ToString("N"));
            if(change=="actor-life")actor.RestoreReflectionLifeId(Guid.NewGuid().ToString("N"));
            if(change=="target-team")target.team=Team.Player;
            if(change=="actor-team")actor.team=Team.Enemy;
            Check(clock.ReservedAP(Team.Player)==f.Quote,"C05 reservation remains charged to original faction "+change);
            clock.Tick(.01,null);
            Check(!clock.IsWindingUp(actor)&&clock.ReservedAP(Team.Player)==0&&callbacks==1&&outcome==false
                &&target.HP==hp&&actor.Fatigue==fatigue&&f.Game.FactionState.PlayerAP.Current==playerAP&&f.Game.FactionState.EnemyAP.Current==enemyAP,
                "C03 new life or faction cannot inherit an accepted attack "+change);
            actor.team=Team.Player;target.team=Team.Enemy;actor.RestoreReflectionLifeId(actorId);target.RestoreReflectionLifeId(targetId);
        }
    }
    static void Visibility(Fixture f)
    {
        f.Ready();var visible=(HashSet<Vector3Int>)f.Game.VisionGenerator.PlayerVisionBox;
        int hp=f.Target.HP,ap=f.Game.FactionState.PlayerAP.Current,fatigue=f.Actor.Fatigue;int callbacks=0;
        Check(f.Clock.TryStartAttack(f.Actor,f.Target,out _,ok=>{Check(!ok,"C03 lost-vision callback reports cancellation");callbacks++;}),"C03 visible target starts windup");
        var saved=new HashSet<Vector3Int>(visible);visible.Clear();
        try
        {
            Check(!f.Game.VisionGenerator.IsActorVisibleTo(Team.Player,f.Target),"C03 fixture loses logical vision without moving target");
            f.Clock.Tick(f.Clock.Settings.normalAttackWindupSeconds+.01,null);
            Check(callbacks==1&&f.Target.HP==hp&&f.Actor.Fatigue==fatigue&&f.Game.FactionState.PlayerAP.Current==ap
                &&f.Clock.ReservedAP(Team.Player)==0,"C03 lost vision cancels with no damage, AP or fatigue payment");
        }
        finally{visible.Clear();visible.UnionWith(saved);f.Game.VisionGenerator.MarkVisionDirty();f.Game.RefreshVision();}
    }
    static void LowFrameRate(Fixture f)
    {
        foreach(double step in new[]{.2,1.0})
        {
            f.Ready();int callbacks=0;long hits=f.Clock.AttacksResolved;
            Check(f.Clock.TryStartAttack(f.Actor,f.Target,out _,ok=>{if(ok)callbacks++;}),"C06 low-FPS command accepted step="+step);
            double total=0;
            while(total<f.Clock.Settings.normalAttackWindupSeconds+.02){f.Clock.Tick(step,null);total+=step;}
            f.Clock.Tick(0,null);
            Check(callbacks==1&&f.Clock.AttacksResolved==hits+1&&!f.Clock.IsWindingUp(f.Actor)&&f.Clock.ReservedAP(Team.Player)==0,
                "C06 one hit and one settlement at "+step+" second frames");
        }
    }
    static void CrossRound(Fixture f)
    {
        f.Ready();
        Check(f.Turn.Context.Turn%5!=4,"C06 isolated cross-round fixture avoids a reward modal");
        var roundElapsed=typeof(SimultaneousRuntime).GetField("roundElapsed",Hidden);
        // Position only the phase, then let the actual runtime execute owner end/start and the outstanding command.
        double before=f.Clock.Settings.normalAttackWindupSeconds*.5;
        roundElapsed.SetValue(f.Clock,f.Clock.Settings.roundSeconds-before);
        int round=f.Turn.Context.Turn,callbacks=0;long hits=f.Clock.AttacksResolved;
        Check(f.Clock.TryStartAttack(f.Actor,f.Target,out _,ok=>{if(ok)callbacks++;}),"C06 boundary-crossing command accepted");
        f.Clock.Tick(f.Clock.Settings.normalAttackWindupSeconds+.1,null);
        Check(f.Turn.Context.Turn==round+1&&f.Clock.IsWindingUp(f.Actor)&&callbacks==0,"C06 common round preserves an in-flight attack");
        f.Clock.Tick(0,null);
        Check(callbacks==1&&f.Clock.AttacksResolved==hits+1&&!f.Clock.IsWindingUp(f.Actor)&&f.Clock.ReservedAP(Team.Player)==0,
            "C06 backlog resolves boundary-crossing command exactly once");
    }
    static void Summoning(Fixture f)
    {
        var game=f.Game;var clock=f.Clock;var summon=game.SummonSystem;var data=game.UnitSetting.UnitDataMap[Kind.Scout];
        foreach(var team in new[]{Team.Player,Team.Enemy})
        {
            f.Ready();var nation=game.FactionState.GetNation(team);string original=JsonUtility.ToJson(nation);
            int souls=summon.Rewards.Account(team).souls;var summonState=summon.CaptureTurnRules();
            var born=new List<Status>();
            try
            {
                clock.Settings.summonPolicy=SimultaneousSummonPolicy.DoubleAPUnlimited;
                summon.RestoreTurnRules(new SummonTurnRules.Snapshot());
                var r=game.FactionState.GetResources(team);r.Wood=r.Stone=r.Iron=r.MagicOre=r.Water=r.Bread=10000;r.Citizen=100;
                game.FactionState.UpdateCitizenAPBonus(team);game.FactionState.SetAP(team,APSystem.MaximumAP);
                summon.Rewards.Account(team).souls=summon.Rewards.settings.soulCap;
                var cells=summon.AIGetSummonablePositions(team);
                Check(cells.Count>=2,"C09 native home territory has two legal summon cells "+team);
                int effective=summon.SummonAPCost(data);
                Check(effective==data.costAP*2,"C09 effective summon price is doubled "+team);
                for(int i=0;i<2;i++)
                {
                    var prior=new HashSet<Status>(f.Actors(team));int ap=game.FactionState.GetAPData(team).Current;int stock=summon.Rewards.Account(team).souls;
                    Check(summon.AISummonUnit(cells[i],data,team),"C09 unlimited native summon "+team+" #"+(i+1));
                    var actor=f.Actors(team).First(a=>!prior.Contains(a));born.Add(actor);
                    Check(game.FactionState.GetAPData(team).Current==ap-effective&&summon.Rewards.Account(team).souls==stock-summon.Rewards.Cost(data),
                        "C09 successful summon settles AP and souls once "+team+" #"+(i+1));
                }
                var newborn=born[0];var target=team==Team.Player?f.Target:f.Actor;
                Check(SummonTurnRules.AttackLocked(newborn)&&SummonTurnRules.ModeBlocked(newborn,false)
                    &&SummonTurnRules.DamageBlocked(newborn,target,HpChangeCause.Skill)&&SummonTurnRules.DamageBlocked(newborn,target,HpChangeCause.Counter),
                    "C09 newborn lock covers normal, skill and counter damage "+team);
                Check(!SummonTurnRules.SkillBlocked(newborn,new SkillData{Target=SkillTarget.AllySingle,InflictDebuff=StatusEffectType.None,GrantBuff=BuffType.None}),"C09 purely allied support remains available "+team);
                double wait=clock.Settings.summonAttackLockSeconds;
                clock.Tick(wait-.001,null);
                Check(SummonTurnRules.AttackLocked(newborn),"C09 lock remains before configured deadline "+team);
                clock.Tick(.001,null);
                Check(!SummonTurnRules.AttackLocked(newborn)&&!SummonTurnRules.ModeBlocked(newborn,false)
                    &&!SummonTurnRules.DamageBlocked(newborn,target,HpChangeCause.Skill)&&!SummonTurnRules.DamageBlocked(newborn,target,HpChangeCause.Counter),
                    "C09 exact configured deadline releases attacks "+team);
                int beforeAP=game.FactionState.GetAPData(team).Current,beforeSouls=summon.Rewards.Account(team).souls;
                string beforeResources=JsonUtility.ToJson(game.FactionState.GetResources(team));
                Check(!summon.AISummonUnit(cells[0],data,team)&&game.FactionState.GetAPData(team).Current==beforeAP
                    &&summon.Rewards.Account(team).souls==beforeSouls&&beforeResources==JsonUtility.ToJson(game.FactionState.GetResources(team)),
                    "C09 occupied cell failure has no partial payment "+team);
            }
            finally
            {
                foreach(var actor in born)f.DestroySpawn(actor);
                JsonUtility.FromJsonOverwrite(original,nation);summon.Rewards.Account(team).souls=souls;summon.RestoreTurnRules(summonState);
                game.MoveGenerator.UnitPointCore();game.RefreshVision();
            }
        }
    }
    static void V15Compatibility(TurnGenerator turn)
    {
        // These are the actual pre-v0.3 serialized setting fields, deliberately missing all new fields.
        const string v02="{\"enabled\":true,\"roundSeconds\":30,\"aiActionIntervalSeconds\":0.75,\"aiReactionDelaySeconds\":0.75,\"unitActionIntervalSeconds\":0.4,\"apPerSecond\":2,\"fatigueMaximum\":3,\"fatigueRecoverySeconds\":5,\"summonPolicy\":0,\"summonCooldownSeconds\":15,\"summonAttackLockSeconds\":15}";
        var old=new SaveSystem.GameSaveData{Version=15,SchemaVersion=15,Turn=3,ThreatLevel=1,HasSimultaneousMode=true,
            Simultaneous=new SimultaneousRuntime.Snapshot{settingsJson=v02,round=3,elapsed=67,roundElapsed=7,resources=new SimultaneousResourceRules.Snapshot{apFraction=.25,fatigueFraction=2.5}}};
        var migrated=(SaveSystem.GameSaveData)typeof(SaveSystem).GetMethod("RunMigrations",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{JsonUtility.FromJson<SaveSystem.GameSaveData>(JsonUtility.ToJson(old))});
        Check(migrated.Version==SaveSystem.CurrentSaveVersion&&migrated.HasSimultaneousMode&&migrated.Simultaneous.Valid(3),"C13 v15 simultaneous marker and settings snapshot migrate intact");
        var roundTrip=JsonUtility.FromJson<SaveSystem.GameSaveData>(JsonUtility.ToJson(migrated));
        Check(roundTrip.HasSimultaneousMode&&roundTrip.Simultaneous.Valid(3)&&Math.Abs(roundTrip.Simultaneous.resources.apFraction-.25)<1e-8,
            "C13 current JSON round trip retains old fractional clocks");
        var go=new GameObject("Inactive v15 mode restore fixture");go.SetActive(false);var owner=go.AddComponent<TurnGenerator>();
        try
        {
            owner.ConfigureSimultaneous(roundTrip.Simultaneous);
            var restored=owner.Simultaneous;
            Check(restored.Enabled&&!restored.CombatV03&&!restored.Settings.individualFatigue&&!restored.Settings.nonCombatRecovery
                &&restored.Settings.summonPolicy==SimultaneousSummonPolicy.Cooldown&&restored.Settings.summonAttackLockSeconds==15,
                "C13 restoring v15 cannot silently select current v0.3 rules");
            var legacy=JsonUtility.FromJson<SaveSystem.GameSaveData>(JsonUtility.ToJson(new SaveSystem.GameSaveData{HasSimultaneousMode=false,Simultaneous=null}));
            Check(!legacy.HasSimultaneousMode,"C13 JsonUtility null nested object never invents a mode-presence flag");
            owner.ConfigureSimultaneous(legacy.HasSimultaneousMode?legacy.Simultaneous:null,legacy:!legacy.HasSimultaneousMode);
            Check(!owner.Simultaneous.Enabled,"C13 explicit legacy presence flag preserves old turn mode after JSON");
        }
        finally{UnityEngine.Object.DestroyImmediate(go);}
    }
    sealed class Fixture:IDisposable
    {
        public readonly TurnGenerator Turn;public GameSystems Game=>Turn.Systems;public SimultaneousRuntime Clock=>Turn.Simultaneous;
        public readonly Status Actor,Target;public int Quote=>Game.APSystem.CalcAttackCostPreview(Actor,Actor.Fatigue,false);
        readonly UnitData data;readonly BoardActionProfile pattern;readonly List<GameObject> objects=new List<GameObject>();
        readonly string settings;readonly Status oldSelection;readonly int oldPlayerAP,oldEnemyAP;
        public Fixture(TurnGenerator turn)
        {
            Turn=turn;settings=JsonUtility.ToJson(Clock.Settings);oldSelection=turn.Context.SelectUnit;
            oldPlayerAP=Game.FactionState.PlayerAP.Current;oldEnemyAP=Game.FactionState.EnemyAP.Current;
            Clock.Settings.aiActionIntervalSeconds=Clock.Settings.aiReactionDelaySeconds=60;Game.AICommander?.StopSimultaneous();
            pattern=ScriptableObject.CreateInstance<BoardActionProfile>();pattern.actionType=ActorActionType.All;
            pattern.attack.useCustom=pattern.movement.useCustom=pattern.vision.useCustom=true;
            pattern.attack.directionIndependent=pattern.movement.directionIndependent=pattern.vision.directionIndependent=true;
            for(int x=0;x<8;x++)for(int z=0;z<8;z++)if(x!=3||z!=3){pattern.attack.SetCell(x,z,true);pattern.movement.SetCell(x,z,true);pattern.vision.SetCell(x,z,true);}
            data=UnityEngine.Object.Instantiate(Game.UnitSetting.UnitDataMap[Kind.Knight]);data.actionProfile=pattern;data.upkeepExempt=true;
            data.specialSkill=null;data.useAuthoredAbilities=true;data.authoredPassive=PassiveSkill.None;data.authoredSpecialAbility=SpecialAbility.None;data.authoredSkillId=-1;
            Game.MoveGenerator.UnitPointCore();Vector3 a=default,b=default;bool found=false;
            foreach(var point in Game.MapCreate.SetPos)
            {
                if(Game.MoveGenerator.IsOccupied(Game.MoveGenerator.Cell(point)))continue;
                if(!Game.MapCreate.TryGetHeight((int)point.x+1,(int)point.z,out float y)||y!=point.y)continue;
                var next=new Vector3(point.x+1,y,point.z);
                if(Game.MoveGenerator.IsOccupied(Game.MoveGenerator.Cell(next))||!Game.MapCreate.CanTraverse(point,next)||!Game.MapCreate.Environment.HasClearVision(point,next))continue;
                a=point;b=next;found=true;break;
            }
            Check(found,"native fixture has two free same-height cells");
            Actor=Create("boundary source",Team.Player,a);Target=Create("boundary target",Team.Enemy,b);Ready();
        }
        Status Create(string name,Team team,Vector3 point)
        {
            var go=new GameObject(name);objects.Add(go);go.transform.SetParent(team==Team.Player?Game.UnitSetting.PlayerUnit:Game.UnitSetting.EnemyUnit);go.transform.position=point;
            var actor=go.AddComponent<Status>();UnitRegistry.Instance?.Unregister(actor);actor.team=team;actor.kind=data.kind;actor.type=Type.Unit;actor.direction=Direction.N;
            data.ApplyToStatus(actor,1);data.InitializeAbilities(actor);actor.Barrier=0;
            actor.Special.scoutFreeAttackUsed=actor.Special.scoutFreeMoveUsed=true;
            actor.Special.scoutAttackUsedScope=actor.Special.scoutMoveUsedScope=AbilityResetScope.Lifetime;
            UnitRegistry.Instance?.Register(actor);CombatRegistry.Register(actor);return actor;
        }
        public void Ready()
        {
            Clock.CancelAttack(Actor);Clock.CancelAttack(Target);Clock.Tick(Clock.Settings.normalAttackCycleSeconds+Clock.Settings.unitActionIntervalSeconds+.01,null);
            Actor.HP=Actor.MaxHP;Target.HP=Target.MaxHP;Actor.Barrier=Target.Barrier=0;Actor.Fatigue=Target.Fatigue=0;
            Game.FactionState.SetAP(Team.Player,30);Game.FactionState.SetAP(Team.Enemy,30);
            Clock.Resources.Restore(new SimultaneousResourceRules.Snapshot());Game.VisionGenerator.MarkVisionDirty();Game.RefreshVision();
        }
        public Status[] Actors(Team team)=>(team==Team.Player?Game.UnitSetting.PlayerUnit:Game.UnitSetting.EnemyUnit).GetComponentsInChildren<Status>();
        public void DestroySpawn(Status actor)
        {
            if(actor==null)return;Clock.CancelAttack(actor);UnitRegistry.Instance?.Unregister(actor);
            var root=(GameObject)typeof(Status).GetField("runtimeSpawnRoot",Hidden).GetValue(actor);
            UnityEngine.Object.DestroyImmediate(root!=null?root:actor.gameObject);
        }
        public void Dispose()
        {
            foreach(var go in objects)if(go!=null){Clock.CancelAttack(go.GetComponent<Status>());UnityEngine.Object.DestroyImmediate(go);}
            JsonUtility.FromJsonOverwrite(settings,Clock.Settings);Turn.Context.SelectUnit=oldSelection;
            Game.FactionState.SetAP(Team.Player,oldPlayerAP);Game.FactionState.SetAP(Team.Enemy,oldEnemyAP);
            UnityEngine.Object.DestroyImmediate(data);UnityEngine.Object.DestroyImmediate(pattern);Game.MoveGenerator.UnitPointCore();Game.RefreshVision();
        }
    }
}
#endif
