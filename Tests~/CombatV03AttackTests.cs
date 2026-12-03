#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Native Play Mode commands through the production queue, AP account and BattleSystem.</summary>
public static class CombatV03AttackTests
{
    static int checks;
    static void Check(bool pass,string label)
    { if(!pass) throw new InvalidOperationException("[CombatV03Attack] FAIL "+label); checks++; Debug.Log("[CombatV03Attack] PASS "+label); }
    public static void Run(TurnGenerator turn)
    {
        var live=turn.Simultaneous; var game=turn.Systems;
        Check(live.CombatV03,"P0 profile captured");
        live.Settings.aiReactionDelaySeconds=60; live.Settings.aiActionIntervalSeconds=60;
        game.AICommander?.StopSimultaneous();
        live.Resources.Restore(new SimultaneousResourceRules.Snapshot()); // Controlled AP phase for exact deadline assertions.
        var profile=ScriptableObject.CreateInstance<BoardActionProfile>();
        profile.actionType=ActorActionType.All;
        profile.attack.useCustom=true; profile.attack.directionIndependent=true;
        profile.movement.useCustom=true; profile.movement.directionIndependent=true;
        profile.vision.useCustom=true; profile.vision.directionIndependent=true;
        for(int x=0;x<8;x++) for(int z=0;z<8;z++) if(x!=3 || z!=3) { profile.attack.SetCell(x,z,true);profile.movement.SetCell(x,z,true);profile.vision.SetCell(x,z,true); }
        var data=ScriptableObject.CreateInstance<UnitData>(); data.kind=Kind.Knight;data.actionProfile=profile;
        var objects=new List<GameObject>();
        int oldAP=game.FactionState.GetAPData(Team.Player).Current;
        Status selected=turn.Context.SelectUnit;
        try
        {
            Vector3 a=default,b=default; bool found=false;
            foreach(var p in game.MapCreate.SetPos)
            {
                if(game.MapCreate.TryGetHeight((int)p.x+1,(int)p.z,out float y) && y==p.y
                    && game.MapCreate.CanTraverse(p,new Vector3(p.x+1,y,p.z)))
                { a=p;b=new Vector3(p.x+1,y,p.z);found=true;break; }
            }
            Check(found,"fixture uses real same-height terrain");
            var actor=Actor("V03 source",Team.Player,a,game.UnitSetting.PlayerUnit,data,objects);
            var other=Actor("V03 other",Team.Player,a+Vector3.forward,game.UnitSetting.PlayerUnit,data,objects);
            var target=Actor("V03 target",Team.Enemy,b,game.UnitSetting.EnemyUnit,data,objects);
            game.VisionGenerator.MarkVisionDirty();game.RefreshVision();
            var move=(PlayerMove)turn.CurrentState;move.SelectedUnit=actor;turn.Context.SelectUnit=actor;
            game.UnitClick.UC(move,turn,game.AttackGenerator);
            game.FactionState.SetAP(Team.Player,30);
            int hp=target.HP;
            Check(live.CanAct(actor,out var unavailable),"fixture actor ready: "+unavailable);
            Check(SpecialSkillRuntime.CanNormalAttackTarget(actor,target),"fixture normal target eligibility");
            Check(game.VisionGenerator.IsActorVisibleTo(Team.Player,target),"fixture target visible");
            Check(AttackPatterns.CanAttack(actor,actor.direction,1,0),"fixture authored attack mask");
            Check(game.MapCreate.CanAttackAcrossTerrain(actor,target.transform.position),"fixture attack terrain");
            Check(game.UnitClick.TryPlayerNormalAttack(target),"C01 real player command accepted");
            Check(target.HP==hp && actor.Fatigue==0 && live.ReservedAP(Team.Player)==3 && game.FactionState.PlayerAP.Current==30
                && game.FactionState.GetAP(Team.Player)==27,"C05 AP reserved once without early damage or debit");
            Check(!live.CanSave && !live.CanAct(actor,out _) && live.CanAct(other,out _),"C04/C13 windup blocks only actor and checkpoints");
            live.Tick(.59,null);Check(target.HP==hp,"C01 no hit before 0.6 seconds");
            live.Tick(.011,null);
            Check(target.HP<hp && actor.Fatigue==1 && live.ReservedAP(Team.Player)==0 && game.FactionState.PlayerAP.Current==27,
                $"C01/C14 normal resolver hits and settles quote exactly once (hp={target.HP}/{hp},fat={actor.Fatigue},rawAP={game.FactionState.PlayerAP.Current},reserved={live.ReservedAP(Team.Player)},outcome={live.LastAttackOutcome},elapsed={live.Elapsed})");
            Check(!live.TryStartAttack(actor,target,out _) && live.AttacksResolved==1,"C01 cycle blocks repeated start");
            live.Tick(.401,null);Check(live.CanAct(actor,out _) && live.AttackCooldownRemaining(actor)>.1,"C04 move and attack clocks separate");
            live.Tick(.201,null);
            hp=target.HP;int fat=actor.Fatigue;
            Check(live.TryStartAttack(actor,target,out _),"C02 second attack starts after cycle");
            target.transform.position=new Vector3(-100,0,-100);game.RefreshVision();
            live.Tick(.601,null);
            Check(target.HP==hp && actor.Fatigue==fat && live.ReservedAP(Team.Player)==0 && live.AttackCooldownRemaining(actor)>.4,
                "C02 out-of-range target cancels without fatigue or AP settlement, retains cycle");
            target.transform.position=b;game.RefreshVision();live.Tick(.601,null);
            Check(live.TryStartAttack(actor,target,out _),"C03 new windup after missed cycle");
            // Same target moves to another legal, visible authored attack cell.
            target.transform.position=a+Vector3.forward;game.RefreshVision();hp=target.HP;
            live.Tick(.601,null);Check(target.HP<hp,"C03 same target followed within legal mask");
            live.Tick(.601,null);target.transform.position=b;game.RefreshVision();fat=actor.Fatigue;
            Check(live.TryStartAttack(actor,target,out _),"forced movement fixture starts");
            actor.transform.position=a+Vector3.back;live.Tick(.01,null);
            Check(!live.IsWindingUp(actor) && actor.Fatigue==fat && live.ReservedAP(Team.Player)==0,"C03 forced actor movement interrupts");
            actor.transform.position=a;game.RefreshVision();live.Tick(1.201,null);
            game.FactionState.SetAP(Team.Player,6);actor.Fatigue=0;other.Fatigue=0;
            Check(live.TryStartAttack(actor,target,out _) && live.TryStartAttack(other,target,out _),"C05 separate actors reserve faction AP");
            Check(live.AvailableAP(Team.Player)==0 && !game.APSystem.CanUseSkill(Team.Player,1),"C05 other actions cannot spend reserved AP");
            Check(live.CancelAttack(actor) && live.AvailableAP(Team.Player)==3 && actor.Fatigue==0,"C02 explicit cancellation releases exact quote");
            live.CancelAttack(other);live.Tick(1.201,null);
            game.FactionState.SetAP(Team.Player,30);
            Check(live.TryStartAttack(actor,target,out _),"death fixture starts");target.HP=0;live.Tick(.01,null);
            Check(!live.IsWindingUp(actor) && live.ReservedAP(Team.Player)==0,"C03 dead target releases reservation");target.HP=target.MaxHP;
            live.Tick(1.201,null);game.RefreshVision();
            Check(live.TryStartAttack(actor,target,out _),"pause fixture starts");
            double elapsed=live.Elapsed;Time.timeScale=0;live.Tick(5,null);Time.timeScale=1;
            Check(live.Elapsed==elapsed && live.IsWindingUp(actor),"C06 pause freezes windup");
            hp=target.HP;live.Tick(1,null);
            Check(target.HP<hp && !live.IsWindingUp(actor),"C06 one-second frame resolves exactly once");
            live.Tick(1.201,null);
            var saved=live.Capture();
            Check(saved.Valid(turn.Context.Turn) && saved.attackCooldowns.Count==0,"C13 stable clock checkpoint validates");
            for(int f=0;f<=3;f++) Check(game.APSystem.CalcAttackCostPreview(actor,f,false)==3+f,"C07 fatigue attack quote "+f);
            Check(live.AttacksStarted==live.AttacksResolved+live.AttacksCancelled && live.PendingAttacks.Count==0,"C26 no pending reservation leak");
            Check(turn.Context.SelectUnit==actor,"C18 enemy resolution preserves player selection");
        }
        finally
        {
            foreach(var obj in objects) if(obj != null) { live.CancelAttack(obj.GetComponent<Status>());UnityEngine.Object.DestroyImmediate(obj); }
            game.FactionState.SetAP(Team.Player,oldAP);turn.Context.SelectUnit=selected;
            UnityEngine.Object.DestroyImmediate(data);UnityEngine.Object.DestroyImmediate(profile);
            game.RefreshVision();
        }
        Debug.Log("[CombatV03Attack] COMPLETE checks="+checks);
    }
    static Status Actor(string name,Team team,Vector3 pos,Transform parent,UnitData data,List<GameObject> objects)
    {
        var obj=new GameObject(name);objects.Add(obj);obj.transform.SetParent(parent);obj.transform.position=pos;
        var actor=obj.AddComponent<Status>();UnitRegistry.Instance?.Unregister(actor);
        actor.team=team;actor.kind=Kind.Knight;actor.type=Type.Unit;actor.direction=Direction.N;
        actor.MaxHP=10000;actor.HP=10000;actor.ATK=20;actor.Barrier=0;actor.GrowthData=data;
        UnitRegistry.Instance?.Register(actor);CombatRegistry.Register(actor);return actor;
    }
}
#endif
