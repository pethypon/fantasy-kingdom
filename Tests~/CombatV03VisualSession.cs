#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using TMPro;
using UnityEngine;

/// <summary>Native UI captures only. The adjacent hostile is an explicitly synthetic visual fixture, not a balance match.</summary>
public static class CombatV03VisualSession
{
    const BindingFlags Hidden=BindingFlags.Instance|BindingFlags.NonPublic;
    public static IEnumerator Capture(TurnGenerator turn,string output,Action<bool> finished)
    {
        var stack=new Stack<IEnumerator>();stack.Push(Steps(turn,output));bool ok=false,failed=false;
        try
        {
            while(stack.Count>0)
            {
                bool next=false;object current=null;
                try{next=stack.Peek().MoveNext();if(next)current=stack.Peek().Current;}
                catch(Exception error)
                {
                    failed=true;Debug.LogException(error);Directory.CreateDirectory(output);
                    File.WriteAllText(Path.Combine(output,"visual-session-error.txt"),error.ToString());break;
                }
                if(!next){(stack.Pop() as IDisposable)?.Dispose();continue;}
                if(current is IEnumerator child){stack.Push(child);continue;}
                yield return current;
            }
            ok=!failed&&stack.Count==0;
        }
        finally
        {
            while(stack.Count>0)
            {
                try{(stack.Pop() as IDisposable)?.Dispose();}
                catch(Exception error){ok=false;Debug.LogException(error);}
            }
            finished?.Invoke(ok);
        }
    }
    static IEnumerator Steps(TurnGenerator turn,string output)
    {
        if(Environment.GetEnvironmentVariable("FK_SIM_UI_CAPTURE")!="1")throw new InvalidOperationException("Visual fixtures require the isolated FK_SIM_UI_CAPTURE=1 runner.");
        if(turn?.Simultaneous?.Enabled!=true||turn.Simultaneous.Paused||!(turn.CurrentState is PlayerMove)||UIBuilder.ScreenCanvas==null||Camera.main==null)
            throw new InvalidOperationException("Visual capture requires an unpaused native simultaneous PlayerMove and camera.");
        Directory.CreateDirectory(output);
        var report=new UIQualityAudit.Report{Method="Native opening, production friendly selection/detail UI, and synthetic-adjacent-hostile normal-attack windup at1280x800",
            Limitations="Automated native RenderTexture captures and UI callbacks; not a human usability test. The hostile placement bypasses recruitment only for a labeled visual fixture, uses actual UnitData/SpawnUnit/vision/damage rules, and is not balance evidence."};
        using(var fixture=new Fixture(turn))
        try
        {
            turn.Systems.UnitPanelUI?.Hide();SpecialSkillSelectionUI.CloseCurrent();
            yield return UIQualityAudit.Capture(UIBuilder.ScreenCanvas,"visual-01-opening",new Vector2Int(1280,800),output,report);
            var friendly=fixture.FriendlyActors().FirstOrDefault(actor=>actor.kind==Kind.Swordsman)??fixture.FriendlyActors().FirstOrDefault();
            if(friendly==null)report.Unverified.Add("SKIP friendly selection: no live selectable friendly unit.");
            else
            {
                fixture.Select(friendly);
                yield return UIQualityAudit.Capture(UIBuilder.ScreenCanvas,"visual-02-friendly-selected",new Vector2Int(1280,800),output,report);
                turn.Systems.UnitPanelUI.OnClickSpecialState();
                yield return UIQualityAudit.Capture(UIBuilder.ScreenCanvas,"visual-03-friendly-details",new Vector2Int(1280,800),output,report);
                SpecialSkillSelectionUI.CloseCurrent();yield return null;
            }
            if(!turn.Simultaneous.CombatV03)report.Unverified.Add("SKIP windup: captured match uses the v0.2 comparison profile.");
            else if(!fixture.PrepareWindup(out string reason))report.Unverified.Add("SKIP windup: "+reason);
            else
            {
                bool started=false,tellVisible=false;
                // Start after the render-target/canvas settle wait, immediately before the native render.
                yield return UIQualityAudit.Capture(UIBuilder.ScreenCanvas,"visual-04-synthetic-hostile-windup",new Vector2Int(1280,800),output,report,()=>
                {
                    started=turn.Systems.UnitClick.TryPlayerNormalAttack(fixture.Target);
                    if(!started)throw new InvalidOperationException("The visual fixture's real normal-attack command was rejected.");
                    var view=turn.GetComponent<SimultaneousCombatPresentation>();
                    if(view==null)throw new InvalidOperationException("Production combat-tell presenter was not initialized.");
                    typeof(SimultaneousCombatPresentation).GetField("nextRefresh",Hidden).SetValue(view,0f);
                    typeof(SimultaneousCombatPresentation).GetMethod("LateUpdate",Hidden).Invoke(view,null);
                    foreach(var text in view.GetComponentsInChildren<TMP_Text>())
                    {
                        text.ForceMeshUpdate();
                        if(text.gameObject.activeInHierarchy&&text.text.Contains("攻撃準備"))tellVisible=true;
                    }
                    if(!turn.Simultaneous.IsWindingUp(fixture.Attacker)||!tellVisible)
                        throw new InvalidOperationException("Native command did not expose a visible production windup tell before rendering.");
                },()=>turn.Simultaneous.CancelAttack(fixture.Attacker));
                report.Unverified.Add("Synthetic visual fixture: actual adjacent hostile "+KindNameJP.Get(fixture.Target)+", real normal command accepted="+started+", visible tell="+tellVisible+". Not an ordinary battle or economy sample.");
            }
            Debug.Log("[CombatV03Visual] native captures="+report.Screens.Count+" output="+output);
        }
        finally
        {
            File.WriteAllText(Path.Combine(output,"visual-session.json"),JsonUtility.ToJson(report,true));
            File.WriteAllText(Path.Combine(output,"visual-session-notes.txt"),report.Method+"\n"+report.Limitations+"\n"+string.Join("\n",report.Unverified));
        }
    }
    sealed class Fixture:IDisposable
    {
        readonly TurnGenerator turn;readonly PlayerMove move;readonly string settings;readonly bool automatic,menu;
        readonly Status selected,context,panel;readonly Vector3 selectedPosition;readonly int playerAP,enemyAP;
        readonly SimultaneousResourceRules.Snapshot resources;readonly SimultaneousRecoveryRules.Snapshot recovery;
        readonly HashSet<Vector3Int> playerExplored,enemyExplored;
        readonly List<Status> groupSelection=new List<Status>();
        GameObject targetRoot;SpecialState attackState;int fatigue;bool moved;string attackLife;
        readonly Dictionary<string,(bool exists,double value)> ready=new Dictionary<string,(bool,double)>();
        public Status Target{get;private set;}public Status Attacker{get;private set;}
        public Fixture(TurnGenerator owner)
        {
            turn=owner;move=(PlayerMove)owner.CurrentState;settings=JsonUtility.ToJson(turn.Simultaneous.Settings);automatic=turn.DeveloperPlayerAIEnabled;
            selected=move.SelectedUnit;context=turn.Context.SelectUnit;panel=UnitPanelUI.SelectedStatus;selectedPosition=move.SelectedUnitPosition;menu=move.MenuSwitch;
            playerAP=turn.Systems.FactionState.PlayerAP.Current;enemyAP=turn.Systems.FactionState.EnemyAP.Current;
            resources=turn.Simultaneous.Resources.Capture();recovery=turn.Simultaneous.Recovery.Capture();
            playerExplored=new HashSet<Vector3Int>(turn.Systems.VisionGenerator.PlayerExplored);enemyExplored=new HashSet<Vector3Int>(turn.Systems.VisionGenerator.EnemyExplored);
            var groups=turn.Systems.UnitClick?.GetComponent<SimultaneousSelectionGroups>();if(groups!=null)groupSelection.AddRange(groups.Selection.Selected);
            turn.PlayerAI?.SetEnabled(false,false);turn.Systems.AICommander?.StopSimultaneous();
            turn.Simultaneous.Settings.aiReactionDelaySeconds=turn.Simultaneous.Settings.aiActionIntervalSeconds=60;
        }
        public IEnumerable<Status> FriendlyActors()=>turn.Systems.UnitSetting.PlayerUnit.GetComponentsInChildren<Status>()
            .Where(actor=>actor.IsAlive&&actor.type==Type.Unit&&actor.team==Team.Player&&!StatusEffectSystem.IsStunned(actor));
        public void Select(Status actor)
        {
            turn.Systems.UnitClick.UC(move,turn,turn.Systems.AttackGenerator);
            typeof(UnitClick).GetMethod("SelectFromGroup",Hidden).Invoke(turn.Systems.UnitClick,new object[]{actor});
        }
        public bool PrepareWindup(out string reason)
        {
            reason="No ready visible friendly with a legal empty adjacent attack cell and sufficient AP.";
            var game=turn.Systems;var clock=turn.Simultaneous;
            if(!game.UnitSetting.UnitDataMap.TryGetValue(Kind.Swordsman,out var data)||data==null){reason="Actual Swordsman UnitData is unavailable.";return false;}
            game.MoveGenerator.UnitPointCore();
            foreach(var actor in FriendlyActors().OrderBy(actor=>actor.kind==Kind.Swordsman?0:1))
            {
                var view=Camera.main.WorldToViewportPoint(actor.transform.position+Vector3.up*.65f);
                if(view.z<=0||view.x<.08f||view.x>.92f||view.y<.2f||view.y>.82f||!clock.CanAct(actor,out _)||clock.AttackCooldownRemaining(actor)>0
                    ||!game.APSystem.CanAct(Team.Player,APSystem.ActionType.Attack,actor))continue;
                for(int dx=-1;dx<=1;dx++)for(int dz=-1;dz<=1;dz++)
                {
                    if(dx==0&&dz==0||!AttackPatterns.CanAttack(actor,actor.direction,dx,dz))continue;
                    int x=Mathf.RoundToInt(actor.transform.position.x)+dx,z=Mathf.RoundToInt(actor.transform.position.z)+dz;
                    if(!game.MapCreate.TryGetHeight(x,z,out float height)||Mathf.Abs(height-actor.transform.position.y)>.01f)continue;
                    var cell=new Vector3(x,height,z);
                    if(game.MoveGenerator.IsOccupied(game.MoveGenerator.Cell(cell))||!game.MapCreate.CanAttackAcrossTerrain(actor,cell))continue;
                    targetRoot=game.UnitSetting.SpawnUnit(data,cell,game.UnitSetting.EnemyUnit,initialTeam:Team.Enemy,runtimeSpawn:true);
                    Target=targetRoot!=null?targetRoot.GetComponentInChildren<Status>():null;
                    if(Target==null){RemoveTarget();continue;}
                    UnitRegistry.Instance?.Register(Target);game.MoveGenerator.UnitPointCore();game.VisionGenerator.MarkVisionDirty();game.RefreshVision();Select(actor);
                    if(!game.VisionGenerator.IsActorVisibleTo(Team.Player,Target)||!game.UnitClick.CanTargetNormalAttack(Target)){RemoveTarget();continue;}
                    Attacker=actor;attackLife=actor.ReflectionLifeId;attackState=SpecialSkillRuntime.CopyState(actor.Special);fatigue=actor.Fatigue;moved=actor.HasMovedThisTurn;
                    foreach(string field in new[]{"ready","attackReady"})
                    {var values=(Dictionary<string,double>)typeof(SimultaneousRuntime).GetField(field,Hidden).GetValue(clock);ready[field]=(values.TryGetValue(attackLife,out double at),at);}
                    reason=null;return true;
                }
            }
            return false;
        }
        void RemoveTarget()
        {
            if(Target!=null)UnitRegistry.Instance?.Unregister(Target);
            if(targetRoot!=null)UnityEngine.Object.DestroyImmediate(targetRoot);
            Target=null;targetRoot=null;turn.Systems.MoveGenerator.UnitPointCore();turn.Systems.VisionGenerator.MarkVisionDirty();turn.Systems.RefreshVision();
        }
        public void Dispose()
        {
            SpecialSkillSelectionUI.CloseCurrent();
            if(Attacker!=null)
            {
                turn.Simultaneous.CancelAttack(Attacker);
                if(Attacker.ReflectionLifeId==attackLife){Attacker.Special=attackState;Attacker.Fatigue=fatigue;Attacker.HasMovedThisTurn=moved;}
                foreach(var item in ready)
                {var values=(Dictionary<string,double>)typeof(SimultaneousRuntime).GetField(item.Key,Hidden).GetValue(turn.Simultaneous);if(item.Value.exists)values[attackLife]=item.Value.value;else values.Remove(attackLife);}
            }
            RemoveTarget();JsonUtility.FromJsonOverwrite(settings,turn.Simultaneous.Settings);turn.Simultaneous.Resources.Restore(resources);turn.Simultaneous.Recovery.Restore(recovery);
            turn.Systems.AICommander?.StopSimultaneous();
            turn.Systems.VisionGenerator.ClearExplored(Team.Player);turn.Systems.VisionGenerator.AddExploredRange(Team.Player,playerExplored);
            turn.Systems.VisionGenerator.ClearExplored(Team.Enemy);turn.Systems.VisionGenerator.AddExploredRange(Team.Enemy,enemyExplored);
            turn.Systems.FactionState.SetAP(Team.Player,playerAP);turn.Systems.FactionState.SetAP(Team.Enemy,enemyAP);
            move.SelectedUnit=selected!=null&&selected.IsAlive?selected:null;move.SelectedUnitPosition=move.SelectedUnit!=null?move.SelectedUnit.transform.position:selectedPosition;
            move.MenuSwitch=menu&&move.SelectedUnit!=null;turn.Context.SelectUnit=context!=null&&context.IsAlive?context:null;
            turn.Systems.MoveGenerator.MoveReset();if(move.MenuSwitch)turn.Systems.MoveGenerator.MoveCore(move.SelectedUnit,move.SelectedUnitPosition);
            if(panel!=null&&panel.IsAlive)turn.Systems.UnitPanelUI?.Show(panel);else turn.Systems.UnitPanelUI?.Hide();
            var groups=turn.Systems.UnitClick?.GetComponent<SimultaneousSelectionGroups>();
            if(groups!=null){groups.Selection.Select(null,false);foreach(var actor in groupSelection)groups.Selection.Select(actor,true);}
            if(automatic)turn.PlayerAI?.SetEnabled(true,false);
        }
    }
}
#endif
