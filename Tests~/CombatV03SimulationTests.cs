#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

/// <summary>Executable contracts for real-time minimax snapshots, independent of frame rate and wall time.</summary>
public static class CombatV03SimulationTests
{
    static int checks;
    static void Check(bool value,string label)
    { if(!value) throw new InvalidOperationException("[CombatV03Simulation] FAIL "+label); checks++; Debug.Log("[CombatV03Simulation] PASS "+label); }
    static bool Near(double a,double b) => Math.Abs(a-b)<.00001;
    static SimBoardState Board()
    {
        var actor=new SimUnit{Id=1,Team=Team.Enemy,Kind=Kind.Knight,Type=Type.Unit,HP=100,MaxHP=100,ATK=18,
            Position=new Vector3Int(2,0,2),Direction=Direction.N};
        var target=new SimUnit{Id=2,Team=Team.Player,Kind=Kind.Knight,Type=Type.Unit,HP=100,MaxHP=100,
            Position=new Vector3Int(2,0,3),Direction=Direction.S};
        var b=new SimBoardState{Simultaneous=true,EnemyAP=30,PlayerAP=9,EnemyAPReset=35,PlayerAPReset=35,
            NormalAttackBaseAP=3,AttackCycleSeconds=1.2,AttackWindupSeconds=.6,Units=new List<SimUnit>{actor,target},
            EnemyBuildingCounts=new Dictionary<FacilityKind,int>(),PlayerBuildingCounts=new Dictionary<FacilityKind,int>(),
            EnemyCrystalPos=new Vector3Int(-10,0,-10),PlayerCrystalPos=new Vector3Int(10,0,10),MapTiles=new HashSet<Vector3Int>()};
        for(int x=0;x<6;x++)for(int z=0;z<6;z++)b.MapTiles.Add(new Vector3Int(x,0,z));b.RebuildOccupied();return b;
    }
    static SimAction Attack(SimBoardState b) => new SimAction{Type=SimActionType.Attack,ActorTeam=Team.Enemy,UnitId=1,TargetUnitId=2,APCost=b.CalcAttackCost(b.GetUnit(1))};
    public static void Core()
    {
        checks=0;
        var b=Board(); var actor=b.GetUnit(1); var target=b.GetUnit(2);
        Check(b.ApplyAction(Attack(b)),"attack starts as a real-time reservation");
        Check(target.HP==100 && b.EnemyAP==30 && b.GetAP(Team.Enemy)==27 && actor.Fatigue==0,"windup reserves AP without early damage or fatigue");
        Check(!b.ApplyAction(Attack(b)),"zero-time second action forbidden");
        b.AdvanceSimulationTime(.599);Check(target.HP==100,"no projected damage before .6s");
        b.AdvanceSimulationTime(.001);Check(target.HP<100 && b.EnemyAP==27 && b.EnemyReservedAP==0 && actor.Fatigue==1,"hit applies one payment and one fatigue");
        int hitHP=target.HP;b.AdvanceSimulationTime(.01);Check(target.HP==hitHP,"advancing again does not duplicate damage");
        b.AdvanceSimulationTime(.590);Check(Near(actor.AttackCooldown,0) && b.ApplyAction(Attack(b)),"next attack starts at1.2s with no round quota");
        Check(b.PendingAttacks.Count==1,"new pending packet retained independently");
        var clone=b.Clone();
        try
        {
            Check(!ReferenceEquals(clone.GetUnit(1),actor) && !ReferenceEquals(clone.PendingAttacks[0],b.PendingAttacks[0]),"clones own actor and queued packet values");
            clone.GetUnit(2).Position=new Vector3Int(5,0,5);clone.AdvanceSimulationTime(.6);
            Check(clone.GetUnit(2).HP==hitHP && clone.EnemyReservedAP==0 && clone.GetUnit(1).Fatigue==1,"out-of-range target cancels without AP or fatigue");
            Check(b.PendingAttacks.Count==1 && b.EnemyReservedAP==4 && Near(b.SimulationSeconds,1.2),"child time and cancellation do not mutate parent");
            Check(clone.GetUnit(1).AttackCooldown>0,"cancellation retains begun attack cooldown");
        }
        finally {SimBoardPool.ReturnBoard(clone);}
        b=Board();actor=b.GetUnit(1);actor.Fatigue=3;actor.FatigueRecovery=5;b.EnemyAP=4;b.PlayerAP=7;
        int round=b.TurnCount;b.SimulateTurnTransition(Team.Player);
        Check(b.EnemyAP==4 && b.PlayerAP==7 && actor.Fatigue==3 && b.TurnCount==round,"simultaneous pseudo-turn never refills AP or clears fatigue or round skills");
        Check(Near(b.SimulationSeconds,.75),"reply advances reaction time instead of owner turn");
        b.AdvanceSimulationTime(.25);Check(b.EnemyAP==6 && b.PlayerAP==9,"AP regenerates at shared one-second deadline");
        b=Board();actor=b.GetUnit(1);target=b.GetUnit(2);actor.Fatigue=1;actor.FatigueRecovery=.1;target.Fatigue=2;target.FatigueRecovery=4.9;
        b.AdvanceSimulationTime(.099);Check(actor.Fatigue==1 && target.Fatigue==2,"unit fatigue not recovered early");
        b.AdvanceSimulationTime(.001);Check(actor.Fatigue==0 && target.Fatigue==2 && Near(target.FatigueRecovery,4.8),"independent recovery deadlines preserve offsets");
        b=Board();actor=b.GetUnit(1);actor.SummonAttackLocked=true;actor.SummonAttackRemaining=2;
        Check(!b.ApplyAction(Attack(b)),"newborn lock blocks projected attack");b.AdvanceSimulationTime(2);
        Check(!actor.SummonAttackLocked && b.ApplyAction(Attack(b)),"newborn unlocks after elapsed seconds without round transition");
        b=Board();b.RoundSecondsRemaining=.2;b.EnemyAP=1;b.GetUnit(1).Fatigue=3;b.GetUnit(1).FatigueRecovery=5;b.AdvanceSimulationTime(2);
        Check(b.ReachedCommonBoundary && Near(b.SimulationSeconds,.2) && b.EnemyAP==1 && b.GetUnit(1).Fatigue==3,"first common boundary is a static leaf without fictional refill");
        b=Board();b.AdvanceSimulationTime(100);Check(Near(b.SimulationSeconds,3) && b.SimulationTimeLimitReached,"projection bounded to3seconds");
        b=Board();b.Simultaneous=false;b.GetUnit(1).Fatigue=3;b.EnemyAP=1;b.SimulateTurnTransition(Team.Enemy);
        Check(b.EnemyAP==35 && b.GetUnit(1).Fatigue==0,"legacy owner-turn AP and fatigue reset retained");
        b=Board();var hash=typeof(AIMinimaxEngine).GetMethod("BoardHash",BindingFlags.NonPublic|BindingFlags.Static);
        long first=(long)hash.Invoke(null,new object[]{b});b.GetUnit(1).AttackCooldown=.2;
        Check(first!=(long)hash.Invoke(null,new object[]{b}),"transposition key includes per-unit clocks");
        b.GetUnit(1).AttackCooldown=0;b.APRecoveryFraction=.25;
        Check(first!=(long)hash.Invoke(null,new object[]{b}),"transposition key includes fractional AP clock");
        Check(b.OpponentAPIsPublicEstimate,"opposing AP model explicitly marked uncertain/public estimate");
        b=Board();b.ApplyAction(Attack(b));b.GetUnit(2).HP=0;b.AdvanceSimulationTime(.01);
        Check(b.PendingAttacks.Count==0 && b.EnemyReservedAP==0 && b.EnemyAP==30 && b.GetUnit(1).Fatigue==0,
            "other action killing a future target releases its AP reservation immediately");
        b=Board();b.ApplyAction(Attack(b));b.GetUnit(1).Position+=Vector3Int.right;b.AdvanceSimulationTime(.01);
        Check(b.PendingAttacks.Count==0 && b.EnemyAP==30 && b.GetUnit(2).HP==100 && b.GetUnit(1).AttackCooldown>0,
            "forced actor displacement cancels before the hit deadline and retains attackCD");
        b=Board();b.ApplyAction(Attack(b));b.GetUnit(1).Effects.Add(new SimEffect(StatusEffectType.Stun,1));b.AdvanceSimulationTime(.01);
        Check(b.PendingAttacks.Count==0 && b.EnemyReservedAP==0 && b.GetUnit(1).Fatigue==0,
            "observed stun releases the queued AP without payment or fatigue");
        Debug.Log("[CombatV03Simulation] COMPLETE checks="+checks);
    }
    public static void RecoveryCore()
    {
        checks=0;
        var b=Board();var actor=b.GetUnit(1);actor.MaxHP=7;actor.HP=3;actor.MaxBarrier=5;actor.Barrier=0;
        actor.TimedRecovery=true;actor.HPQuietSeconds=20;actor.BarrierQuietSeconds=15;
        actor.HPRecoveryRemaining=.1;actor.BarrierRecoveryRemaining=.2;
        b.AdvanceSimulationTime(.1);Check(actor.HP==4,"HP7 projection heals minimum1 at quiet deadline");
        b.AdvanceSimulationTime(.1);Check(actor.Barrier==1 && actor.HP==4,"barrier projection heals while HP belowfull");
        actor.Barrier=0;Check(Near(actor.HPRecoveryRemaining,20) && Near(actor.BarrierRecoveryRemaining,15),"barrier-only loss resets both quiet clocks");
        actor.HPRecoveryRemaining=2;actor.BarrierRecoveryRemaining=2;actor.HP=3;
        Check(Near(actor.HPRecoveryRemaining,20) && Near(actor.BarrierRecoveryRemaining,15),"direct HP loss resets both quiet clocks");
        b=Board();actor=b.GetUnit(1);actor.TimedRecovery=true;actor.HPRecoveryRemaining=.1;actor.BarrierRecoveryRemaining=.1;actor.HP=50;
        actor.HPRecoveryRemaining=.1;actor.BarrierRecoveryRemaining=.1;Check(b.ApplyAction(Attack(b)),"hostile projection accepted");
        Check(Near(actor.HPRecoveryRemaining,20) && Near(actor.BarrierRecoveryRemaining,15),"hostile acceptance restarts recovery wait");
        b=Board();actor=b.GetUnit(1);actor.HP=50;actor.TimedRecovery=true;actor.TimedHealingBlocked=true;actor.HPRecoveryRemaining=.1;
        b.AdvanceSimulationTime(.1);Check(actor.HP==50,"projected recovery obeys healinglock");
        b=Board();actor=b.GetUnit(1);actor.HP=50;actor.TimedRecovery=true;actor.HPRecoveryRemaining=.1;
        actor.Effects.Add(new SimEffect(StatusEffectType.Poison,2));b.AdvanceSimulationTime(.1);
        Check(actor.HP==50+Mathf.FloorToInt(10*GameConstants.PoisonHealReduction),"projected recovery uses same poison modifier");
        var clone=b.Clone();try {clone.GetUnit(1).ResetTimedRecovery();Check(!Near(actor.HPRecoveryRemaining,clone.GetUnit(1).HPRecoveryRemaining),"cloned recovery clocks independent");}
        finally {SimBoardPool.ReturnBoard(clone);}
        Debug.Log("[CombatV03SimulationRecovery] COMPLETE checks="+checks);
    }

