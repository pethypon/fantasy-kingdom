#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEngine;

/// <summary>Production commands and damage, sampled with a controlled game clock. Not a human or full-match benchmark.</summary>
public static class CombatV03DuelMeasurements
{
    const BindingFlags Hidden=BindingFlags.Instance|BindingFlags.NonPublic;
    const double Step=.10000001; // A nominal 0.1s sample also clears float-authored 0.4/0.6/1.2 deadlines without a false extra frame.
    static readonly string[] Profiles={"A","B","C","D","E"};
    public static void Run(TurnGenerator turn,string output)
    {
        Directory.CreateDirectory(output);
        var csv=new StringBuilder("profile,status,killed,gamekillseconds,hits,APcost,cancels,commands,initialHP,initialBarrier,ATK,initialAP,scenario,reason\n");
        try
        {
            if(turn?.Simultaneous?.Enabled!=true||turn.Simultaneous.Paused||turn.DeveloperPlayerAIEnabled||!(turn.CurrentState is PlayerMove)||turn.Simultaneous.PendingAttacks.Count!=0)
            {foreach(string name in Profiles)Row(csv,name,"SKIP",false,0,0,0,0,0,0,0,0,0,"Requires unpaused manual simultaneous PlayerMove without pending attacks");return;}
            if(!turn.Systems.UnitSetting.UnitDataMap.TryGetValue(Kind.Swordsman,out var data)||data==null)
            {foreach(string name in Profiles)Row(csv,name,"SKIP",false,0,0,0,0,0,0,0,0,0,"Actual Swordsman definition is missing");return;}
            using(var fixture=new Fixture(turn,data))
            foreach(string name in Profiles)
            {
                fixture.Apply(name);
                if(!fixture.CreatePair(out string reason))
                {Row(csv,name,"SKIP",false,0,0,0,0,0,data.FixedMaxHP,0,data.FixedATK,0,reason);fixture.RemovePair();continue;}
                var clock=turn.Simultaneous;var game=turn.Systems;var actor=fixture.Actor;var target=fixture.Target;
                int hp=target.MaxHP,barrier=target.Barrier,atk=actor.ATK;
                if(game.FactionState.PlayerAP.Maximum<35)
                {Row(csv,name,"SKIP",false,0,0,0,0,0,hp,barrier,atk,game.FactionState.PlayerAP.Maximum,"Current authored AP cap is below required35");fixture.RemovePair();continue;}
                game.FactionState.SetAP(Team.Player,35);clock.Resources.Restore(new SimultaneousResourceRules.Snapshot());
                double start=clock.Elapsed;int hits=0,spent=0,cancels=0,commands=0,pendingCost=0;
                long resolved=clock.AttacksResolved,cancelled=clock.AttacksCancelled;
                while(target.IsAlive&&actor.IsAlive&&!turn.IsGameOver&&clock.Elapsed-start<29.8)
                {
                    if(clock.CanAct(actor,out _) && (!clock.CombatV03||clock.AttackCooldownRemaining(actor)<=1e-8)
                        &&game.APSystem.CanAct(Team.Player,APSystem.ActionType.Attack,actor))
                    {
                        int quote=game.APSystem.CalcAttackCostPreview(actor,actor.Fatigue,true);
                        bool accepted=game.UnitClick.TryPlayerNormalAttack(target);
                        if(accepted)
                        {
                            commands++;
                            if(!clock.CombatV03){hits++;spent+=quote;}
                            else if(clock.AttacksResolved>resolved){hits+=(int)(clock.AttacksResolved-resolved);spent+=quote;resolved=clock.AttacksResolved;}
                            else pendingCost=quote;
                        }
                    }
                    if(!target.IsAlive||!actor.IsAlive||turn.IsGameOver)break;
                    double before=clock.Elapsed;clock.Tick(Step,null);
                    if(clock.CombatV03)
                    {
                        int arrived=(int)(clock.AttacksResolved-resolved);
                        if(arrived>0){hits+=arrived;spent+=pendingCost;pendingCost=0;resolved=clock.AttacksResolved;}
                        int failed=(int)(clock.AttacksCancelled-cancelled);
                        if(failed>0){cancels+=failed;pendingCost=0;cancelled=clock.AttacksCancelled;}
                    }
                    if(clock.Elapsed<=before)break;
                }
                bool killed=!target.IsAlive;
                Row(csv,name,killed?"MEASURED":"TIMEOUT",killed,clock.Elapsed-start,hits,spent,cancels,commands,hp,barrier,atk,35,
                    killed?"Resolved actual Swordsman durability through UnitClick/AP/BattleSystem":"No kill within controlled29.8game seconds or stopped clock");
                Debug.Log($"[CombatV03Duel] {name} killed={killed} seconds={clock.Elapsed-start:F6} hits={hits} AP={spent} cancels={cancels} HP={hp} barrier={barrier} ATK={atk}");
                fixture.RemovePair();
            }
        }
        finally
        {
            File.WriteAllText(Path.Combine(output,"duel-measurements.csv"),csv.ToString(),new UTF8Encoding(true));
            File.WriteAllText(Path.Combine(output,"duel-measurements-notes.txt"),
                "Controlled stationary_single_attacker benchmark: one Player Swordsman commands normal attacks against one stationary Enemy Swordsman. "
                +"The target issues no counter-command; automatic production abilities remain. Actual cloned Swordsman UnitData, HP, ATK, barrier and masks are used. "
                +"Original field units and third-faction work are suspended to exclude outside attacks and auras; reward army buffs are suppressed only in this fixture. "
                +"Available-to-enemy flags are not a recruitment claim: the identical target is a controlled combat fixture. InitialAP35; actual regeneration remains2/second. "
                +"Each independent scenario begins at round phase0 to avoid a maintenance boundary; limit29.8game seconds. Sampling is nominal0.1game seconds through SimultaneousRuntime.Tick, "
                +"not wall-time Unity frames or a human response/performance measurement. A=v0.2, B=AP3/cycle1.2/noWindup/oldSummon, C=+windup0.6, D=+doubleSummonAP/3slock, E=+recovery/passiveSouls/groups. "
                +"HP, barrier, attack, costs, damage formula, skill definitions and economic production assets are not modified. A killed target is detected through actual IsAlive after native death handling. "
                +"CSV hits are successfully resolved normal attack commands, including the killing command; no-damage or miss statistics require a separate combat log audit. SKIP is not a passing measurement.\n");
        }
    }
    static void Row(StringBuilder csv,string profile,string status,bool killed,double seconds,int hits,int ap,int cancels,int commands,int hp,int barrier,int atk,int initialAP,string reason)
    {
        object[] values={profile,status,killed,seconds.ToString("F6",CultureInfo.InvariantCulture),hits,ap,cancels,commands,hp,barrier,atk,initialAP,"stationary_single_attacker",reason};
        for(int i=0;i<values.Length;i++){if(i>0)csv.Append(',');csv.Append('"').Append(Convert.ToString(values[i],CultureInfo.InvariantCulture).Replace("\"","\"\"")).Append('"');}csv.AppendLine();
    }
    sealed class Fixture:IDisposable
    {
        readonly TurnGenerator turn;readonly PlayerMove move;readonly UnitData data;readonly string settings,playerAccount,enemyAccount;
        readonly int oldAP;readonly Status selected,context,panel;readonly bool menu;readonly Vector3 selectedPosition;
        readonly List<GameObject> suspended=new List<GameObject>();
        readonly FieldInfo thirdField=typeof(SimultaneousRuntime).GetField("third",Hidden),phaseField=typeof(SimultaneousRuntime).GetField("roundElapsed",Hidden);
        readonly FieldInfo backlogField=typeof(SimultaneousRuntime).GetField("backlog",Hidden);
        readonly object third;readonly double phase,backlog;
        readonly SimultaneousResourceRules.Snapshot resources;
        public Status Actor{get;private set;}public Status Target{get;private set;}
        public Fixture(TurnGenerator owner,UnitData original)
        {
            turn=owner;move=(PlayerMove)owner.CurrentState;data=UnityEngine.Object.Instantiate(original);
            settings=JsonUtility.ToJson(turn.Simultaneous.Settings);oldAP=turn.Systems.FactionState.PlayerAP.Current;
            resources=turn.Simultaneous.Resources.Capture();
            selected=move.SelectedUnit;context=turn.Context.SelectUnit;panel=UnitPanelUI.SelectedStatus;menu=move.MenuSwitch;selectedPosition=move.SelectedUnitPosition;
            var rewards=turn.Systems.FactionState.Rewards;
            playerAccount=rewards==null?null:JsonUtility.ToJson(rewards.player);enemyAccount=rewards==null?null:JsonUtility.ToJson(rewards.enemy);
            if(rewards!=null){rewards.player.attackStacks=rewards.player.healStacks=rewards.enemy.attackStacks=rewards.enemy.healStacks=0;}
            var actors=new List<Status>();CombatRegistry.Collect(actors);
            foreach(var actor in actors)if(actor!=null&&actor.type==Type.Unit&&actor.gameObject.activeSelf)
            {suspended.Add(actor.gameObject);UnitRegistry.Instance?.Unregister(actor);actor.gameObject.SetActive(false);}
            third=thirdField.GetValue(turn.Simultaneous);thirdField.SetValue(turn.Simultaneous,null);
            phase=(double)phaseField.GetValue(turn.Simultaneous);
            backlog=(double)backlogField.GetValue(turn.Simultaneous);
            turn.Systems.MoveGenerator.UnitPointCore();
        }
        public void Apply(string name)
        {
            var rules=turn.Simultaneous.Settings;
            if(name=="A")rules.ApplyV02();else if(name=="E")rules.ApplyV03P1();else rules.ApplyV03P0();
            if(name=="B")rules.normalAttackWindupSeconds=0;
            if(name=="B"||name=="C"){rules.summonPolicy=SimultaneousSummonPolicy.Cooldown;rules.summonAttackLockSeconds=15;}
            rules.aiReactionDelaySeconds=rules.aiActionIntervalSeconds=60;rules.apPerSecond=2;
            turn.Systems.AICommander?.StopSimultaneous();phaseField.SetValue(turn.Simultaneous,0d);backlogField.SetValue(turn.Simultaneous,0d);
        }
        public bool CreatePair(out string reason)
        {
            reason="No same-height adjacent cell pair is legal under the actual Swordsman attack/vision masks";
            Actor=Create(Team.Player,new Vector3(-999,0,-999));Target=Create(Team.Enemy,new Vector3(-998,0,-999));
            move.SelectedUnit=Actor;move.SelectedUnitPosition=Actor.transform.position;turn.Context.SelectUnit=Actor;move.MenuSwitch=true;
            turn.Systems.UnitClick.UC(move,turn,turn.Systems.AttackGenerator);
            turn.Systems.MoveGenerator.UnitPointCore();
            foreach(var point in turn.Systems.MapCreate.SetPos)
            {
                if(turn.Systems.MoveGenerator.IsOccupied(turn.Systems.MoveGenerator.Cell(point)))continue;
                for(int dx=-1;dx<=1;dx++)for(int dz=-1;dz<=1;dz++)
                {
                    if(dx==0&&dz==0||!AttackPatterns.CanAttack(Actor,Direction.N,dx,dz))continue;
                    if(!turn.Systems.MapCreate.TryGetHeight((int)point.x+dx,(int)point.z+dz,out float y)||y!=point.y)continue;
                    var target=point+new Vector3(dx,0,dz);
                    if(turn.Systems.MoveGenerator.IsOccupied(turn.Systems.MoveGenerator.Cell(target)))continue;
                    Actor.transform.position=point;Target.transform.position=target;move.SelectedUnitPosition=point;
                    turn.Systems.VisionGenerator.MarkVisionDirty();turn.Systems.RefreshVision();
                    if(turn.Systems.UnitClick.CanTargetNormalAttack(Target)){reason=null;return true;}
                }
            }
            return false;
        }
        Status Create(Team team,Vector3 point)
        {
            var go=new GameObject("Duel actual Swordsman "+team);go.transform.SetParent(team==Team.Player?turn.Systems.UnitSetting.PlayerUnit:turn.Systems.UnitSetting.EnemyUnit);go.transform.position=point;
            var actor=go.AddComponent<Status>();UnitRegistry.Instance?.Unregister(actor);actor.team=team;actor.kind=Kind.Swordsman;actor.type=Type.Unit;actor.direction=team==Team.Player?Direction.N:Direction.S;
            data.ApplyToStatus(actor,1);data.InitializeAbilities(actor);UnitRegistry.Instance?.Register(actor);CombatRegistry.Register(actor);return actor;
        }
        public void RemovePair()
        {
            foreach(var actor in new[]{Actor,Target})if(actor!=null){turn.Simultaneous.CancelAttack(actor);UnitRegistry.Instance?.Unregister(actor);UnityEngine.Object.DestroyImmediate(actor.gameObject);}
            Actor=Target=null;turn.Systems.MoveGenerator.UnitPointCore();
        }
        public void Dispose()
        {
            RemovePair();JsonUtility.FromJsonOverwrite(settings,turn.Simultaneous.Settings);phaseField.SetValue(turn.Simultaneous,phase);thirdField.SetValue(turn.Simultaneous,third);
            backlogField.SetValue(turn.Simultaneous,backlog);turn.Simultaneous.Resources.Restore(resources);
            var rewards=turn.Systems.FactionState.Rewards;
            if(rewards!=null){if(playerAccount!=null)JsonUtility.FromJsonOverwrite(playerAccount,rewards.player);if(enemyAccount!=null)JsonUtility.FromJsonOverwrite(enemyAccount,rewards.enemy);}
            foreach(var go in suspended)if(go!=null){go.SetActive(true);var actor=go.GetComponent<Status>();if(actor!=null)UnitRegistry.Instance?.Register(actor);}
            turn.Systems.FactionState.SetAP(Team.Player,oldAP);turn.Context.SelectUnit=context!=null&&context.IsAlive?context:null;
            move.SelectedUnit=selected!=null&&selected.IsAlive?selected:null;move.SelectedUnitPosition=move.SelectedUnit!=null?move.SelectedUnit.transform.position:selectedPosition;move.MenuSwitch=menu&&move.SelectedUnit!=null;
            turn.Systems.MoveGenerator.UnitPointCore();turn.Systems.VisionGenerator.MarkVisionDirty();turn.Systems.RefreshVision();turn.Systems.MoveGenerator.MoveReset();
            if(move.MenuSwitch)turn.Systems.MoveGenerator.MoveCore(move.SelectedUnit,move.SelectedUnitPosition);
            if(panel!=null&&panel.IsAlive)turn.Systems.UnitPanelUI?.Show(panel);else turn.Systems.UnitPanelUI?.Hide();
            UnityEngine.Object.DestroyImmediate(data);
        }
    }
}
#endif
