using System.Collections.Generic;
using UnityEngine;

// =====================================================================
//  SimUnit — シミュレーション用の軽量ユニットデータ
//  GameObjectに依存せず、コピー可能な値型ベースの表現
// =====================================================================
public class SimUnit
{
    public int Id;
    public Team Team;
    public Kind Kind;
    public BoardActionProfile ActionProfile;
    public FacilityKind Facility;
    public Type Type;
    int hp;
    public int HP
    {
        get => hp;
        set
        {
            int previous = hp;
            if (value < hp && Type == Type.Unit)
            {
                ResetTimedRecovery();
                NaturalRecoverySafeTurns = 0; NaturalRecoveryHpLost = true;
            }
            hp = value;
            RecordBarrierHpChange(previous, value);
        }
    }
    public int MaxHP;
    public int ATK;
    public int DEF;
    int barrier;
    public int Barrier
    {
        get => barrier;
        set
        {
            int next = Mathf.Clamp(value, 0, Mathf.Max(0, MaxBarrier));
            if (next < barrier) ResetTimedRecovery();
            barrier = next;
        }
    }
    public int MaxBarrier;
    public int BarrierSafeTurns, BarrierLastRound = -1;
    public int BarrierLastDamagedRound = -1, SimulationRound = -1;
    public bool BarrierDamaged, BarrierHasRecovered, BarrierHasOwnTurnBaseline;
    public int BarrierRuleRevision;
    public bool BarrierFullHPObserved;
    public bool EngineerBarrierConfigured;
    public Vector3Int Position;
    public Direction Direction;
    public bool IsBoss;
    public bool IsWildBoss;
    public bool WildBossProtected;
    public bool UsesBarrier => !IsPrimaryCommander && (Kind == Kind.Engineer
        ? BarrierCombatSettings.Active.enabledForPlay && Type == Type.Unit && !IsWildBoss && EngineerBarrierConfigured
        : BarrierSystem.UsesBarrier(Kind, Type, IsWildBoss));
    public bool IsPrimaryCommander;
    public int AssignedSkillId;
    public int SkillCooldown;
    public CampaignRewards.ArmyBonus ArmyBonus;
    public bool SummonAttackLocked;
    public int NormalAttacksThisTurn;
    public int Fatigue;
    // Remaining game seconds, never wall-clock timestamps. Kept independent by Clone.
    public double ActionCooldown, AttackCooldown, FatigueRecovery, SummonAttackRemaining;
    public double MoveCooldown, PostMoveAttackDelay;
    public RealtimeUnitTiming Timing = new RealtimeUnitTiming(1,.4,1.2,.6);
    public bool AttackWindingUp;
    public bool TimedRecovery, TimedHealingBlocked;
    public double HPRecoveryRemaining, BarrierRecoveryRemaining, HPQuietSeconds = 20, BarrierQuietSeconds = 15;
    public void ResetTimedRecovery()
    { if (TimedRecovery) { HPRecoveryRemaining=HPQuietSeconds; BarrierRecoveryRemaining=BarrierQuietSeconds; } }
    public int ShieldTurns;
    public bool HasDamageShield => Kind != Kind.Crystal && ShieldTurns > 0;
    public string LifeIdentity;
    public MainCrystalCounterState CrystalCounter;
    public bool ShieldActivated;
    public PassiveSkill Passive;
    // Definition-bound identity and vision state needed by the Assassin's end-turn passive.
    public bool AssassinPassive;
    public int IceBindTurns, DeathCurseTurns, MartyrWardTurns;
    public bool ShieldStance;
    public double IceBindRemaining,DeathCurseRemaining,MartyrWardRemaining,ShieldStanceRemaining,VisionZeroRemaining,ScoutVisionPenaltyRemaining;
    public int VisionZeroTurns, ScoutVisionPenaltyTurns, InnateVisionBonus;
    // Immutable current masks are shared by clones until this observer moves or its effects tick.
    public Vector3Int[] CapturedVisionCells;
    public int AssassinLastEndRound = -1;
    public List<SimEffect> Effects;
    // Scalars keep search clones independent without allocating a per-unit state object.
    public int NaturalRecoverySafeTurns;
    public int NaturalRecoveryLastRound = -1;
    public bool NaturalRecoveryHpLost, NaturalRecoveryHasBaseline;

    public bool IsAlive => HP > 0;

