using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 両チームの NationState を束ねる薄いラッパー。
/// 既存コードの Team パラメータ付き API をそのまま維持する。
/// </summary>
public class FactionState : MonoBehaviour
{
    internal SimultaneousRuntime Simultaneous { get; set; }
    public CampaignRewards Rewards { get; internal set; }

    // ==== 共有型定義（既存コードとの互換性維持） ====
    [System.Serializable]
    public class APData
    {
        [Header("現在の AP")] public int Current = 30;
        [Header("リセット値")] public int Reset = 30;
        [Header("ボーナス")] public int Plus = 0;
        [Header("ペナルティ")] public int Minus = 0;

        public int Maximum => (int)System.Math.Max(3, System.Math.Min(APSystem.MaximumAP, (long)Reset + Plus - Minus));

        public void ResetForTurn()
        {
            Current = Maximum;
        }
    }

    [System.Serializable]
    public class ResourceData
    {
        [Header("基本資源")]
        public int Wood;
        public int Stone;
        public int Water;

        [Header("採掘資源")]
        public int MagicOre;

        [Header("精錬資源")]
        public int Iron;

        [Header("食料")]
        public int Wheat;
        public int Bread;

        [Header("人口")]
        public int Citizen;
    }

    // ==== 各国への参照 ====
    [Header("国")]
    public NationState PlayerNation;
    public NationState EnemyNation;

    /// <summary>Team から NationState を取得</summary>
    public NationState GetNation(Team team) => team == Team.Player ? PlayerNation : EnemyNation;

    // ==== 後方互換プロパティ ====
    public APData PlayerAP => PlayerNation.AP;
    public APData EnemyAP => EnemyNation.AP;
    public ResourceData PlayerResources => PlayerNation.Resources;
    public ResourceData EnemyResources => EnemyNation.Resources;

    public int PlayerSubCrystals
    {
        get => PlayerNation.SubCrystals;
        set => PlayerNation.SubCrystals = Mathf.Clamp(value, 0, GameConstants.InitialSubCrystals);
    }
    public int EnemySubCrystals
    {
        get => EnemyNation.SubCrystals;
        set => EnemyNation.SubCrystals = Mathf.Clamp(value, 0, GameConstants.InitialSubCrystals);
    }

    public List<int> PlayerPendingReturns => PlayerNation.PendingReturns;
    public List<int> EnemyPendingReturns => EnemyNation.PendingReturns;

    // ==== 経済ステータス（後方互換） ====
    public int PlayerCitizenCapacity
    {
        get => PlayerNation.CitizenCapacity;
        set => PlayerNation.CitizenCapacity = value;
    }
    public int PlayerResourceCapacity
    {
        get => PlayerNation.ResourceCapacity;
        set => PlayerNation.ResourceCapacity = value;
    }
    public int PlayerBarracksXP
    {
        get => PlayerNation.BarracksXP;
        set => PlayerNation.BarracksXP = value;
    }
    public int EnemyCitizenCapacity
    {
        get => EnemyNation.CitizenCapacity;
        set => EnemyNation.CitizenCapacity = value;
    }
    public int EnemyResourceCapacity
    {
        get => EnemyNation.ResourceCapacity;
        set => EnemyNation.ResourceCapacity = value;
    }
    public int EnemyBarracksXP
    {
        get => EnemyNation.BarracksXP;
        set => EnemyNation.BarracksXP = value;
    }

    // ==== AP 取得 / 設定 ====
    public APData MonsterAP = new APData();
    public APData IntruderAP = new APData();
    public APData GetAPData(Team team)
    {
        switch (team)
        {
            case Team.Player: return PlayerAP;
            case Team.Enemy: return EnemyAP;
            case Team.Monster: return MonsterAP;
            case Team.Intruder: return IntruderAP;
            default: throw new System.ArgumentOutOfRangeException(nameof(team));
        }
    }
    public int GetAP(Team team) => Simultaneous?.Enabled == true && (team == Team.Player || team == Team.Enemy)
        ? Simultaneous.AvailableAP(team) : GetAPData(team).Current;
    public void SetAP(Team team, int value)
    {
        var data = GetAPData(team);
        data.Current = Mathf.Clamp(value, 0, data.Maximum);
    }
    public void ModifyAP(Team team, int delta)
    {
        var data = GetAPData(team);
        data.Current = (int)System.Math.Max(0, System.Math.Min(data.Maximum, (long)data.Current + delta));
    }
    public void ResetAPForTurn(Team team) => GetAPData(team).ResetForTurn();

    /// <summary>Recalculate the actual population bonus after a turn, load or population change.</summary>
    public void UpdateCitizenAPBonus(Team team)
    {
        if (team != Team.Player && team != Team.Enemy) return;
        var nation = GetNation(team);
        if (nation == null || nation.Resources == null || nation.AP == null) return;
        nation.AP.Plus = (int)System.Math.Min(GameConstants.MaxAP, (long)System.Math.Max(0, nation.Resources.Citizen) * EconomySystem.CitizenAPBonus);
        nation.AP.Current = Mathf.Clamp(nation.AP.Current, 0, nation.AP.Maximum);
    }

    // ==== 資源取得 ====
    public ResourceData GetResources(Team team) => GetNation(team).Resources;

    // ==== 定数 ====
    public const int BaseResourceCap = 200;
    public const int BaseCitizenCap = 5;

    // ==== サブクリスタル ====
    public int GetSubCrystals(Team team) => GetNation(team).SubCrystals;
    public void ModifySubCrystals(Team team, int delta) => GetNation(team).SubCrystals = Mathf.Clamp(GetNation(team).SubCrystals + delta, 0, GameConstants.InitialSubCrystals);

    public void AddPendingReturn(Team team, int turns)
    {
        var nation = GetNation(team);
        nation.PendingReturns.Add(turns);
        if (DevelopmentLog.IsEnabled()) DevelopmentLog.Log($"[FactionState] AddPendingReturn: {team} {turns}ターン後に返却予定 (リスト件数={nation.PendingReturns.Count})");
    }

    public int GetMinPendingReturn(Team team)
    {
        var list = GetNation(team).PendingReturns;
        if (list.Count == 0) return 0;
        int min = int.MaxValue;
        foreach (var t in list)
            if (t < min) min = t;
        return min;
    }

    public int GetPendingReturnCount(Team team) => GetNation(team).PendingReturns.Count;

    public void TickPendingReturns(Team team)
    {
        var list = GetNation(team).PendingReturns;
        if (list == null)
        {
            Debug.LogError($"[FactionState] TickPendingReturns: {team} のリストが null です");
            GetNation(team).PendingReturns = new List<int>();
            return;
        }
        for (int i = list.Count - 1; i >= 0; i--)
        {
            list[i]--;
            if (DevelopmentLog.IsEnabled()) DevelopmentLog.Log($"[FactionState] {team} PendingReturn[{i}]: {list[i]+1}→{list[i]}");
            if (list[i] <= 0)
            {
                ModifySubCrystals(team, 1);
                list.RemoveAt(i);
                if (DevelopmentLog.IsEnabled()) DevelopmentLog.Log($"[FactionState] {team} サブクリスタル返却！ 現在={GetSubCrystals(team)} (残り待ち: {list.Count})");
            }
        }
    }

    // ==== 実効上限 ====
    public int GetResourceCap(Team team) => BaseResourceCap + GetNation(team).ResourceCapacity;
    public int GetCitizenCap(Team team) => BaseCitizenCap + GetNation(team).CitizenCapacity;
    public int GetBarracksXP(Team team) => 0; // Legacy data may be read, never grants experience.
}
