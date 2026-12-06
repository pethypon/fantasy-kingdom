// =====================================================================
//  SimEffect — シミュレーション上のステータス効果
// =====================================================================
public struct SimEffect
{
    public StatusEffectType Debuff;
    public BuffType Buff;
    public int RemainingTurns;
    public bool Timed;
    public double RemainingSeconds, NextTickSeconds;
    public int DotSlices, DotRemainder;

    public bool IsDebuff => Debuff != StatusEffectType.None;
    public bool IsBuff => Buff != BuffType.None;

    public SimEffect(StatusEffectType debuff, int turns)
    {
        Debuff = debuff;
        Buff = BuffType.None;
        RemainingTurns = turns;
        Timed=false;RemainingSeconds=NextTickSeconds=0;DotSlices=DotRemainder=0;
    }

    public SimEffect(BuffType buff, int turns)
    {
        Debuff = StatusEffectType.None;
        Buff = buff;
        RemainingTurns = turns;
        Timed=false;RemainingSeconds=NextTickSeconds=0;DotSlices=DotRemainder=0;
    }
}
