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
    RealtimeEconomyForecast realtimeNear,realtimeFar;
    long realtimeRevision=-1;
    public SimultaneousEconomyPresentation(TurnGenerator turn){this.turn=turn;}
    static string Warning(EconomyForecastResult result)
        => result.BreadPaymentFailed ? "食料不足の恐れ" : result.UpkeepPaymentFailed ? "維持費不足の恐れ"
        : result.ImportantProductionStopped ? "加工材料不足の恐れ" : "必須支払を確保";
    public string Describe(ResourceKind resource)
    {
        if(turn?.Simultaneous?.Enabled!=true||turn.Simultaneous.Settings.combatVersion<3)return "";
        var s=turn.Systems;
        if(turn.Simultaneous.Settings.combatVersion>=6)return DescribeRealtime(resource);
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
    string DescribeRealtime(ResourceKind resource)
    {
        var economy=turn.Systems?.EconomySystem;if(economy==null)return "";
        if(realtimeNear==null || turn.Simultaneous.Elapsed>=nextRefresh || realtimeRevision!=turn.Simultaneous.ActionRevision)
        {
            realtimeNear=economy.ForecastRealtime(Team.Player,30);realtimeFar=economy.ForecastRealtime(Team.Player,90);
            realtimeRevision=turn.Simultaneous.ActionRevision;nextRefresh=turn.Simultaneous.Elapsed+5;
        }
        if(realtimeNear==null || realtimeFar==null)return "経済時計の開始後に予測します";
        if(resource==ResourceKind.Citizen)
            return $"市民：30秒先 {realtimeNear.ProjectedCitizens}人 / 90秒先 {realtimeFar.ProjectedCitizens}人\n住宅と食料が必要。AP回復は毎秒+2で固定";
        double nearStock=RealtimeEconomyForecast.Amount(realtimeNear.Projected,resource),farStock=RealtimeEconomyForecast.Amount(realtimeFar.Projected,resource);
        double produced=RealtimeEconomyForecast.Amount(realtimeNear.Produced,resource),spent=RealtimeEconomyForecast.Amount(realtimeNear.Required,resource);
        string text=$"30秒先 {nearStock:0.#}（生産 +{produced:0.#} / 必要 -{spent:0.#}）\n90秒先 {farStock:0.#}";
        int bit=1<<(int)resource;
        if((realtimeFar.MandatoryFailureMask&bit)!=0)text+=$"\n必須支払が不足する見込み：{realtimeFar.MandatoryShortageSeconds[(int)resource]:0.#}秒後";
        else if((realtimeFar.InputFailureMask&bit)!=0)text+=$"\n加工材料が不足する見込み：{realtimeFar.InputShortageSeconds[(int)resource]:0.#}秒後";
        double overflow=RealtimeEconomyForecast.Amount(realtimeFar.Overflow,resource);if(overflow>0)text+=$"\n保管上限による余剰：{overflow:0.#}";
        return text+"\n現在の施設・駒を維持した予測。偶発ボーナス・戦闘損失は含みません";
    }
}
