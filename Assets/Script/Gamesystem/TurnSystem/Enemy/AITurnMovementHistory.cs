using System.Collections.Generic;
using UnityEngine;

/// <summary>Bounded current-own-turn movement outcomes; never observes an occupant or creates an attack target.</summary>
public sealed class AITurnMovementHistory
{
    const int Limit = 64;
    struct Departure
    {
        public Status Actor;
        public Vector3Int Cell;
        public Direction Facing;
        public Vector3Int? RetreatDestination;
        public double ExpiresAt;
        public string LifeId;
    }
    struct BlockedCell {public Vector3Int Cell; public double ExpiresAt;}
    readonly List<Departure> departures = new List<Departure>(Limit);
    // A changed facing may reveal new terrain. Remember a failed prediction
    // for that facing even when the actor turns again before leaving.
    readonly List<Departure> fruitlessReturns = new List<Departure>(Limit);
    readonly List<BlockedCell> blockedDestinations = new List<BlockedCell>(Limit);
    public int Count => departures.Count;
    public int BlockedDestinationCount => blockedDestinations.Count;
    public void Clear() { departures.Clear(); blockedDestinations.Clear(); fruitlessReturns.Clear(); }

    /// <summary>Call only after the real executor reports occupancy refusal at the requested destination.</summary>
    static double Time(Status actor)
    {
        var runtime=SimultaneousResourceRules.Runtime(actor);
        return runtime?.Settings.combatVersion>=6 ? runtime.Elapsed : double.NegativeInfinity;
    }
    static bool SameActor(Departure entry,Status actor)=>entry.Actor==actor && entry.LifeId==actor.ReflectionLifeId;
    static bool Stale(Departure entry,double now)=>entry.Actor==null || entry.Actor.HP<=0
        || entry.LifeId!=entry.Actor.ReflectionLifeId || now>=entry.ExpiresAt;
    void Purge(Status actor)
    {
        double now=Time(actor);
        for(int i=departures.Count-1;i>=0;i--)if(Stale(departures[i],now))departures.RemoveAt(i);
        for(int i=fruitlessReturns.Count-1;i>=0;i--)if(Stale(fruitlessReturns[i],now))fruitlessReturns.RemoveAt(i);
        for(int i=blockedDestinations.Count-1;i>=0;i--)if(now>=blockedDestinations[i].ExpiresAt)blockedDestinations.RemoveAt(i);
    }
    bool HasBlocked(Vector3Int cell)
    {foreach(var entry in blockedDestinations)if(entry.Cell==cell)return true;return false;}
    public void RecordBlockedDestination(Vector3 requested,Status actor=null)
    {
        Purge(actor);
        var cell = GridHelper.ToGridXZ(requested);
        if (HasBlocked(cell)) return;
        if (blockedDestinations.Count >= Limit) blockedDestinations.RemoveAt(0);
        double now=Time(actor);
        blockedDestinations.Add(new BlockedCell{Cell=cell,ExpiresAt=double.IsNegativeInfinity(now)?double.PositiveInfinity:now+5});
    }
    /// <summary>A successful attack/skill may destroy or relocate an occupant; no hidden re-query is needed.</summary>
    public void InvalidateBlockedDestinations() => blockedDestinations.Clear();

    public void Record(Status actor, Vector3 before, Vector3 after, bool success, int actualNewlyExplored = 0, bool wasRetreat = false)
    {
        if (!success || actor == null || GridHelper.ToGridXZ(before) == GridHelper.ToGridXZ(after)) return;
        Purge(actor);
        double now=Time(actor),expires=double.IsNegativeInfinity(now)?double.PositiveInfinity:now+30;
        var destination = GridHelper.ToGridXZ(after);
        bool returned = false;
        foreach (var departure in departures)
            if (SameActor(departure,actor) && departure.Cell == destination) { returned = true; break; }
        if (returned)
        {
            if (actualNewlyExplored > 0)
            {
                for (int i = fruitlessReturns.Count - 1; i >= 0; i--)
                    if (SameActor(fruitlessReturns[i],actor) && fruitlessReturns[i].Cell == destination)
                        fruitlessReturns.RemoveAt(i);
            }
            else if (!FruitlessReturn(actor, destination))
            {
                if (fruitlessReturns.Count >= Limit) fruitlessReturns.RemoveAt(0);
                fruitlessReturns.Add(new Departure { Actor = actor, Cell = destination, Facing = actor.direction,ExpiresAt=expires,LifeId=actor.ReflectionLifeId });
            }
        }
        for(int i=blockedDestinations.Count-1;i>=0;i--)if(blockedDestinations[i].Cell==GridHelper.ToGridXZ(before))blockedDestinations.RemoveAt(i);
        if (departures.Count >= Limit) departures.RemoveAt(0);
        departures.Add(new Departure { Actor = actor, Cell = GridHelper.ToGridXZ(before), Facing = actor.direction,
            RetreatDestination = wasRetreat ? destination : (Vector3Int?)null,ExpiresAt=expires,LifeId=actor.ReflectionLifeId });
    }

