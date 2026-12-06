using System.Collections.Generic;
using UnityEngine;

public class APSystem : MonoBehaviour
{
    public const int MaximumSkillAP = 25;
    public enum ActionType { Move, Attack, Build }
    public static int MaximumAP => Mathf.Clamp(GameAuthoringRules.Active?.maximumAP ?? GameConstants.MaxAP, 3, GameConstants.MaxAP);
    public static int BaseMoveCost => Mathf.Clamp(GameAuthoringRules.Active?.moveAP ?? GameConstants.BaseMoveAPCost, 1, GameConstants.MaxAuthoredActionAPCost);
    public static int BaseAttackCost => Mathf.Clamp(GameAuthoringRules.Active?.attackAP ?? GameConstants.BaseAttackAPCost, 1, GameConstants.MaxAuthoredActionAPCost);

    // ==== コスト定義 ====
    static readonly Dictionary<ActionType, int> BaseCost =
        new Dictionary<ActionType, int>
        {
            { ActionType.Move,   2 },
            { ActionType.Attack, 3 },
        };

    static readonly HashSet<Kind> HeightCostExempt =
        new HashSet<Kind> { Kind.Assassin };

    const int HeightCost = 2;

    // ==== GameGenerator.Awake() で初期化される ====
    private FactionState _factionState;
    MapCreate mapCreate;

    public event System.Action<Team> OnNonMoveAction;

    public void Init(FactionState factionState, MapCreate map = null)
    {
        _factionState = factionState;
        mapCreate = map;
    }

    // ==== コスト計算 ====
    public int CalcCost(ActionType action, Status obj,
                        Vector3 from = default, Vector3 to = default)
    {
        if (action == ActionType.Move) return CalcMoveCostPreview(obj, from, to, obj.Fatigue, obj.HasMovedThisTurn, true);
        if (action == ActionType.Attack) return CalcAttackCostPreview(obj, obj.Fatigue, true);
        int cost = BaseCost[action];
        cost = (int)System.Math.Min(int.MaxValue, (long)cost + SimultaneousResourceRules.Fatigue(obj, obj.Fatigue));
        return Mathf.Max(1, cost);
    }

    /// <summary>Formal attack quote at projected fatigue; free action tokens are never consumed by a preview.</summary>
    public int CalcAttackCostPreview(Status obj, int fatigue, bool allowAvailableFreeAttack = true)
    {
        var runtime=SimultaneousResourceRules.Runtime(obj);
        int basis=runtime?.CombatV03 == true ? runtime.Settings.normalAttackBaseAP : BaseAttackCost;
        int cost = (int)System.Math.Min(int.MaxValue, (long)basis + SimultaneousResourceRules.Fatigue(obj, fatigue));
        cost = SpecialSkillRuntime.AttackAPAdjustment(obj, cost);
        if (allowAvailableFreeAttack && SpecialSkillRuntime.HasFreeAttackAP(obj)) return 0;
        return Mathf.Max(1, cost);
    }

    /// <summary>Same formal move quote with a private projected fatigue/first-move state; never mutates an actor.</summary>
    public int CalcMoveCostPreview(Status obj, Vector3 from, Vector3 to, int fatigue, bool hasMoved,
        bool allowAvailableFreeMove = false)
    {
        if (SpecialSkillRuntime.HasAssassinPassive(obj)) return SpecialSkillDefinition.AssassinMoveAP;
        var map = mapCreate != null ? mapCreate : obj?.RuntimeSystems?.MapCreate;
        if (map != null && map.Environment.IsCaveConnection(from, to)) return TerrainEnvironmentRuntime.CaveUseAP;
        int cost = (int)System.Math.Min(int.MaxValue, (long)BaseMoveCost + SimultaneousResourceRules.Fatigue(obj, fatigue));
        long movementCost = (long)cost + HeightBonus(obj.kind, from, to);
        movementCost += StatusEffectSystem.GetMoveAPCostBonus(obj);
        // Swift posture is reset by the real owner-turn boundary, not by each projected step.
        if (obj.specialAbility == SpecialAbility.SwiftPosture && !hasMoved)
            movementCost -= (int)SpecialAbilitySystem.SwiftPostureMoveReduction;
        if (map != null) movementCost += map.Environment.MoveAPAdjustment(from, to);
        if (allowAvailableFreeMove && SpecialSkillRuntime.HasFreeMoveAP(obj)) return 0;
        return (int)System.Math.Max(1, System.Math.Min(int.MaxValue, movementCost));
    }