    public SimUnit()
    {
        Effects = new List<SimEffect>();
    }

    public SimUnit Clone()
    {
        var c = SimBoardPool.RentUnit();
        c.Facility = Facility;
        c.ActionProfile = ActionProfile;
        c.Id = Id; c.Team = Team; c.Kind = Kind; c.Type = Type;
        c.ArmyBonus = ArmyBonus;
        c.HP = HP; c.MaxHP = MaxHP; c.ATK = ATK; c.DEF = DEF;
        c.MaxBarrier = MaxBarrier; c.Barrier = Barrier;
        c.BarrierSafeTurns = BarrierSafeTurns; c.BarrierLastRound = BarrierLastRound;
        c.BarrierDamaged = BarrierDamaged;
        c.BarrierLastDamagedRound = BarrierLastDamagedRound; c.SimulationRound = SimulationRound;
        c.BarrierHasRecovered = BarrierHasRecovered; c.BarrierHasOwnTurnBaseline = BarrierHasOwnTurnBaseline;
        c.BarrierRuleRevision = BarrierRuleRevision; c.BarrierFullHPObserved = BarrierFullHPObserved;
        c.EngineerBarrierConfigured = EngineerBarrierConfigured;
        c.Position = Position; c.Direction = Direction;
        c.IsBoss = IsBoss; c.IsWildBoss = IsWildBoss; c.WildBossProtected = WildBossProtected;
        c.IsPrimaryCommander = IsPrimaryCommander; c.AssignedSkillId = AssignedSkillId;
        c.SkillCooldown = SkillCooldown; c.Fatigue = Fatigue;
        c.ActionCooldown = ActionCooldown; c.AttackCooldown = AttackCooldown;
        c.MoveCooldown=MoveCooldown; c.PostMoveAttackDelay=PostMoveAttackDelay; c.Timing=Timing;
        c.FatigueRecovery = FatigueRecovery; c.SummonAttackRemaining = SummonAttackRemaining;
        c.AttackWindingUp = AttackWindingUp;
        c.TimedRecovery=TimedRecovery; c.TimedHealingBlocked=TimedHealingBlocked;
        c.HPRecoveryRemaining=HPRecoveryRemaining; c.BarrierRecoveryRemaining=BarrierRecoveryRemaining;
        c.HPQuietSeconds=HPQuietSeconds; c.BarrierQuietSeconds=BarrierQuietSeconds;
        c.SummonAttackLocked = SummonAttackLocked;
        c.NormalAttacksThisTurn = NormalAttacksThisTurn;
        c.ShieldTurns = ShieldTurns; c.ShieldActivated = ShieldActivated;
        c.LifeIdentity = LifeIdentity; c.CrystalCounter = CrystalCounter?.Copy();
        c.Passive = Passive;
        c.AssassinPassive = AssassinPassive;
        c.IceBindTurns = IceBindTurns; c.DeathCurseTurns = DeathCurseTurns;
        c.MartyrWardTurns = MartyrWardTurns; c.ShieldStance = ShieldStance;
        c.IceBindRemaining=IceBindRemaining; c.DeathCurseRemaining=DeathCurseRemaining; c.MartyrWardRemaining=MartyrWardRemaining;
        c.ShieldStanceRemaining=ShieldStanceRemaining; c.VisionZeroRemaining=VisionZeroRemaining; c.ScoutVisionPenaltyRemaining=ScoutVisionPenaltyRemaining;
        c.VisionZeroTurns = VisionZeroTurns; c.ScoutVisionPenaltyTurns = ScoutVisionPenaltyTurns;
        c.InnateVisionBonus = InnateVisionBonus;
        c.CapturedVisionCells = CapturedVisionCells;
        c.AssassinLastEndRound = AssassinLastEndRound;
        c.NaturalRecoverySafeTurns = NaturalRecoverySafeTurns;
        c.NaturalRecoveryLastRound = NaturalRecoveryLastRound;
        c.NaturalRecoveryHpLost = NaturalRecoveryHpLost;
        c.NaturalRecoveryHasBaseline = NaturalRecoveryHasBaseline;
        for (int i = 0; i < Effects.Count; i++)
            c.Effects.Add(Effects[i]);
        return c;
    }

