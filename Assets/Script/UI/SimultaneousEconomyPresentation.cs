using System;
using TMPro;
using UnityEngine;

/// <summary>Lazy own-faction forecast using the same payment/recipe forecast as AI. No continuous UI board scan.</summary>
public sealed class SimultaneousEconomyPresentation
{
    readonly TurnGenerator turn;
    readonly StrategicEconomyForecast forecast=new StrategicEconomyForecast();
    AIBoardState board;
    StrategicProductionDemand demand;
    EconomyForecastResult near, far;
    double nextRefresh;
    int lastRound=-1;
    public SimultaneousEconomyPresentation(TurnGenerator turn){this.turn=turn;}
    static string Warning(EconomyForecastResult result)
        => result.BreadPaymentFailed ? "食料不足の恐れ" : result.UpkeepPaymentFailed ? "維持費不足の恐れ"
        : result.ImportantProductionStopped ? "加工材料不足の恐れ" : "必須支払を確保";
    public string Describe(ResourceKind resource)
    {
        if(turn?.Simultaneous?.Enabled!=true||turn.Simultaneous.Settings.combatVersion<3)return "";
        var s=turn.Systems;
        if(s?.UnitSetting==null||s.MoveGenerator==null||s.CrystalSystem==null||s.FactionState==null)return "";
        if(demand==null||turn.Context.Turn!=lastRound||turn.Simultaneous.Elapsed>=nextRefresh)
        {
            if(board==null||board.TurnCount!=turn.Context.Turn)board=new AIBoardState(s.MoveGenerator,s.AttackGenerator,s.APSystem,s.UnitSetting,s.CrystalSystem,s.VisionGenerator,s.BuildSystem,s.SummonSystem,s.FactionState,s.SubCrystalSystem,turn.Context.Turn,actorTeam:Team.Player);
            else board.Refresh();
            near=forecast.SimulateInvestment(board,null,1);far=forecast.SimulateInvestment(board,null,3);
            demand=forecast.Diagnose(board,false);
            lastRound=turn.Context.Turn;nextRefresh=turn.Simultaneous.Elapsed+5;
        }
        ResourceDemandState found=default;
        foreach(var entry in demand.Resources)if(entry.Resource==resource){found=entry;break;}
        string result=$"30秒あたり平均：生産 +{found.Production:0.#} / 必須支出 -{found.Mandatory:0.#}";
        result+=$"\n30秒先：{Warning(near)}\n90秒先：{Warning(far)}\n現在の施設・在庫を維持した予測（戦闘損失を除く）";
        if(resource==ResourceKind.Citizen)result+=$"\n市民はAP上限を増加。毎秒回復量は +{turn.Simultaneous.Settings.apPerSecond} のまま";
        return result;
    }
}
