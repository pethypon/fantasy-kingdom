using System;
using UnityEngine;

public sealed partial class SpecialSkillDefinition
{
    [Header("リアルタイム能力")]
    [Tooltip("秒。-1 は能力IDに対応する標準値。旧ターンCDとは独立します。")]
    [Min(-1)] public float cooldownSeconds = -1;
    [Tooltip("発動予告の秒数。-1 は能力IDに対応する標準値。")]
    [Min(-1)] public float windupSeconds = -1;
    [Tooltip("正規分類で通常攻撃の代わりに使う能力だけ有効にします。")]
    public bool replacesNormalAttack;
}

/// <summary>Value copied into the match rules; no Unity objects or mutable curves.</summary>
[Serializable]
public struct RealtimeAbilityTiming
{
    public float CooldownSeconds, WindupSeconds;
    public bool Lifetime, Hostile, VoluntaryMovement, ReplacesNormalAttack;
    public bool IsValid => !float.IsNaN(CooldownSeconds) && !float.IsInfinity(CooldownSeconds)
        && !float.IsNaN(WindupSeconds) && !float.IsInfinity(WindupSeconds)
        && CooldownSeconds > 0 && WindupSeconds >= 0;
}

[Serializable]
public sealed class RealtimeAbilityDefinitionTiming
{
    public string DefinitionId;
    public Kind Kind;
    public UnitSpecialSkill Ability;
    public RealtimeAbilityTiming Timing;
}

/// <summary>v0.6 timing only. Authored AP, masks, effects and configuration errors stay authoritative.</summary>
public static class RealtimeAbilityRules
{
    public static RealtimeAbilityTiming For(SpecialSkillDefinition definition)
    {
        var result = For(definition != null ? definition.ability : UnitSpecialSkill.None);
        if (definition == null) return result;
        if (definition.cooldownSeconds >= 0) result.CooldownSeconds = definition.cooldownSeconds;
        if (definition.windupSeconds >= 0) result.WindupSeconds = definition.windupSeconds;
        result.ReplacesNormalAttack = definition.replacesNormalAttack;
        return result;
    }

    public static RealtimeAbilityTiming For(UnitSpecialSkill ability)
    {
        var value = new RealtimeAbilityTiming { CooldownSeconds = 8 };
        switch (ability)
        {
            case UnitSpecialSkill.KnightBreakthrough: value.CooldownSeconds = 12; value.WindupSeconds = .5f; value.Hostile = value.VoluntaryMovement = true; break;
            case UnitSpecialSkill.ArcherStationary: value.VoluntaryMovement = true; break;
            case UnitSpecialSkill.MagicRitual: value.CooldownSeconds = 30; value.WindupSeconds = 1; value.Hostile = true; break;
            case UnitSpecialSkill.AssassinVisionSeal: value.CooldownSeconds = 12; value.WindupSeconds = .4f; value.Hostile = true; break;
            case UnitSpecialSkill.ScoutVisionGuard: value.CooldownSeconds = 10; break;
            case UnitSpecialSkill.GuardianLifeLink: value.CooldownSeconds = 15; break;
            case UnitSpecialSkill.CrossbowStakes: value.CooldownSeconds = 12; value.WindupSeconds = .5f; value.Hostile = true; break;
            case UnitSpecialSkill.MagicSniperLock: value.CooldownSeconds = 15; value.WindupSeconds = 1.2f; value.Hostile = true; break;
            case UnitSpecialSkill.LifeBomb: value.CooldownSeconds = 25; value.WindupSeconds = .8f; value.Hostile = true; break;
            case UnitSpecialSkill.WhiteMageHeal: value.CooldownSeconds = 10; break;
            case UnitSpecialSkill.HolyKnightSanctuary: value.CooldownSeconds = 25; value.WindupSeconds = .6f; break;
            case UnitSpecialSkill.SamuraiCounter: value.CooldownSeconds = 15; value.WindupSeconds = .4f; value.Hostile = true; break;
            case UnitSpecialSkill.NinjaSwap: value.CooldownSeconds = 10; value.WindupSeconds = .4f; value.VoluntaryMovement = true; break;
            case UnitSpecialSkill.NavigatorPull: value.CooldownSeconds = 10; value.WindupSeconds = .5f; value.Hostile = true; break;
            case UnitSpecialSkill.HeavyWarriorBreak: value.CooldownSeconds = 10; value.WindupSeconds = 1; value.Hostile = true; break;
            case UnitSpecialSkill.DragonKnightPierce: value.CooldownSeconds = 12; value.WindupSeconds = .8f; value.Hostile = true; break;
            case UnitSpecialSkill.DeathCurse:
            case UnitSpecialSkill.LightningStrike:
            case UnitSpecialSkill.IceBind: value.Lifetime = value.Hostile = true; value.WindupSeconds = .4f; break;
            case UnitSpecialSkill.SpiritPurify:
            case UnitSpecialSkill.MartyrWard:
            case UnitSpecialSkill.LifeTransfer: value.Lifetime = true; break;
            case UnitSpecialSkill.ShieldStance: value.CooldownSeconds = 10; break;
        }
        return value;
    }
}
