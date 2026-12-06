using UnityEngine;

// =====================================================================
//  SimBoardState.Actions — 行動適用 (盤面変更)
//  Move / Attack / Build / Summon / Skill / Wait を処理する
// =====================================================================
public partial class SimBoardState
{
    /// <summary>行動を適用して盤面を変更する。成功ならtrue。</summary>
    public bool ApplyAction(SimAction action)
    {
        if (action == null || action.APCost < 0 || GetAP(action.ActorTeam) < action.APCost) return false;
        if (Simultaneous && (SimulationTimeLimitReached || FactionActionCooldown(action.ActorTeam) > 1e-7)) return false;
        bool success;
        switch (action.Type)
        {
            case SimActionType.Move:     success = ApplyMove(action); break;
            case SimActionType.Attack:   success = Simultaneous ? QueueSimulationAttack(action) : ApplyAttack(action); break;
            case SimActionType.Build:    success = ApplyBuild(action); break;
            case SimActionType.Summon:   success = ApplySummon(action); break;
            case SimActionType.SkillUse: success = ApplySkill(action); break;
            case SimActionType.Wait:     if (Simultaneous) AdvanceSimulationTime(ReactionSeconds); return true;
            default: return false;
        }
        if (success && Simultaneous)
        {
            if (action.ActorTeam == Team.Enemy) EnemyActionCooldown = ReactionSeconds; else PlayerActionCooldown = ReactionSeconds;
            var actor = GetUnit(action.UnitId);
            if (actor != null && (action.Type == SimActionType.Move || action.Type == SimActionType.SkillUse)) actor.ActionCooldown = UnitActionSeconds;
            ReconcileSimulationReservations();
        }
        return success;
    }

    bool ApplyMove(SimAction action)
    {
        var unit = GetUnit(action.UnitId);
        if (unit == null || !unit.IsAlive || !CanMoveNow(unit)) return false;
        if (unit.IsStunned || unit.IsMovementBlocked) return false;
        if (!MovePatterns.CanMove(unit, unit.Direction,
            action.TargetPos.x - unit.Position.x, action.TargetPos.z - unit.Position.z)
            || !MapTiles.Contains(action.TargetPos) || !CanTraverse(unit.Position, action.TargetPos)) return false;
        if (IsOccupied(action.TargetPos)) return false;

        _occupiedCells.Remove(unit.Position);
        unit.Position = action.TargetPos;
        unit.CapturedVisionCells = null;
        _occupiedCells.Add(unit.Position);
        if(CompleteRealtime) {unit.MoveCooldown=unit.Timing.MoveCooldownSeconds; unit.PostMoveAttackDelay=unit.Timing.PostMoveAttackDelaySeconds;}
        AddActionFatigue(unit);

        ConsumeAP(action.ActorTeam, action.APCost);
        return true;
    }

    bool ApplyAttack(SimAction action)
    {
        var attacker = GetUnit(action.UnitId);
        var target = GetUnit(action.TargetUnitId);
        if (attacker == null || target == null || !attacker.IsAlive || !target.IsAlive)
            return false;
        if (!CanActNow(attacker) || attacker.IsStunned || attacker.SummonAttackLocked || !Simultaneous && attacker.Type == Type.Unit && attacker.NormalAttacksThisTurn >= NormalAttackTurnRules.Limit) return false;
        attacker.SimulationRound = target.SimulationRound = TurnCount;
        if (attacker.ActionProfile != null && (!AttackPatterns.CanAttack(attacker, attacker.Direction,
            target.Position.x - attacker.Position.x, target.Position.z - attacker.Position.z)
            || !CanAttack(attacker, target.Position))) return false;

        if (!Simultaneous && attacker.Type == Type.Unit) attacker.NormalAttacksThisTurn++;

        // シールドチェック
        if (target.HasDamageShield)
        {
            target.RecordNegatedHit();
            AddActionFatigue(attacker);
            ConsumeAP(action.ActorTeam, action.APCost);
            return true;
        }

        int damage = CalcDamage(attacker, target);
        if (target.MartyrWardTurns > 0 && !target.WildBossProtected)
        { target.MartyrWardTurns = 0; target.RecordNegatedHit(); }
        else target.ApplyDamage(damage);
        if (!target.IsAlive) RewardSimulatedDefeat(attacker, target);
        RegisterCrystalAttack(attacker, target, damage > 0);
        AddActionFatigue(attacker);

        // クリスタルシールドチェック (HPが50%以下に初めて到達した場合)
        CheckCrystalShield(target);

        // 死亡処理
        if (!target.IsAlive)
            _occupiedCells.Remove(target.Position);

        ConsumeAP(action.ActorTeam, action.APCost);
        return true;
    }

    void RewardSimulatedDefeat(SimUnit source, SimUnit victim)
    {
        if (defeatSouls == 0 || source.Team == victim.Team || victim.Type != Type.Unit || victim.IsPrimaryCommander
            || victim.Kind == Kind.Crystal || victim.Kind == Kind.SubCrystal || victim.IsWildBoss
            || victim.Team != Team.Player && victim.Team != Team.Enemy) return;
        if (source.Team == Team.Enemy) ownSouls = Mathf.Min(soulCap, ownSouls + defeatSouls);
        else if (source.Team == Team.Player) possibleOpponentSouls = Mathf.Min(soulCap, possibleOpponentSouls + defeatSouls);
    }

    bool ApplyBuild(SimAction action)
    {
        var counts = action.ActorTeam == Team.Enemy ? EnemyBuildingCounts : PlayerBuildingCounts;
        counts.TryGetValue(action.Facility, out int cur);
        counts[action.Facility] = cur + 1;

        ConsumeAP(action.ActorTeam, action.APCost);
        return true;
    }

