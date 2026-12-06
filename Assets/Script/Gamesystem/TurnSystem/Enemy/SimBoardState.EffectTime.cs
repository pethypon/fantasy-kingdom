using System;
using UnityEngine;

public partial class SimBoardState
{
    static SimEffect TimedEffect(SimEffect value)
    {
        value.Timed=true;
        value.RemainingSeconds=Math.Max(0,value.RemainingTurns)*(value.IsDebuff?StatusEffectSystem.RealtimeSecondsPerTurn(value.Debuff):10);
        value.NextTickSeconds=value.Debuff==StatusEffectType.Poison?10:0;
        return value;
    }
    static void CaptureTimedEffects(Status actor,SimUnit unit,bool ownClock,double now)
    {
        long nowMs=(long)Math.Round(now*1000);
        for(int i=0;i<unit.Effects.Count;i++)
        {
            var projected=TimedEffect(unit.Effects[i]);
            // An enemy's visible status does not expose its private application/tick timestamp.
            if(ownClock && actor.ActiveEffects!=null) foreach(var effect in actor.ActiveEffects)
            {
                if(effect.debuffType!=projected.Debuff || effect.buffType!=projected.Buff) continue;
                projected.RemainingSeconds=StatusEffectSystem.RemainingSeconds(actor,effect);
                if(effect.realtimeInitialized && effect.debuffType==StatusEffectType.Poison)
                {
                    projected.NextTickSeconds=Math.Max(0,effect.nextTickAtMs-nowMs)/1000d;
                    projected.DotSlices=effect.dotSlices;projected.DotRemainder=effect.dotRemainder;
                }
                break;
            }
            unit.Effects[i]=projected;
        }
        var special=actor.Special;
        bool exact=ownClock && special?.realtimeInitialized==true;
        unit.IceBindRemaining=unit.IceBindTurns<=0?0:exact?Remaining(special.iceBindExpiresAtMs,nowMs):unit.IceBindTurns*3d;
        unit.DeathCurseRemaining=unit.DeathCurseTurns<=0?0:exact?Remaining(special.deathCurseExpiresAtMs,nowMs):unit.DeathCurseTurns*6d;
        unit.MartyrWardRemaining=unit.MartyrWardTurns<=0?0:exact?Remaining(special.martyrWardExpiresAtMs,nowMs):unit.MartyrWardTurns*10d;
        unit.ShieldStanceRemaining=!unit.ShieldStance?0:exact?Remaining(special.shieldStanceExpiresAtMs,nowMs):10;
        unit.VisionZeroRemaining=unit.VisionZeroTurns<=0?0:exact?Remaining(special.visionZeroExpiresAtMs,nowMs):unit.VisionZeroTurns*6d;
        unit.ScoutVisionPenaltyRemaining=unit.ScoutVisionPenaltyTurns<=0?0:exact?Remaining(special.scoutPenaltyExpiresAtMs,nowMs):unit.ScoutVisionPenaltyTurns*6d;
    }
    static double Remaining(long deadline,long now)=>Math.Max(0,deadline-now)/1000d;
    double NextSimulationDeadline(double next)
    {
        next=PositiveMinimum(next,1-APRecoveryFraction);
        foreach(var unit in Units)
        {
            if(!unit.IsAlive)continue;
            next=PositiveMinimum(next,unit.IceBindRemaining);next=PositiveMinimum(next,unit.DeathCurseRemaining);
            next=PositiveMinimum(next,unit.MartyrWardRemaining);next=PositiveMinimum(next,unit.ShieldStanceRemaining);
            next=PositiveMinimum(next,unit.VisionZeroRemaining);next=PositiveMinimum(next,unit.ScoutVisionPenaltyRemaining);
            if(unit.TimedRecovery)
            {next=PositiveMinimum(next,unit.HPRecoveryRemaining);next=PositiveMinimum(next,unit.BarrierRecoveryRemaining);}
            foreach(var effect in unit.Effects) if(effect.Timed)
            {
                next=PositiveMinimum(next,effect.RemainingSeconds);
                if(effect.Debuff==StatusEffectType.Poison)next=PositiveMinimum(next,effect.NextTickSeconds);
            }
        }
        return next;
    }
    static double PositiveMinimum(double basis,double other)=>other>1e-7?Math.Min(basis,other):basis;
    void AdvanceTimedEffects(double step)
    {
        foreach(var unit in Units)
        {
            if(!unit.IsAlive)continue;
            unit.IceBindRemaining=Math.Max(0,unit.IceBindRemaining-step); if(unit.IceBindRemaining<=1e-7)unit.IceBindTurns=0;
            unit.DeathCurseRemaining=Math.Max(0,unit.DeathCurseRemaining-step);if(unit.DeathCurseRemaining<=1e-7)unit.DeathCurseTurns=0;
            unit.MartyrWardRemaining=Math.Max(0,unit.MartyrWardRemaining-step);if(unit.MartyrWardRemaining<=1e-7)unit.MartyrWardTurns=0;
            unit.ShieldStanceRemaining=Math.Max(0,unit.ShieldStanceRemaining-step);if(unit.ShieldStanceRemaining<=1e-7)unit.ShieldStance=false;
            unit.VisionZeroRemaining=Math.Max(0,unit.VisionZeroRemaining-step);if(unit.VisionZeroRemaining<=1e-7 && unit.VisionZeroTurns>0){unit.VisionZeroTurns=0;unit.CapturedVisionCells=null;}
            unit.ScoutVisionPenaltyRemaining=Math.Max(0,unit.ScoutVisionPenaltyRemaining-step);if(unit.ScoutVisionPenaltyRemaining<=1e-7 && unit.ScoutVisionPenaltyTurns>0){unit.ScoutVisionPenaltyTurns=0;unit.CapturedVisionCells=null;}
            for(int i=unit.Effects.Count-1;i>=0;i--)
            {
                var effect=unit.Effects[i];if(!effect.Timed)effect=TimedEffect(effect);
                effect.RemainingSeconds-=step;
                if(effect.Debuff==StatusEffectType.Poison)
                {
                    effect.NextTickSeconds-=step;
                    while(unit.IsAlive && effect.NextTickSeconds<=1e-7 && effect.NextTickSeconds<=effect.RemainingSeconds+1e-7)
                    {
                        int amount=StatusEffectSystem.NextPoisonSlice(GameConstants.PoisonDamagePerTurn,ref effect.DotRemainder);
                        effect.DotSlices++;effect.NextTickSeconds+=10;
                        if(amount>0 && !unit.WildBossProtected)
                        {
                            if(unit.UsesBarrier)unit.Barrier=BarrierSystem.Absorb(unit.Barrier,amount,out amount);
                            unit.ApplyHpDirectDamage(amount);
                        }
                    }
                }
                if(effect.RemainingSeconds<=1e-7){unit.Effects.RemoveAt(i);unit.CapturedVisionCells=null;}
                else unit.Effects[i]=effect;
            }
        }
        RemoveDeadFromOccupied();
    }
}