    public static void ObservationAndScheduling(GameSystems game,TurnGenerator turn)
    {
        checks=0;
        var owner=Team.Enemy;var opponent=Team.Player;
        int raw=game.FactionState.GetAPData(opponent).Current;
        SimBoardState first=null,second=null;
        try
        {
            var board=new AIBoardState(game.MoveGenerator,game.AttackGenerator,game.APSystem,game.UnitSetting,
                game.CrystalSystem,game.VisionGenerator,game.BuildSystem,game.SummonSystem,game.FactionState,
                game.SubCrystalSystem,turn.Context.Turn,null,owner);
            board.SpecialSystems=game;board.MapCreate=game.MapCreate;board.DungeonSystem=game.DungeonSystem;
            game.FactionState.SetAP(opponent,0);board.Refresh();
            first=SimBoardState.CreateFromGame(board,game.MoveGenerator,game.UnitSetting,game.CrystalSystem,game.APSystem);
            game.FactionState.SetAP(opponent,game.APSystem.GetMaxAP(opponent));board.Refresh();
            second=SimBoardState.CreateFromGame(board,game.MoveGenerator,game.UnitSetting,game.CrystalSystem,game.APSystem);
            Check(first.PlayerAP==second.PlayerAP && first.OpponentAPUpperBound==second.OpponentAPUpperBound
                && first.OpponentAPLowerBound==0,"private opposing AP changes cannot change the predicted public AP interval");
            Check(first.EnemyAP==second.EnemyAP && first.Units.Count==second.Units.Count,"private opposing AP does not change own stock or observed roster");
            var synchronous=new List<AIAction>();var sliced=new List<AIAction>();
            AITurnBudget.Begin(60000);
            AIActionGenerator.GenerateAllCandidates(board,synchronous);
            var work=AIActionGenerator.GenerateAllCandidatesSteps(board,sliced);
            try {while(work.MoveNext()) {}}
            finally {(work as IDisposable)?.Dispose(); AITurnBudget.Pause();}
            Check(synchronous.Count==sliced.Count,"sliced generator retains the same candidate count");
            bool equal=true;
            for(int i=0;i<synchronous.Count && equal;i++) equal=synchronous[i].FailureKey==sliced[i].FailureKey && synchronous[i].APCost==sliced[i].APCost;
            Check(equal,"sliced generator retains candidate ordering, identities and AP quotes");
        }
        finally
        {
            game.FactionState.SetAP(opponent,raw);
            SimBoardPool.ReturnBoard(first);SimBoardPool.ReturnBoard(second);
        }
        Debug.Log("[CombatV03ObservationScheduling] COMPLETE checks="+checks);
    }

}
#endif

