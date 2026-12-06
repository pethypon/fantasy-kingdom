using UnityEngine;

// =====================================================================
//  AIMinimaxEngine.Zobrist — Zobristハッシュ (トランスポジションテーブル用)
//
//  事前生成した乱数テーブルでユニットごとにXOR合成する。
//  旧実装: 乗算チェーン（順序依存・衝突率高）
//  新実装: XOR合成（順序非依存・衝突率低）
// =====================================================================
public partial class AIMinimaxEngine
{
    static readonly long[,,] ZobristPosition;  // [x, z, team*kindCount+kind]
    static readonly long[,,] ZobristCommanderPosition; // [x, z, team], separate from ordinary actors of the same kind
    static readonly long[] ZobristHP;           // [hp] (0-999)
    static readonly long[] ZobristAP;           // [ap] (0-99)
    const int ZobristBoardSize = 64;
    const int ZobristKindCount = 32;
    const int ZobristHPRange = 1000;
    const int ZobristAPRange = 100;

    static AIMinimaxEngine()
    {
        var rng = new System.Random(42); // 固定シードで決定論的
        ZobristPosition = new long[ZobristBoardSize, ZobristBoardSize, 2 * ZobristKindCount];
        for (int x = 0; x < ZobristBoardSize; x++)
            for (int z = 0; z < ZobristBoardSize; z++)
                for (int tk = 0; tk < 2 * ZobristKindCount; tk++)
                    ZobristPosition[x, z, tk] = NextLong(rng);

        ZobristHP = new long[ZobristHPRange];
        for (int i = 0; i < ZobristHPRange; i++)
            ZobristHP[i] = NextLong(rng);

        ZobristAP = new long[ZobristAPRange];
        for (int i = 0; i < ZobristAPRange; i++)
            ZobristAP[i] = NextLong(rng);

        ZobristCommanderPosition = new long[ZobristBoardSize, ZobristBoardSize, 2];
        for (int x = 0; x < ZobristBoardSize; x++)
            for (int z = 0; z < ZobristBoardSize; z++)
                for (int team = 0; team < 2; team++)
                    ZobristCommanderPosition[x, z, team] = NextLong(rng);
    }

    static long NextLong(System.Random rng)
    {
        byte[] buf = new byte[8];
        rng.NextBytes(buf);
        return System.BitConverter.ToInt64(buf, 0);
    }