    // ==== AP 判定 ====
    public bool CanAct(Team team, ActionType action, Status obj,
                       Vector3 from = default, Vector3 to = default)
        => (SimultaneousResourceRules.Runtime(obj)?.Enabled != true || SimultaneousResourceRules.Runtime(obj).CanAct(obj,out _))
            && !(action == ActionType.Attack && (SummonTurnRules.AttackLocked(obj) || NormalAttackTurnRules.Exhausted(obj)))
            && !(action == ActionType.Attack && SimultaneousResourceRules.Runtime(obj)?.AttackCooldownRemaining(obj) > 1e-8)
            && !(action == ActionType.Attack && SimultaneousResourceRules.Runtime(obj)?.PostMoveAttackDelayRemaining(obj) > 1e-8)
            && !(action == ActionType.Move && SimultaneousResourceRules.Runtime(obj)?.MoveCooldownRemaining(obj) > 1e-8)
            && _factionState.GetAP(team) >= CalcCost(action, obj, from, to);

    // ==== AP 消費 + 疲労更新 ====
    public void Consume(Team team, ActionType action, Status obj,
                        Vector3 from = default, Vector3 to = default)
    {
        int cost = CalcCost(action, obj, from, to);
        if (action != ActionType.Move) OnNonMoveAction?.Invoke(team);
        if (cost == 0 && (action == ActionType.Move || action == ActionType.Attack))
            SpecialSkillRuntime.ConsumeFreeAP(obj, action == ActionType.Move);
        _factionState.ModifyAP(team, -cost);
        SimultaneousResourceRules.AddFatigue(obj, 1 + GameConstants.GetExtraFatiguePerAction(obj.kind));
        if(action==ActionType.Move) SimultaneousResourceRules.Runtime(obj)?.RecordVoluntaryMove(obj,from,to);
        if (DevelopmentLog.IsEnabled()) DevelopmentLog.Log($"[APSystem] {team} / {action}  コスト:{cost}  残AP:{_factionState.GetAP(team)}  疲労:{obj.Fatigue}");
    }
    /// <summary>Settle the integer quote accepted at command start, never a later fatigue-dependent price.</summary>
    internal void ConsumeReservedAttack(Status actor,int quote,AbilityResetScope freeScope)
    {
        OnNonMoveAction?.Invoke(actor.team);
        SpecialSkillRuntime.ConsumeReservedFreeAttack(actor,freeScope);
        _factionState.ModifyAP(actor.team,-quote);
        SimultaneousResourceRules.AddFatigue(actor,1+GameConstants.GetExtraFatiguePerAction(actor.kind));
    }

    // ==== ターン開始時 AP リセット ====
    public void ResetAP(Team team)
    {
        if (_factionState == null) return;
        _factionState.UpdateCitizenAPBonus(team);
        var apData = _factionState.GetAPData(team);
        int prevCurrent = apData.Current;
        if (GetComponent<TurnGenerator>()?.Simultaneous?.Enabled != true || team != Team.Player && team != Team.Enemy) _factionState.ResetAPForTurn(team);
        if (DevelopmentLog.IsEnabled()) DevelopmentLog.Log($"[APSystem] {team} AP リセット: Reset={apData.Reset} Plus={apData.Plus} Minus={apData.Minus} → {apData.Current} (前ターン残={prevCurrent})");
    }

    // ==== 疲労リセット ====
    public void ResetFatigue(Transform unitParent)
    {
        bool simultaneous=GetComponent<TurnGenerator>()?.Simultaneous?.Enabled == true;
        foreach (Status s in unitParent.GetComponentsInChildren<Status>())
        {
            if (s.type == Type.Unit && !(simultaneous && (s.team == Team.Player || s.team == Team.Enemy))) s.Fatigue = 0;
        }
    }

    // ==== スキルAP判定 ====
    public bool CanUseSkill(Team team, int apCost)
        => apCost >= 0 && _factionState.GetAP(team) >= Mathf.Min(MaximumSkillAP, apCost);

    // ==== スキルAPコスト計算（Special Ability: 省力化対応） ====
    public int CalcSkillCost(int baseCost, Status obj)
    {
        var runtime=SimultaneousResourceRules.Runtime(obj);
        if(runtime?.IsResolvingSkill == true) return runtime.ResolvingSkillCost;
        int reduction = SpecialAbilitySystem.GetSkillAPReduction(obj);
        return Mathf.Clamp(baseCost - reduction, 1, MaximumSkillAP);
    }