    bool FruitlessReturn(Status actor, Vector3Int destination)
    {
        foreach (var entry in fruitlessReturns)
            if (SameActor(entry,actor) && entry.Cell == destination && entry.Facing == actor.direction) return true;
        return false;
    }

    public bool ShouldReject(AIAction action, AIBoardState board)
    {
        if (action?.Unit == null) return false;
        Purge(action.Unit);
        bool ordinaryAdvance = action.ActionType == AIActionType.Move || action.ActionType == AIActionType.Support || action.ActionType == AIActionType.Surround;
        if (!ordinaryAdvance && action.ActionType != AIActionType.Retreat && action.ActionType != AIActionType.DefenseRepos) return false;
        var destination = GridHelper.ToGridXZ(action.TargetPos);
        if (HasBlocked(destination)) return true;
        if (!ordinaryAdvance) return false;
        bool returning = false, sameView = false, lastMoveFound = false;
        var current = action.Unit.transform.position;
        for (int i = departures.Count - 1; i >= 0; i--)
        {
            var departure = departures[i];
            if (!SameActor(departure,action.Unit)) continue;
            if (!lastMoveFound)
            {
                lastMoveFound = true;
                if (departure.RetreatDestination == GridHelper.ToGridXZ(current) && ShouldHoldRefuge(action, board)) return true;
            }
            if (departure.Cell != destination) continue;
            returning = true;
            if (departure.Facing == action.Unit.direction) { sameView = true; break; }
        }
        if (!returning) return false;
        if (board == null) return true;
        if (board.EstimateCounterDamageAt(action.TargetPos, action.Unit) < board.EstimateCounterDamageAt(current, action.Unit)) return false;
        // A full barrier may make both HP forecasts zero. Compare the same observed threats
        // without the finite barrier budget before rejecting a safer return.
        if (AIBoardQuery.EstimateCounterDamageAt(board, action.TargetPos, action.Unit, true)
            < AIBoardQuery.EstimateCounterDamageAt(board, current, action.Unit, true)) return false;
        if (OpensObservedAttack(action, board)) return false;
        // This actor already looked from this cell in this direction this turn. The
        // approximate vision mask can still include unknown cells behind an obstruction.
        return sameView || FruitlessReturn(action.Unit, destination)
            || board.EstimateNewVisionCells(action.TargetPos, action.Unit) <= 0;
    }

    static bool ShouldHoldRefuge(AIAction action, AIBoardState board)
    {
        if (action.StrategicPriority <= 1 || board?.Governor == null || board.Governor.Mode == StrategicMode.EmergencyDefense) return false;
        var actor = action.Unit;
        var recovery = board.Governor.AssessPreservation(actor, board);
        if (recovery.Phase != AIUnitRecoveryPhase.Recovering || recovery.IncomingCurrent > 0 || !recovery.HealingPossible) return false;
        var here = actor.transform.position;
        var next = action.TargetPos;
        // Keep an evacuated patient in shelter for the rest of this turn. Moving
        // into an actual healer's reach or a better healing spring is still useful.
        return board.KnownEnvironmentHeal(actor, next) <= board.KnownEnvironmentHeal(actor, here)
            && (!board.HasHealerInRange(next, 4) || board.HasHealerInRange(here, 4));
    }

    static bool OpensObservedAttack(AIAction action, AIBoardState board)
    {
        var actor = action.Unit;
        if (SpecialSkillRuntime.AttackBlocked(actor) || AISpecialSkillKnowledge.SniperRestrictsTargets(actor)
            || (long)action.APCost + board.CoordinationAttackCost(actor, true) > board.EnemyAP) return false;
        foreach (var target in board.SpecialObservedActors)
        {
            if (!NeutralFactionSystem.AreHostile(actor, target) || !board.IsSpecialActorObserved(target)
                || !SpecialSkillRuntime.CanNormalAttackTarget(actor, target)
                || AIActionEvaluator.IsObservedCompleteProtection(board, target)) continue;
            if (CanAttackFrom(actor, action.TargetPos, target.transform.position, board)
                && !CanAttackFrom(actor, actor.transform.position, target.transform.position, board)) return true;
        }
        return false;
    }

    static bool CanAttackFrom(Status actor, Vector3 from, Vector3 to, AIBoardState board)
    {
        if (!AttackPatterns.CanAttack(actor, actor.direction, to.x - from.x, to.z - from.z) || board.ReconMap == null) return false;
        int steps = Mathf.CeilToInt(GridHelper.ChebyshevDistance(from, to));
        if (steps > 64) return false;
        for (int i = 0; i <= steps; i++)
        {
            var cell = Vector3.Lerp(from, to, i / (float)Mathf.Max(1, steps));
            cell.x = Mathf.Round(cell.x); cell.z = Mathf.Round(cell.z);
            if (!board.IsTerrainKnown(cell)) return false;
            if (i > 0 && i < steps && board.KnownEnvironmentDefinition(cell)?.blocksShots == true) return false;
        }
        return MapCreate.IsArcingAttack(actor.kind, actor.facilityKind) && steps >= 2
            || board.ReconMap.HasClearTerrainLine(from, to);
    }
}
