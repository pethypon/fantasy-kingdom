using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>Scene-owned selections. Groups never issue attacks or relax a unit's movement rules.</summary>
[DisallowMultipleComponent]
public sealed class SimultaneousSelectionGroups : MonoBehaviour
{
    public sealed class SelectionSet
    {
        readonly List<Status> selected = new List<Status>();
        readonly List<Status>[] groups = new List<Status>[9];
        readonly Dictionary<Status,string> selectedLives = new Dictionary<Status,string>();
        readonly Dictionary<Status,string>[] groupLives = new Dictionary<Status,string>[9];
        public IReadOnlyList<Status> Selected { get { Prune(selected,selectedLives); return selected; } }
        public static bool Eligible(Status actor) => actor != null && actor.IsAlive && actor.team == Team.Player && actor.type == Type.Unit;
        static void Prune(List<Status> actors,Dictionary<Status,string> lives)
        {
            for(int i=actors.Count-1;i>=0;i--)
            {
                var actor=actors[i];
                if(!Eligible(actor) || !lives.TryGetValue(actor,out var life) || actor.ReflectionLifeId!=life)
                { actors.RemoveAt(i);if(!ReferenceEquals(actor,null))lives.Remove(actor); }
            }
        }
        public void Select(Status actor, bool additive)
        {
            if (!additive) {selected.Clear();selectedLives.Clear();}
            Prune(selected,selectedLives);
            if (Eligible(actor) && !selected.Contains(actor)) {selected.Add(actor);selectedLives[actor]=actor.ReflectionLifeId;}
        }
        public bool Store(int slot)
        {
            if (slot < 0 || slot >= groups.Length) return false;
            Prune(selected,selectedLives);
            groups[slot] = new List<Status>(selected);
            groupLives[slot] = new Dictionary<Status,string>(selectedLives);
            return selected.Count > 0;
        }
        public bool Recall(int slot)
        {
            if (slot < 0 || slot >= groups.Length || groups[slot] == null) return false;
            Prune(groups[slot],groupLives[slot]);
            selected.Clear(); selected.AddRange(groups[slot]);
            selectedLives.Clear();foreach(var pair in groupLives[slot])selectedLives[pair.Key]=pair.Value;
            return selected.Count > 0;
        }
        public void Clear() { selected.Clear();selectedLives.Clear(); for (int i=0;i<groups.Length;i++){groups[i]=null;groupLives[i]=null;} }
    }

