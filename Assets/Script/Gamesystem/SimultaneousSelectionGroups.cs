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