    bool ApplySummon(SimAction action)
    {
        if (!CanSummonNow(action.ActorTeam) || IsOccupied(action.TargetPos)) return false;

        if (!CanPaySouls(action.ActorTeam, action.SummonKind) || !CanRecruitInTerritory(action.ActorTeam, action.TargetPos)
            || standardSoulCost > 0 && (!MapTiles.Contains(action.TargetPos) || Mountains.Contains(action.TargetPos) || Water.Contains(action.TargetPos))) return false;
        int spent = SoulCost(action.SummonKind);
        if (action.ActorTeam == Team.Enemy) ownSouls -= spent; else possibleOpponentSouls -= spent;
        int newId = NextUnitId();
        var newUnit = CreateSimUnitFromKind(action.SummonKind, action.ActorTeam, action.TargetPos, newId);
        newUnit.SummonAttackLocked = true;
        if (Simultaneous)
        {
            newUnit.SummonAttackRemaining = SummonLockSeconds;
            foreach (var exemplar in Units)
                if(exemplar.Team==action.ActorTeam && exemplar.TimedRecovery)
                {
                    newUnit.TimedRecovery=true;newUnit.HPQuietSeconds=exemplar.HPQuietSeconds;newUnit.BarrierQuietSeconds=exemplar.BarrierQuietSeconds;
                    newUnit.ResetTimedRecovery();break;
                }
        }
        if (action.ActorTeam == Team.Enemy) EnemySummons++; else PlayerSummons++;
        if (Simultaneous)
        {
            if (SummonAPMultiplier == 1)
            {
                if (action.ActorTeam == Team.Enemy) { EnemyAvailableSummons = 0; EnemySummonCooldown = SummonCooldownSeconds; }
                else { PlayerAvailableSummons = 0; PlayerSummonCooldown = SummonCooldownSeconds; }
            }
        }
        Units.Add(newUnit);
        _occupiedCells.Add(action.TargetPos);

        ConsumeAP(action.ActorTeam, action.APCost);
        return true;
    }

    bool ApplySkill(SimAction action)
    {
        var unit = GetUnit(action.UnitId);
        if (unit == null || !unit.IsAlive || !CanActNow(unit)) return false;
        if (unit.IsStunned || !AttackPatterns.CanUseSkills(unit)) return false;

        if (!SkillData.Table.TryGetValue(action.SkillId, out var skill)
            || SummonTurnRules.IsAttackSkill(skill) && (unit.SummonAttackLocked || !HostilePreparationReady(unit)))
            return false;

        if (Simultaneous && SummonTurnRules.IsAttackSkill(skill)) unit.ResetTimedRecovery();
        if (action.TargetUnitId >= 0)
        {
            var target = GetUnit(action.TargetUnitId);
            if (target != null && target.IsAlive)
            {
                target.SimulationRound = TurnCount;
                if (skill.Multiplier > 0 && target.HasDamageShield) target.RecordNegatedHit();
                if (skill.Multiplier > 0 && !target.HasDamageShield)
                {
                    // 攻撃スキル
                    int dmg = CalcSkillDamage(unit, target, skill);
                    target.ApplyDamage(SpecialSkillRuntime.AdjustSpiritDamage(dmg, false, target.DeathCurseTurns > 0));
                    if (!target.IsAlive) RewardSimulatedDefeat(unit, target);
                    RegisterCrystalAttack(unit, target, dmg > 0);

                    // デバフ付与シミュレーション（確率50%以上なら付与とみなす）
                    if (skill.InflictDebuff != StatusEffectType.None && skill.DebuffChance >= 0.5f)
                    {
                        if (!target.HasDebuff(skill.InflictDebuff))
                        {
                            int dur = GetDefaultDebuffDuration(skill.InflictDebuff);
                            var effect=new SimEffect(skill.InflictDebuff,dur);
                            target.Effects.Add(CompleteRealtime?TimedEffect(effect):effect);
                            target.CapturedVisionCells = null;
                        }
                    }

                    CheckCrystalShield(target);

                    if (!target.IsAlive)
                        _occupiedCells.Remove(target.Position);
                }
                else if (skill.FixedHeal > 0 && unit.Team == target.Team)
                {
                    // 回復スキル
                    float healMod = 1f;
                    if (target.HasDebuff(StatusEffectType.Poison)) healMod -= (1f - GameConstants.PoisonHealReduction);
                    healMod = Mathf.Max(0f, healMod);
                    int heal = Mathf.RoundToInt(skill.FixedHeal * healMod);
                    target.ApplyHeal(heal);
                }

                // バフ付与
                if (skill.GrantBuff != BuffType.None)
                {
                    var buffTarget = skill.BuffToSelf ? unit : target;
                    if (!buffTarget.HasBuff(skill.GrantBuff))
                    {
                        int dur = skill.GrantBuff == BuffType.Haste ? 0 : 1;
                        var effect=new SimEffect(skill.GrantBuff,dur);
                        buffTarget.Effects.Add(CompleteRealtime?TimedEffect(effect):effect);
                        buffTarget.CapturedVisionCells = null;
                    }
                }
            }
        }

        if (Simultaneous) AddActionFatigue(unit);
        unit.SkillCooldown = GetSkillCooldownFromRarity(action.SkillId);
        ConsumeAP(action.ActorTeam, action.APCost);
        return true;
    }

    void ConsumeAP(Team team, int cost)
    {
        if (team == Team.Enemy)
            EnemyAP = Mathf.Max(0, EnemyAP - cost);
        else
            PlayerAP = Mathf.Max(0, PlayerAP - cost);
    }

    static int GetDefaultDebuffDuration(StatusEffectType t)
    {
        switch (t)
        {
            case StatusEffectType.Poison:
                return 2;
            default:
                return 1;
        }
    }
}