    public int ApplyDamage(int amount)
    {
        if (amount <= 0 || !IsAlive) return 0;
        if (HasDamageShield || WildBossProtected) { RecordNegatedHit(); return 0; }
        int beforeBarrier = UsesBarrier ? Barrier : 0;
        if (UsesBarrier) Barrier = BarrierSystem.Absorb(Barrier, amount, out amount);
        int hpLoss = ApplyHpDirectDamage(amount);
        return (int)System.Math.Min(int.MaxValue,(long)hpLoss + beforeBarrier - (UsesBarrier ? Barrier : 0));
    }

    void RecordBarrierHpChange(int previousHP, int nextHP)
    {
        if (!UsesBarrier) return;
        if (BarrierRuleRevision != BarrierSystem.RecoveryRuleRevision)
        {
            BarrierRuleRevision = BarrierSystem.RecoveryRuleRevision;
            BarrierSafeTurns = 0; BarrierFullHPObserved = false; BarrierHasRecovered = false;
        }
        if (nextHP <= 0 || nextHP != MaxHP)
        {
            BarrierSafeTurns = 0; BarrierFullHPObserved = false; BarrierHasRecovered = false;
            BarrierDamaged = nextHP < previousHP;
            if (nextHP < previousHP) BarrierLastDamagedRound = SimulationRound;
        }
        else if (previousHP != MaxHP || !BarrierFullHPObserved)
        {
            BarrierSafeTurns = 0; BarrierFullHPObserved = true; BarrierHasRecovered = false; BarrierDamaged = false;
        }
    }

    public void RecordNegatedHit() { }

    public int ApplyHpDirectDamage(int amount)
    {
        if (amount <= 0 || !IsAlive) return 0;
        int previous = HP;
        HP = (int)System.Math.Max(0, (long)HP - amount);
        if (!IsAlive) Barrier = 0;
        return previous - HP;
    }

    public int ApplyHeal(int amount)
    {
        if (amount <= 0 || !IsAlive || HP >= MaxHP) return 0;
        int previous = HP;
        amount = CampaignRewards.ApplyHealBonus(amount, 1f + ArmyBonus.healPercent * .01f);
        HP = (int)System.Math.Min(MaxHP, (long)HP + amount);
        return HP - previous;
    }

    // ---- ステータス効果チェック ----
    public bool HasDebuff(StatusEffectType t)
    {
        for (int i = 0; i < Effects.Count; i++)
            if (Effects[i].Debuff == t) return true;
        return false;
    }

    public bool HasBuff(BuffType t)
    {
        for (int i = 0; i < Effects.Count; i++)
            if (Effects[i].Buff == t) return true;
        return false;
    }

    public bool IsStunned => HasDebuff(StatusEffectType.Stun);
    public bool IsMovementBlocked => IceBindTurns > 0 || HasDebuff(StatusEffectType.Freeze);

    // ---- ステータス修飾値 ----
    public float GetATKMod()
    {
        float mod = 1f;
        if (HasDebuff(StatusEffectType.Weaken)) mod -= GameConstants.WeakenATKReduction;
        if (HasDebuff(StatusEffectType.Chill)) mod -= GameConstants.ChillATKReduction;
        if (HasBuff(BuffType.Offensive)) mod += GameConstants.OffensiveATKBonus;
        return Mathf.Clamp(mod, 0f, 2f) * (1f + ArmyBonus.attackPercent * .01f) * (DeathCurseTurns > 0 ? .5f : 1f);
    }

    public float GetDEFMod()
    {
        float mod = 1f;
        if (HasDebuff(StatusEffectType.ArmorBreak)) mod -= GameConstants.ArmorBreakDEFReduction;
        if (HasBuff(BuffType.Defensive)) mod += GameConstants.DefensiveDEFBonus;
        return Mathf.Clamp(mod, 0f, 2f);
    }

    public float GetIncomingDamageMod()
    {
        float mod = 1f;
        if (HasDebuff(StatusEffectType.Mark)) mod += GameConstants.MarkIncomingDamageIncrease;
        if (HasDebuff(StatusEffectType.Freeze)) mod += GameConstants.FreezeIncomingDamageIncrease;
        if (HasBuff(BuffType.Barrier)) mod -= GameConstants.BarrierDamageReduction;
        return Mathf.Max(0f, mod);
    }

    public int GetMoveAPBonus()
    {
        int bonus = 0;
        if (HasDebuff(StatusEffectType.Chill)) bonus += GameConstants.DebuffMoveAPBonus;
        return bonus;
    }
}