    /// <summary>盤面のZobristハッシュ（順序非依存XOR合成）</summary>
    static long BoardHash(SimBoardState board)
    {
        long h = 0;
        for (int i = 0; i < board.Units.Count; i++)
        {
            var u = board.Units[i];
            if (!u.IsAlive) continue;

            // Old independent HP XORs aliased swapped HP between actors; horizontal position
            // alone also lost height, facing and skill state. Bind semantic state to this actor.
            h ^= SemanticUnitHash(u);

            int x = Mathf.Clamp(u.Position.x, 0, ZobristBoardSize - 1);
            int z = Mathf.Clamp(u.Position.z, 0, ZobristBoardSize - 1);
            int teamIdx = u.Team == Team.Enemy ? 0 : 1;
            int kindIdx = Mathf.Clamp((int)u.Kind, 0, ZobristKindCount - 1);
            int tk = teamIdx * ZobristKindCount + kindIdx;

            h ^= ZobristPosition[x, z, tk];
            h ^= ZobristHP[Mathf.Clamp(u.HP, 0, ZobristHPRange - 1)];
            if (u.IsPrimaryCommander) h ^= ZobristCommanderPosition[x, z, teamIdx];
            if (u.WildBossProtected) h ^= RecoveryHash((ulong)(uint)(x + z * ZobristBoardSize + tk * 4096) ^ 0xB5AD4ECEDA1CE2A9UL);
            if (u.Type == Type.Unit)
            {
                ulong slot = (ulong)(uint)x | (ulong)(uint)z << 6 | (ulong)(uint)tk << 12;
                ulong barrierState = (ulong)(uint)u.Barrier | (ulong)(uint)u.MaxBarrier << 32;
                h ^= RecoveryHash(barrierState ^ (slot * 0x9E3779B97F4A7C15UL));
                ulong barrierRecovery = (ulong)(uint)Mathf.Clamp(u.BarrierSafeTurns, 0, 4)
                    | (u.BarrierDamaged ? 8UL : 0) | (u.BarrierLastRound == board.TurnCount ? 16UL : 0)
                    | (u.BarrierHasRecovered ? 32UL : 0) | (u.BarrierHasOwnTurnBaseline ? 64UL : 0)
                    | (u.BarrierFullHPObserved ? 128UL : 0)
                    | (u.BarrierRuleRevision == BarrierSystem.RecoveryRuleRevision ? 256UL : 0)
                    | (u.EngineerBarrierConfigured ? 512UL : 0);
                ulong damageAge = u.BarrierLastDamagedRound < 0 ? 5UL
                    : (ulong)System.Math.Min(4,System.Math.Max(0,(long)board.TurnCount-u.BarrierLastDamagedRound));
                h ^= RecoveryHash((slot << 10) ^ (damageAge << 7) ^ barrierRecovery ^ 0xD1B54A32D192ED03UL);
                ulong recovery = (ulong)(uint)Mathf.Clamp(u.NaturalRecoverySafeTurns, 0, NaturalRecoverySystem.SafeTurnThreshold)
                    | (u.NaturalRecoveryHasBaseline ? 8UL : 0) | (u.NaturalRecoveryHpLost ? 16UL : 0)
                    | (u.NaturalRecoveryLastRound == board.TurnCount ? 32UL : 0);
                if (recovery != 0)
                {
                    // Recovery changes future HP even when current HP/position match another node.
                    // Mix its bounded semantic state with the actor slot, without a large random table.
                    h ^= RecoveryHash((slot << 6) | recovery);
                }
            }
        }
        h ^= ZobristAP[Mathf.Clamp(board.EnemyAP, 0, ZobristAPRange - 1)];
        h ^= ZobristAP[Mathf.Clamp(board.PlayerAP, 0, ZobristAPRange - 1)] << 1;
        h ^= RecoveryHash((ulong)(uint)board.TurnCount ^ ((ulong)(uint)board.RealActorTeam << 32));
        h ^= RecoveryHash((ulong)(uint)board.EnemyAPReset | (ulong)(uint)board.PlayerAPReset << 32);
        h ^= RecoveryHash(((ulong)(uint)board.EnemySummons | (ulong)(uint)board.PlayerSummons << 32) ^ 0x7C8B51D0F926AE43UL);
        if (board.Simultaneous)
        {
            ulong time = 0x23CE87B1DF3095A4UL;
            MixSemantic(ref time, Milliseconds(board.SimulationSeconds)); MixSemantic(ref time, Milliseconds(board.RoundSecondsRemaining));
            MixSemantic(ref time, Milliseconds(board.APRecoveryFraction));
            MixSemantic(ref time, Milliseconds(board.GlobalFatigueFraction)); MixSemantic(ref time, board.IndividualFatigue ? 1 : 0); MixSemantic(ref time, board.EnemyReservedAP); MixSemantic(ref time, board.PlayerReservedAP);
            MixSemantic(ref time, Milliseconds(board.EnemyActionCooldown)); MixSemantic(ref time, Milliseconds(board.PlayerActionCooldown));
            MixSemantic(ref time, Milliseconds(board.EnemySummonCooldown)); MixSemantic(ref time, Milliseconds(board.PlayerSummonCooldown));
            MixSemantic(ref time, Milliseconds(board.AttackCycleSeconds)); MixSemantic(ref time, Milliseconds(board.AttackWindupSeconds));
            MixSemantic(ref time, board.NormalAttackBaseAP); MixSemantic(ref time, board.APPerSecond);
            MixSemantic(ref time, board.FatigueMaximum); MixSemantic(ref time, Milliseconds(board.FatigueRecoverySeconds));
            MixSemantic(ref time, Milliseconds(board.SummonLockSeconds)); MixSemantic(ref time, board.SummonAPMultiplier);
            MixSemantic(ref time, board.EnemyAvailableSummons); MixSemantic(ref time, board.PlayerAvailableSummons);
            MixSemantic(ref time, board.ReachedCommonBoundary ? 1 : 0);
            MixSemantic(ref time, board.CompleteRealtime ? 1 : 0);
            MixSemantic(ref time, board.ownSouls); MixSemantic(ref time, board.possibleOpponentSouls);
            MixSemantic(ref time, Milliseconds(board.PassiveSoulRemaining)); MixSemantic(ref time, board.PassiveSoulAmount);
            foreach (var attack in board.PendingAttacks)
            {
                MixSemantic(ref time, attack.Actor); MixSemantic(ref time, attack.Target); MixSemantic(ref time, attack.Cost);
                MixSemantic(ref time, Milliseconds(attack.Remaining)); MixSemantic(ref time, (int)attack.Order);
                MixSemantic(ref time, attack.Origin.x); MixSemantic(ref time, attack.Origin.z); MixSemantic(ref time,(int)attack.Facing);
            }
            h ^= RecoveryHash(time);
        }
        return h;
    }

