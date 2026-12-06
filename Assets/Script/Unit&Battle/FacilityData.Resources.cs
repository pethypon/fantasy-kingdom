// =====================================================================
//  FacilityData.Resources — リソース充足/消費/加算/強化
// =====================================================================
public static partial class FacilityData
{
    // ==================================================================
    //  リソース充足チェック（建築コスト用）
    // ==================================================================
    public static bool CanAfford(FactionState.ResourceData res, ResourceCost cost)
    {
        return res != null && res.Citizen >= cost.Citizen && res.CanSpendScaled(RealtimeResourceBundle.From(cost));
    }

    // ==================================================================
    //  リソース充足チェック（生産入力・維持費用）
    // ==================================================================
    public static bool CanAffordProduction(FactionState.ResourceData res, ProductionBundle cost)
    {
        return res != null && res.Citizen >= cost.Citizen
            && res.CanSpendScaled(RealtimeResourceBundle.From(cost, FactionState.ResourceData.Scale));
    }

    // ==================================================================
    //  リソース消費（建築コスト用）
    // ==================================================================
    public static void Consume(FactionState.ResourceData res, ResourceCost cost)
    {
        if (res != null && res.Citizen >= cost.Citizen && res.TrySpendScaled(RealtimeResourceBundle.From(cost)))
            res.Citizen -= cost.Citizen;
    }

    // ==================================================================
    //  生産バンドル消費
    // ==================================================================
    public static void ConsumeProduction(FactionState.ResourceData res, ProductionBundle cost)
    {
        if (res != null && res.Citizen >= cost.Citizen
            && res.TrySpendScaled(RealtimeResourceBundle.From(cost, FactionState.ResourceData.Scale)))
            res.Citizen -= cost.Citizen;
    }

    // ==================================================================
    //  生産バンドル加算
    // ==================================================================
    public static void AddProduction(FactionState.ResourceData res, ProductionBundle output)
    {
        if (res == null) return;
        res.AddScaled(RealtimeResourceBundle.From(output, FactionState.ResourceData.Scale));
        res.Citizen = (int)System.Math.Min(int.MaxValue,(long)res.Citizen+System.Math.Max(0,output.Citizen));
    }

    // ==================================================================
    //  強化可否チェック
    // ==================================================================
    public static bool CanUpgrade(FactionState.ResourceData res, int currentAP,
                                  FacilityKind kind, int currentLevel)
    {
        int max = GetMaxLevel(kind);
        if (currentLevel >= max) return false;

        var next = GetLevel(kind, currentLevel + 1);
        if (currentAP < next.UpgradeAP) return false;
        return CanAfford(res, next.UpgradeCost);
    }

    // ==================================================================
    //  強化コスト消費
    // ==================================================================
    public static void ConsumeUpgrade(FactionState.ResourceData res, FactionState.APData apData,
                                      FacilityKind kind, int targetLevel)
    {
        var data = GetLevel(kind, targetLevel);
        Consume(res, data.UpgradeCost);
        apData.Current -= data.UpgradeAP;
    }
}
