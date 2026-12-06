using System;
using System.Collections.Generic;

/// <summary>Conservative own-faction projection of the exact registered clocks; random bonuses are excluded unless guaranteed.</summary>
public sealed class RealtimeEconomyForecast
{
    public Team Team;
    public double HorizonSeconds, FirstMandatoryShortageSeconds=double.PositiveInfinity, FirstInputShortageSeconds=double.PositiveInfinity;
    public RealtimeResourceBundle Initial, Projected, Produced, Spent, Required, MandatoryDemand, InputDemand, OpeningIncome, Overflow;
    public int InitialCitizens, ProjectedCitizens, MandatoryFailureMask, InputFailureMask, ExpectedUnitHPDamage, ExpectedUnitDeaths;
    public int FirstPeriodMandatoryMask,FirstPeriodInputMask;
    public readonly double[] MandatoryShortageSeconds=new double[7],InputShortageSeconds=new double[7];
    public double MinimumBread;
    public bool ConservativeRandomBonuses=true;
    public static double Amount(RealtimeResourceBundle value,ResourceKind kind)
    {
        long raw;
        switch(kind)
        {
            case ResourceKind.Wood:raw=value.Wood;break;case ResourceKind.Stone:raw=value.Stone;break;case ResourceKind.Iron:raw=value.Iron;break;
            case ResourceKind.MagicOre:raw=value.MagicOre;break;case ResourceKind.Wheat:raw=value.Wheat;break;case ResourceKind.Bread:raw=value.Bread;break;
            case ResourceKind.Water:raw=value.Water;break;default:return 0;
        }
        return raw/(double)FactionState.ResourceData.Scale;
    }
}
public partial class EconomySystem
{
    bool realtimeForecasting;
    Team realtimeForecastTeam;
    long realtimeForecastAt,realtimeForecastStart;
    FactionState.ResourceData realtimeForecastStock,realtimeForecastEmpty;
    RealtimeResourceBundle realtimeForecastProduced,realtimeForecastSpent,realtimeForecastRequired,realtimeForecastMandatory,realtimeForecastInputs,realtimeForecastOpening;
    int realtimeForecastMandatoryMask,realtimeForecastInputMask,realtimeForecastDamage,realtimeForecastDeaths;
    long realtimeForecastFirstMandatory,realtimeForecastFirstInput;
    int realtimeForecastFirstPeriodMandatory,realtimeForecastFirstPeriodInput;
    readonly long[] realtimeForecastMandatoryAt=new long[7],realtimeForecastInputAt=new long[7];
    readonly Dictionary<string,int> realtimeForecastHP=new Dictionary<string,int>(StringComparer.Ordinal);
    FactionState.ResourceData RealtimeResources(Team team)
        => !realtimeForecasting?factionState.GetResources(team):team==realtimeForecastTeam?realtimeForecastStock:realtimeForecastEmpty;
    void AddRealtimeOutput(FactionState.ResourceData res,RealtimeResourceBundle value)
    {res.AddScaled(value);if(realtimeForecasting && ReferenceEquals(res,realtimeForecastStock))realtimeForecastProduced+=value;}
    bool TrySpendRealtimeScaled(FactionState.ResourceData res,RealtimeResourceBundle cost,bool input=false)
    {
        bool paid=res.TrySpendScaled(cost);
        if(realtimeForecasting && ReferenceEquals(res,realtimeForecastStock))
        {
            realtimeForecastRequired+=cost;if(input)realtimeForecastInputs+=cost;else realtimeForecastMandatory+=cost;
            if(paid)realtimeForecastSpent+=cost;
            else
            {
                var stock=res.CaptureScaled();int mask=0;
                if(stock.Wood<cost.Wood)mask|=1<<(int)ResourceKind.Wood;if(stock.Stone<cost.Stone)mask|=1<<(int)ResourceKind.Stone;
                if(stock.Iron<cost.Iron)mask|=1<<(int)ResourceKind.Iron;if(stock.MagicOre<cost.MagicOre)mask|=1<<(int)ResourceKind.MagicOre;
                if(stock.Wheat<cost.Wheat)mask|=1<<(int)ResourceKind.Wheat;if(stock.Bread<cost.Bread)mask|=1<<(int)ResourceKind.Bread;
                if(stock.Water<cost.Water)mask|=1<<(int)ResourceKind.Water;
                if(input){realtimeForecastInputMask|=mask;if(realtimeForecastFirstInput<0)realtimeForecastFirstInput=realtimeForecastAt;}
                else{realtimeForecastMandatoryMask|=mask;if(realtimeForecastFirstMandatory<0)realtimeForecastFirstMandatory=realtimeForecastAt;}
                if(realtimeForecastAt-realtimeForecastStart<=LegacyPeriodMs)
                {if(input)realtimeForecastFirstPeriodInput|=mask;else realtimeForecastFirstPeriodMandatory|=mask;}
                var times=input?realtimeForecastInputAt:realtimeForecastMandatoryAt;
                for(int i=0;i<7;i++)if((mask&(1<<i))!=0 && times[i]<0)times[i]=realtimeForecastAt;
            }
        }
        return paid;
    }
    void ApplyForecastUnpaidDamage(RealtimeActorClock clock)
    {
        var actor=clock.status;if(actor==null || !realtimeForecastHP.TryGetValue(clock.actor,out int hp) || hp<=0)return;
        int damage=R2EconomyRules.UnpaidDamage(hp,actor.MaxHP);hp-=damage;realtimeForecastHP[clock.actor]=hp;
        realtimeForecastDamage=(int)Math.Min(int.MaxValue,(long)realtimeForecastDamage+damage);
        if(hp==0)realtimeForecastDeaths++;
    }
    /// <summary>Runs the same payment/production functions on detached account and clock copies. Never reads the opponent account or clocks.</summary>
    public RealtimeEconomyForecast ForecastRealtime(Team team,double horizonSeconds)
    {
        if(!RealtimeEnabled || !realtimeInitialized || realtimeForecasting || realtimeSettlementDepth>0 || team!=Team.Player && team!=Team.Enemy
            || double.IsNaN(horizonSeconds) || double.IsInfinity(horizonSeconds) || horizonSeconds<=0)return null;
        horizonSeconds=Math.Min(600,horizonSeconds);
        var originalClocks=new List<RealtimeActorClock>(realtimeActors.Values);
        var originalPlayer=realtimePlayer;var originalEnemy=realtimeEnemy;long originalAt=realtimeSettledAt;
        int originalRotation=realtimeRotation,originalEnemyRotation=realtimeEnemyRotation;uint originalRandom=realtimeRandomState;
        var ownClock=team==Team.Player?originalPlayer:originalEnemy;
        var ownStock=factionState.GetResources(team);
        var result=new RealtimeEconomyForecast{Team=team,HorizonSeconds=horizonSeconds,Initial=ownStock.CaptureScaled(),InitialCitizens=ownStock.Citizen};
        try
        {
            realtimeForecasting=true;realtimeForecastTeam=team;realtimeForecastStart=originalAt;realtimeForecastAt=originalAt;
            realtimeForecastStock=new FactionState.ResourceData();realtimeForecastStock.RestoreScaled(result.Initial);realtimeForecastStock.Citizen=ownStock.Citizen;
            realtimeForecastEmpty=new FactionState.ResourceData();
            realtimeForecastProduced=realtimeForecastSpent=realtimeForecastRequired=realtimeForecastMandatory=realtimeForecastInputs=realtimeForecastOpening=default;
            realtimeForecastMandatoryMask=realtimeForecastInputMask=realtimeForecastDamage=realtimeForecastDeaths=0;
            realtimeForecastFirstMandatory=realtimeForecastFirstInput=-1;realtimeForecastHP.Clear();
            realtimeForecastFirstPeriodMandatory=realtimeForecastFirstPeriodInput=0;
            for(int i=0;i<7;i++)realtimeForecastMandatoryAt[i]=realtimeForecastInputAt[i]=-1;
            realtimePlayer=CopyNationClock(ownClock);realtimeEnemy=CopyNationClock(ownClock);realtimeActors.Clear();
            foreach(var original in originalClocks)
            {
                if(original.team!=team)continue;
                var copy=CopyActorClock(original);copy.status=original.status;realtimeActors.Add(copy.actor,copy);
                if(!copy.building && copy.status!=null)realtimeForecastHP[copy.actor]=copy.status.HP;
            }
            long end=originalAt+EconomyMilliseconds(horizonSeconds);
            result.MinimumBread=RealtimeEconomyForecast.Amount(result.Initial,ResourceKind.Bread);
            int budget=10000;
            while(budget-->0)
            {
                long due=EconomyMilliseconds(NextRealtimeDeadline);if(due>end)break;
                realtimeForecastAt=due;ProcessRealtimeDeadline(due);realtimeSettledAt=due;
                result.MinimumBread=Math.Min(result.MinimumBread,realtimeForecastStock.CaptureScaled().Bread/(double)FactionState.ResourceData.Scale);
            }
            result.Projected=realtimeForecastStock.CaptureScaled();result.ProjectedCitizens=realtimeForecastStock.Citizen;
            result.Produced=realtimeForecastProduced;result.Spent=realtimeForecastSpent;result.Required=realtimeForecastRequired;
            result.MandatoryDemand=realtimeForecastMandatory;result.InputDemand=realtimeForecastInputs;result.OpeningIncome=realtimeForecastOpening;
            result.Overflow=realtimeForecastStock.CaptureOverflowScaled();
            result.MandatoryFailureMask=realtimeForecastMandatoryMask;result.InputFailureMask=realtimeForecastInputMask;
            result.FirstPeriodMandatoryMask=realtimeForecastFirstPeriodMandatory;result.FirstPeriodInputMask=realtimeForecastFirstPeriodInput;
            result.ExpectedUnitHPDamage=realtimeForecastDamage;result.ExpectedUnitDeaths=realtimeForecastDeaths;
            if(realtimeForecastFirstMandatory>=0)result.FirstMandatoryShortageSeconds=(realtimeForecastFirstMandatory-originalAt)/1000d;
            if(realtimeForecastFirstInput>=0)result.FirstInputShortageSeconds=(realtimeForecastFirstInput-originalAt)/1000d;
            for(int i=0;i<7;i++)
            {result.MandatoryShortageSeconds[i]=realtimeForecastMandatoryAt[i]<0?double.PositiveInfinity:(realtimeForecastMandatoryAt[i]-originalAt)/1000d;
             result.InputShortageSeconds[i]=realtimeForecastInputAt[i]<0?double.PositiveInfinity:(realtimeForecastInputAt[i]-originalAt)/1000d;}
            return result;
        }
        finally
        {
            realtimeActors.Clear();foreach(var original in originalClocks)realtimeActors.Add(original.actor,original);
            realtimePlayer=originalPlayer;realtimeEnemy=originalEnemy;realtimeSettledAt=originalAt;realtimeRotation=originalRotation;realtimeEnemyRotation=originalEnemyRotation;realtimeRandomState=originalRandom;
            realtimeSorted.Clear();realtimeForecastHP.Clear();realtimeForecastStock=realtimeForecastEmpty=null;realtimeForecasting=false;
        }
    }
}
