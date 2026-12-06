using UnityEngine;

// =====================================================================
//  SimBoardState.Combat — ダメージ計算 & クリスタルシールド
//  SkillSystem / DamageCalculator と同一の式を使用
// =====================================================================
public partial class SimBoardState
{
    /// <summary>通常攻撃ダメージ計算。</summary>
    public static int CalcDamage(SimUnit attacker, SimUnit defender)
    {
        if (attacker == null || defender == null || !attacker.IsAlive || !defender.IsAlive
            || defender.HasDamageShield || defender.WildBossProtected) return 0;

        if (defender.MartyrWardTurns > 0) return 0;
        float atkMod = attacker.GetATKMod();
        float defMod = defender.GetDEFMod();
        float incomingMod = defender.GetIncomingDamageMod();

        float atk = attacker.ATK * atkMod;
        float def = defender.UsesBarrier ? 0 : defender.DEF * defMod;

        int raw = BarrierSystem.NormalAttackDamage(attacker.Kind, defender.UsesBarrier ? defender.Barrier : 0,
            DamageCalculator.CalcFromValues(atk, def, incomingMod,defender.UsesBarrier));
        var delta = attacker.Position - defender.Position;
        return SpecialSkillRuntime.AdjustSpiritDamage(raw, defender.ShieldStance && delta.x == 0 &&
            delta.z * MovePatterns.DirZ(defender.Direction) > 0, defender.DeathCurseTurns > 0);
    }

    /// <summary>Expected HP loss after the ordinary hit consumes the current barrier.</summary>
    public static int CalcHpDamage(SimUnit attacker, SimUnit defender)
        => defender == null ? 0 : BarrierSystem.PreviewHpLoss(defender.HP,
            defender.UsesBarrier ? defender.Barrier : 0, CalcDamage(attacker, defender));

    /// <summary>スキルダメージ計算。封技/固定ダメージを反映。</summary>
    public static int CalcSkillDamage(SimUnit caster, SimUnit target, SkillData skill)
    {
        if (skill == null || caster == null || target == null || !caster.IsAlive || !target.IsAlive
            || target.HasDamageShield || target.WildBossProtected) return 0;

        float atkMod = caster.GetATKMod();
        float defMod = target.GetDEFMod();
        float incomingMod = target.GetIncomingDamageMod();

        float atk = caster.ATK * atkMod;
        float def = target.UsesBarrier ? 0 : target.DEF * defMod;

        float baseDmg = DamageCalculator.CalcRawBaseForTarget(atk, def,target.UsesBarrier);
        float skillMul = skill.Multiplier;

        // 封技修飾
        if (caster.HasDebuff(StatusEffectType.Seal))
            skillMul = Mathf.Max(0, skillMul - GameConstants.SealSkillReduction);

        baseDmg *= skillMul * incomingMod;

        // 固定ダメージ加算
        baseDmg += skill.FixedDamage;

        return DamageCalculator.FinalizeHitDamage(baseDmg, skillMul > 0 && incomingMod > 0);
    }

    /// <summary>Legacy snapshot fields cannot reactivate the abolished main-crystal shield.</summary>
    void CheckCrystalShield(SimUnit target)
    {
        if (target.Kind != Kind.Crystal) return;
        target.ShieldTurns = 0; target.ShieldActivated = false;
    }

    int GetSkillCooldownFromRarity(int skillId)
    {
        if (!SkillData.Table.TryGetValue(skillId, out var skill)) return 2;
        switch (skill.Rarity)
        {
            case SkillRarity.Normal: return 1;
            case SkillRarity.Rare: return 2;
            case SkillRarity.SuperRare: return 3;
            case SkillRarity.Legendary: return 4;
            default: return 2;
        }
    }

    // ================================================================
    //  AP計算ヘルパー (APSystem.CalcCost と同一)
    // ================================================================
    public int CalcMoveCost(SimUnit unit)
    {
        if (unit.AssassinPassive) return SpecialSkillDefinition.AssassinMoveAP;
        return Mathf.Max(1, APSystem.BaseMoveCost + QuoteFatigue(unit.Fatigue) + unit.GetMoveAPBonus());
    }

    public int CalcAttackCost(SimUnit unit)
    {
        return Mathf.Max(1, (Simultaneous ? NormalAttackBaseAP : APSystem.BaseAttackCost) + QuoteFatigue(unit.Fatigue));
    }
}