    static readonly Key[] NumberKeys = { Key.Digit1,Key.Digit2,Key.Digit3,Key.Digit4,Key.Digit5,Key.Digit6,Key.Digit7,Key.Digit8,Key.Digit9 };
    public readonly SelectionSet Selection = new SelectionSet();
    TurnGenerator turn;
    UnitClick click;
    bool recalling;
    public int Count => Selection.Selected.Count;
    bool Active => turn?.Simultaneous?.Enabled == true && turn.Simultaneous.Settings.groupsEnabled;
    public static void Ensure(UnitClick source, TurnGenerator owner)
    {
        if (source == null || owner == null) return;
        var component = source.GetComponent<SimultaneousSelectionGroups>() ?? source.gameObject.AddComponent<SimultaneousSelectionGroups>();
        component.turn = owner; component.click = source;
        SimultaneousCombatPresentation.Ensure(owner);
    }
    public static bool TryAddClick(UnitClick source, Status actor)
    {
        var groups = source?.GetComponent<SimultaneousSelectionGroups>();
        if (groups == null || !groups.Active || !ShiftDown || !SelectionSet.Eligible(actor)) return false;
        var primary = groups.turn.Context.SelectUnit;
        if (!SelectionSet.Eligible(primary)) return false;
        groups.Selection.Select(primary,true);
        groups.Selection.Select(actor,true);
        ToastMessageUI.Show($"{groups.Count}体を選択",ToastMessageUI.MessageType.Info);
        return true;
    }
    public static void NotePrimary(UnitClick source, Status actor)
    {
        var groups = source?.GetComponent<SimultaneousSelectionGroups>();
        if (groups != null && groups.Active && !groups.recalling) groups.Selection.Select(actor,ShiftDown);
    }
    public readonly struct MoveOrder
    {
        public readonly Status Actor;
        public readonly Vector3 From, Destination;
        public readonly int QuotedCost;
        public MoveOrder(Status actor,Vector3 destination,int cost){Actor=actor;From=actor.transform.position;Destination=destination;QuotedCost=cost;}
    }
    /// <summary>One legal step per actor; no path queue, attacks, free movement or future retries.</summary>
    public static List<MoveOrder> PlanMovement(GameSystems game,IReadOnlyList<Status> selection,Status primary,Vector3 goal,int budget)
    {
        var orders=new List<MoveOrder>();
        if(game?.MapCreate==null||game.MoveGenerator==null||game.APSystem==null||selection==null)return orders;
        // Planning uses the player's knowledge. The authoritative single-move commit checks physical occupancy later.
        var knownOccupied=KnownOccupiedCells(game);
        var actors=new List<Status>();
        foreach(var actor in selection)if(SelectionSet.Eligible(actor)&&!actors.Contains(actor))actors.Add(actor);
        actors.Sort((a,b)=>
        {
            if(a==primary&&b!=primary)return -1;if(b==primary&&a!=primary)return 1;
            int d=Distance(a.transform.position,goal).CompareTo(Distance(b.transform.position,goal));
            return d!=0?d:string.CompareOrdinal(a.ReflectionLifeId,b.ReflectionLifeId);
        });
        var reserved=new HashSet<Vector3Int>();
        var runtime=game.TurnGenerator?.Simultaneous;
        foreach(var actor in actors)
        {
            if(SpecialSkillRuntime.MovementBlocked(actor)||StatusEffectSystem.IsStunned(actor)||runtime?.CanAct(actor,out _)==false)continue;
            Vector3 from=actor.transform.position,best=default;int bestDistance=int.MaxValue,bestCost=int.MaxValue;bool found=false;
            foreach(var cell in game.MapCreate.SetPos)
            {
                var key=GridHelper.ToGridXZ(cell);
                if(reserved.Contains(key)||knownOccupied.Contains(key)||!game.MapCreate.IsLegalMove(actor,from,cell))continue;
                int cost=game.APSystem.CalcCost(APSystem.ActionType.Move,actor,from,cell);
                if(cost<0||cost>budget)continue;
                int distance=Distance(cell,goal);
                if(!found||distance<bestDistance||distance==bestDistance&&(cost<bestCost||cost==bestCost&&(cell.x<best.x||cell.x==best.x&&cell.z<best.z)))
                {found=true;best=cell;bestDistance=distance;bestCost=cost;}
            }
            if(!found)continue;
            orders.Add(new MoveOrder(actor,best,bestCost));reserved.Add(GridHelper.ToGridXZ(best));budget-=bestCost;
        }
        return orders;
    }
    static HashSet<Vector3Int> KnownOccupiedCells(GameSystems game)
    {
        var occupied=new HashSet<Vector3Int>();
        var actors=CombatRegistry.Enumerate();
        try
        {
            while(actors.MoveNext())
            {
                var actor=actors.Current;
                if(actor==null||!actor.IsAlive||actor.type>Type.Wall)continue;
                // Do not read an unobserved hostile position to choose an alternate destination.
                if(actor.team!=Team.Player&&game.VisionGenerator?.IsActorVisibleTo(Team.Player,actor)!=true)continue;
                occupied.Add(GridHelper.ToGridXZ(actor.transform.position));
            }
        }
        finally{actors.Dispose();}
        return occupied;
    }
    static int Distance(Vector3 a,Vector3 b)=>Mathf.Abs(Mathf.RoundToInt(a.x-b.x))+Mathf.Abs(Mathf.RoundToInt(a.z-b.z));
    public static bool TryMoveGroup(UnitClick source,Vector3 goal)
    {
        var groups=source?.GetComponent<SimultaneousSelectionGroups>();
        if(groups==null||!groups.Active||!groups.turn.Simultaneous.Settings.groupMovement||groups.Count<2)return false;
        int count=groups.ExecuteGroupMove(goal);
        ToastMessageUI.Show(count>0?$"部隊移動：{count}体" : "部隊移動できません：AP・範囲・配置を確認",count>0?ToastMessageUI.MessageType.Info:ToastMessageUI.MessageType.Warning);
        return true;
    }
    public int ExecuteGroupMove(Vector3 goal)
    {
        if(!Active||!turn.Simultaneous.Settings.groupMovement||turn.Simultaneous.Paused||turn.DeveloperPlayerAIEnabled
            ||!(turn.CurrentState is PlayerMove move)||move.BuildMode||move.SummonMode)return 0;
        var primary=turn.Context.SelectUnit;
        var orders=PlanMovement(turn.Systems,Selection.Selected,primary,goal,turn.Simultaneous.AvailableAP(Team.Player));
        int moved=0;
        foreach(var order in orders)
        {
            if(turn.IsGameOver||turn.Simultaneous.Paused)break;
            if(order.Actor==null||!order.Actor.IsAlive||order.Actor.transform.position!=order.From)continue;
            if(click.TryGroupSingleMove(order.Actor,order.Destination))moved++;
        }
        return moved;
    }
    static bool ShiftDown => Keyboard.current != null && (Keyboard.current.leftShiftKey.isPressed || Keyboard.current.rightShiftKey.isPressed);
    public static bool RouteHotkeys(TurnGenerator owner)
    {
        var groups = owner?.Systems?.UnitClick?.GetComponent<SimultaneousSelectionGroups>();
        return groups != null && groups.HandleHotkeys();
    }
    bool HandleHotkeys()
    {
        if (!Active || turn.IsGameOver || turn.Simultaneous.Paused || turn.DeveloperPlayerAIEnabled
            || !(turn.CurrentState is PlayerMove move) || move.BuildMode || move.SummonMode) return false;
        var selectedObject=UnityEngine.EventSystems.EventSystem.current?.currentSelectedGameObject;
        if (selectedObject != null && (selectedObject.GetComponentInParent<TMPro.TMP_InputField>() != null || selectedObject.GetComponentInParent<UnityEngine.UI.InputField>() != null)) return false;
        var keyboard=Keyboard.current;
        if(keyboard==null) return false;
        bool control=keyboard.leftCtrlKey.isPressed || keyboard.rightCtrlKey.isPressed;
        bool alt=keyboard.leftAltKey.isPressed || keyboard.rightAltKey.isPressed;
        if(!control && turn.Simultaneous.Settings.groupRecallWithAlt && !alt) return false;
        for(int i=0;i<NumberKeys.Length;i++) if(keyboard[NumberKeys[i]].wasPressedThisFrame)
        {
            if(control)
            {
                if(Count==0) Selection.Select(turn.Context.SelectUnit,false);
                bool stored=Selection.Store(i);
                ToastMessageUI.Show(stored ? $"部隊{i+1}：{Count}体を登録" : "味方の駒を選択してください",ToastMessageUI.MessageType.Info);
            }
            else if(Selection.Recall(i))
            {
                recalling=true;
                try { click.SelectFromGroup(Selection.Selected[0]); }
                finally { recalling=false; }
                ToastMessageUI.Show($"部隊{i+1}：{Count}体を選択",ToastMessageUI.MessageType.Info);
            }
            else ToastMessageUI.Show($"部隊{i+1}は未登録です",ToastMessageUI.MessageType.Info);
            return true;
        }
        return false;
    }
    void OnDestroy() => Selection.Clear();
}