    // Side-to-act is a search-node property, not a map property. Keep BoardHash's old
    // one-argument diagnostic/test API while separating Min and Max transpositions.
    static long SearchBoardHash(SimBoardState board, Team toAct)
        => BoardHash(board) ^ RecoveryHash((ulong)(uint)toAct ^ 0xB74EAE936AF46E21UL);

    static void MixSemantic(ref ulong hash, int value)
    { unchecked { hash = (ulong)RecoveryHash(hash ^ (uint)value); } }
    static int Milliseconds(double value) => (int)System.Math.Round(System.Math.Min(int.MaxValue / 1000d, System.Math.Max(0,value)) * 1000);
    static long SemanticUnitHash(SimUnit u)
    {
        ulong h = 0xDEADBEEF9312B51FUL;
        MixSemantic(ref h, u.Id); MixSemantic(ref h, (int)u.Team); MixSemantic(ref h, (int)u.Kind);
        MixSemantic(ref h, (int)u.Type); MixSemantic(ref h, (int)u.Facility);
        MixSemantic(ref h, u.Position.x); MixSemantic(ref h, u.Position.y); MixSemantic(ref h, u.Position.z);
        MixSemantic(ref h, u.HP); MixSemantic(ref h, u.MaxHP); MixSemantic(ref h, u.ATK); MixSemantic(ref h, u.DEF);
        MixSemantic(ref h, (int)u.Direction); MixSemantic(ref h, u.Barrier); MixSemantic(ref h, u.MaxBarrier);
        MixSemantic(ref h, u.AssignedSkillId); MixSemantic(ref h, u.SkillCooldown); MixSemantic(ref h, u.Fatigue);
        MixSemantic(ref h, u.SummonAttackLocked ? 1 : 0);
        MixSemantic(ref h, Milliseconds(u.ActionCooldown)); MixSemantic(ref h, Milliseconds(u.AttackCooldown));
        MixSemantic(ref h, Milliseconds(u.MoveCooldown)); MixSemantic(ref h, Milliseconds(u.PostMoveAttackDelay));
        MixSemantic(ref h, Milliseconds(u.Timing.MoveCooldownSeconds)); MixSemantic(ref h, Milliseconds(u.Timing.PostMoveAttackDelaySeconds));
        MixSemantic(ref h, Milliseconds(u.Timing.AttackCooldownSeconds)); MixSemantic(ref h, Milliseconds(u.Timing.AttackWindupSeconds));
        MixSemantic(ref h, Milliseconds(u.FatigueRecovery)); MixSemantic(ref h, Milliseconds(u.SummonAttackRemaining));
        MixSemantic(ref h, u.AttackWindingUp ? 1 : 0);
        MixSemantic(ref h, u.TimedRecovery ? 1 : 0); MixSemantic(ref h, u.TimedHealingBlocked ? 1 : 0);
        MixSemantic(ref h, Milliseconds(u.HPRecoveryRemaining)); MixSemantic(ref h, Milliseconds(u.BarrierRecoveryRemaining));
        MixSemantic(ref h, u.NormalAttacksThisTurn);
        MixSemantic(ref h, u.ShieldTurns); MixSemantic(ref h, u.ShieldActivated ? 1 : 0); MixSemantic(ref h, (int)u.Passive);
        MixSemantic(ref h, u.IsBoss ? 1 : 0); MixSemantic(ref h, u.IsPrimaryCommander ? 1 : 0);
        MixSemantic(ref h, u.IsWildBoss ? 1 : 0); MixSemantic(ref h, u.WildBossProtected ? 1 : 0);
        MixSemantic(ref h, u.AssassinPassive ? 1 : 0); MixSemantic(ref h, u.AssassinLastEndRound);
        MixSemantic(ref h, u.IceBindTurns); MixSemantic(ref h, u.DeathCurseTurns);
        MixSemantic(ref h, u.MartyrWardTurns); MixSemantic(ref h, u.ShieldStance ? 1 : 0);
        MixSemantic(ref h, u.VisionZeroTurns); MixSemantic(ref h, u.ScoutVisionPenaltyTurns); MixSemantic(ref h, u.InnateVisionBonus);
        MixSemantic(ref h,Milliseconds(u.IceBindRemaining));MixSemantic(ref h,Milliseconds(u.DeathCurseRemaining));
        MixSemantic(ref h,Milliseconds(u.MartyrWardRemaining));MixSemantic(ref h,Milliseconds(u.ShieldStanceRemaining));
        MixSemantic(ref h,Milliseconds(u.VisionZeroRemaining));MixSemantic(ref h,Milliseconds(u.ScoutVisionPenaltyRemaining));
        long effects = 0;
        foreach (var effect in u.Effects)
        {
            ulong e = (uint)effect.Debuff | (ulong)(uint)effect.Buff << 32;
            if(effect.Timed)
            {
                MixSemantic(ref e,Milliseconds(effect.RemainingSeconds));MixSemantic(ref e,Milliseconds(effect.NextTickSeconds));
                MixSemantic(ref e,effect.DotSlices);MixSemantic(ref e,effect.DotRemainder);
            }
            effects = unchecked(effects + RecoveryHash(e ^ (ulong)(uint)effect.RemainingTurns * 0x9E3779B97F4A7C15UL));
        }
        h ^= (ulong)effects;
        if (u.CapturedVisionCells != null)
            foreach (var cell in u.CapturedVisionCells)
            {
                ulong v = 0xA3B54F09112DB57FUL;
                MixSemantic(ref v, cell.x); MixSemantic(ref v, cell.y); MixSemantic(ref v, cell.z);
                h ^= v;
            }
        if (u.CrystalCounter != null)
        {
            MixSemantic(ref h, u.CrystalCounter.PlayerPending); MixSemantic(ref h, u.CrystalCounter.EnemyPending);
            MixSemantic(ref h, u.CrystalCounter.MonsterPending); MixSemantic(ref h, u.CrystalCounter.IntruderPending);
            MixSemantic(ref h, u.CrystalCounter.PlayerConsumed); MixSemantic(ref h, u.CrystalCounter.EnemyConsumed);
            MixSemantic(ref h, u.CrystalCounter.MonsterConsumed); MixSemantic(ref h, u.CrystalCounter.IntruderConsumed);
        }
        return RecoveryHash(h);
    }

    static long RecoveryHash(ulong value)
    {
        unchecked
        {
            value += 0x9E3779B97F4A7C15UL;
            value = (value ^ (value >> 30)) * 0xBF58476D1CE4E5B9UL;
            value = (value ^ (value >> 27)) * 0x94D049BB133111EBUL;
            return (long)(value ^ (value >> 31));
        }
    }
}