    // ==== スキルAP消費 + 疲労更新 ====
    public void ConsumeSkill(Team team, int apCost, Status obj)
    {
        // Special Ability: 省力化（最初のスキルのAP消費-1）
        int actualCost = CalcSkillCost(apCost, obj);
        OnNonMoveAction?.Invoke(team);
        _factionState.ModifyAP(team, -actualCost);
        SimultaneousResourceRules.AddFatigue(obj, 1 + GameConstants.GetExtraFatiguePerAction(obj.kind));
        obj.FirstSkillUsedThisTurn = true;
        if(SimultaneousResourceRules.Runtime(obj)?.RealtimeV06==true)SpecialSkillRuntime.MarkLegacyFirstSkillConsumed(obj);
        if (DevelopmentLog.IsEnabled()) DevelopmentLog.Log($"[APSystem] {team} / Skill  コスト:{actualCost}(元:{apCost})  残AP:{_factionState.GetAP(team)}  疲労:{obj.Fatigue}");
    }

    // ==== AP返還（undo用） ====
    public void RefundAP(Team team, int amount)
    {
        _factionState.ModifyAP(team, amount);
        if (DevelopmentLog.IsEnabled()) DevelopmentLog.Log($"[APSystem] {team} AP返還: +{amount}  残AP:{_factionState.GetAP(team)}");
    }

    // ==== UI 表示などに使用 ====
    public int GetAP(Team team) => _factionState.GetAP(team);

    /// <summary>ターン開始時に回復する最大AP（UI表示用）</summary>
    public int GetMaxAP(Team team)
    {
        if (_factionState == null) return 0;
        var ap = _factionState.GetAPData(team);
        if (ap == null) return 0;
        return ap.Maximum;
    }

    // ==== 内部ヘルパー ====
    // ---- 建築の実行可否（AP + リソース）----
    public bool CanBuild(Team team, FacilityKind facility, FactionState factionState)
    {
        if (factionState == null || !FacilityData.IsAvailableFor(facility, team) || !FacilityData.Table.TryGetValue(facility, out var info)) return false;
        if (_factionState.GetAP(team) < info.APCost) return false;

        var res = team == Team.Player ? factionState.PlayerResources : factionState.EnemyResources;
        return FacilityData.CanAfford(res, info.BuildCost);
    }

    public bool CanBuild(Team team, FacilityDefinitionData definition, FactionState factionState)
    {
        if (definition == null || !definition.IsAvailable(team) || factionState == null) return false;
        var info = definition.GetInfo();
        return factionState.GetAP(team) >= info.APCost && FacilityData.CanAfford(factionState.GetResources(team), info.BuildCost);
    }

    public void ConsumeBuild(Team team, FacilityDefinitionData definition, FactionState factionState)
    {
        if (definition == null || factionState == null) return;
        var info = definition.GetInfo();
        OnNonMoveAction?.Invoke(team);
        factionState.ModifyAP(team, -info.APCost);
        FacilityData.Consume(factionState.GetResources(team), info.BuildCost);
    }

    /// <summary>Commit an already revalidated custom build price once. Does not multiply costs.</summary>
    public bool TryConsumeBuild(Team team, FacilityData.ResourceCost cost, int apCost, FactionState factionState)
    {
        if (factionState == null || (team != Team.Player && team != Team.Enemy) || apCost < 0
            || cost.Wood < 0 || cost.Stone < 0 || cost.Iron < 0 || cost.MagicOre < 0 || cost.Water < 0 || cost.Citizen < 0)
            return false;
        var resources = factionState.GetResources(team);
        if (resources == null || factionState.GetAP(team) < apCost || !FacilityData.CanAfford(resources, cost)) return false;
        FacilityData.Consume(resources, cost);
        factionState.ModifyAP(team, -apCost);
        OnNonMoveAction?.Invoke(team);
        return true;
    }

    // ---- 建築の AP + リソース消費 ----
    public void ConsumeBuild(Team team, FacilityKind facility, FactionState factionState)
    {
        if (!FacilityData.Table.TryGetValue(facility, out var info)) return;

        OnNonMoveAction?.Invoke(team);
        _factionState.ModifyAP(team, -info.APCost);

        var res = team == Team.Player ? factionState.PlayerResources : factionState.EnemyResources;
        FacilityData.Consume(res, info.BuildCost);

        if (DevelopmentLog.IsEnabled(AILogLevel.Verbose)) DevelopmentLog.Log($"[APSystem] {team} / Build({facility})  AP:{info.APCost}  残AP:{_factionState.GetAP(team)}");
    }

    // ---- 内部ヘルパー ----
    private int HeightBonus(Kind kind, Vector3 from, Vector3 to)
    {
        if (HeightCostExempt.Contains(kind)) return 0;
        int dy = GridHelper.ToGrid(to).y - GridHelper.ToGrid(from).y;
        return dy == 1 ? Mathf.Clamp(GameAuthoringRules.Active?.heightAP ?? HeightCost, 0, GameConstants.MaxAuthoredActionAPCost) : 0;
    }
}
