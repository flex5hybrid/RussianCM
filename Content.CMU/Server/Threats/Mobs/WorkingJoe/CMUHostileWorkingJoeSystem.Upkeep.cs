using Content.Server.Medical;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Shared._RMC14.Atmos;
using Content.Shared._RMC14.Repairable;
using Content.Shared._RMC14.Synth;
using Content.Shared.CMU14.CharonsCrucible;
using Content.Shared.CMU14.Threats.Mobs.WorkingJoe;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Prototypes;
using Content.Shared.DoAfter;
using Content.Shared.FixedPoint;
using Content.Shared.Interaction;
using Content.Shared.Inventory;
using Content.Shared.Item.ItemToggle;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Popups;
using Content.Shared.Traits.Assorted;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Server.CMU14.Threats.Mobs.WorkingJoe;

/// <summary>
///     What a hostile Joe does for itself and its own kind: pats out its own fire, and a dead fellow Joe's, once its prey is gone, keeps off
///     lava unless it is chasing someone, and repairs damaged Joes when nobody needs killing: a blowtorch for dents,
///     cable for burns, and a reset key to boot a dead one back up once it is repaired a quarter of the way.
/// </summary>
public sealed partial class CMUHostileWorkingJoeSystem
{
    /// <summary>Blackboard key the HTN repair branch walks to (the patient, or the Joe itself while held still).</summary>
    public const string RepairKey = "CMUWorkingJoeRepairCoordinates";

    /// <summary>Blackboard key the HTN repair branch waits on, so the Joe stands still while welding or being welded.</summary>
    public const string RepairWaitKey = "CMUWorkingJoeRepairWait";

    private const float RepairHold = 1.5f;

    [Dependency] private SharedRMCFlammableSystem _rmcFlammable = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private SharedDoAfterSystem _doAfter = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] private ItemToggleSystem _toggle = default!;
    [Dependency] private RMCRepairableSystem _repairable = default!;
    [Dependency] private SharedSynthSystem _synth = default!;
    [Dependency] private DefibrillatorSystem _defib = default!;

    private void Upkeep(Entity<CMUHostileWorkingJoeComponent> ent, TimeSpan now)
    {
        if (!TryComp(ent, out HTNComponent? htn))
            return;

        EntityUid? target = htn.Blackboard.TryGetValue<EntityUid>(TargetKey, out var found, EntityManager)
                            && ValidLivingMob(found)
                            && IsHuman(found)
            ? found
            : null;

        // Chasing: going for a target, or a living human was in sight on the last scan. The second matters when lava
        // is all that separates them: the chase can't be planned until the lava stops being a wall.
        var preyInSight = target is { } prey && _examine.InRangeUnOccluded(ent, prey, ent.Comp.SightRange)
                          || SawHumanLastScan(ent, now);
        var chasing = target != null || preyInSight;

        UpdateHazardAvoidance(ent, htn, chasing);
        var patted = TryPatOwnFire(ent, preyInSight, now);
        if (!TryPatFellowJoe(ent, htn, preyInSight, patted, now))
            UpdateRepair(ent, htn, chasing, now);

        UpdateDrawnTool(ent, now);
    }

    private bool SawHumanLastScan(Entity<CMUHostileWorkingJoeComponent> ent, TimeSpan now)
    {
        foreach (var (human, lastSeen) in ent.Comp.KnownHumans)
        {
            if (now - lastSeen <= ent.Comp.ScanInterval * 1.5 && ValidLivingMob(human))
                return true;
        }

        return false;
    }

    /// <summary>
    ///     Lava is a wall to an idle Joe and fair ground to a hunting one. A Joe already standing in lava may cross it,
    ///     or it could never path back out.
    /// </summary>
    private void UpdateHazardAvoidance(Entity<CMUHostileWorkingJoeComponent> ent, HTNComponent htn, bool chasing)
    {
        var avoid = !chasing && !HasComp<CMUInLavaComponent>(ent);
        if (htn.Blackboard.TryGetValue<bool>(NPCBlackboard.NavAvoidHazards, out var current, EntityManager) &&
            current == avoid)
        {
            return;
        }

        htn.Blackboard.SetValue(NPCBlackboard.NavAvoidHazards, avoid);
    }

    /// <summary>Pats at its own flames, but only once whoever it was chasing is out of sight or dead.</summary>
    private bool TryPatOwnFire(Entity<CMUHostileWorkingJoeComponent> ent, bool preyInSight, TimeSpan now)
    {
        if (preyInSight || !_rmcFlammable.IsOnFire(ent.Owner) || now < ent.Comp.NextPat)
            return false;

        ent.Comp.NextPat = now + ent.Comp.PatCooldown;
        _rmcFlammable.Pat(ent.Owner, ent.Comp.PatStacks);
        _audio.PlayPvs(ent.Comp.PatSound, ent);
        _popup.PopupEntity(Loc.GetString("cmu-working-joe-pats-own-fire", ("joe", ent.Owner)), ent, PopupType.SmallCaution);

        if (now >= ent.Comp.NextFire && TrySayLine(ent, ent.Comp.BurningLines))
            ent.Comp.NextFire = now + ent.Comp.FireCooldown;

        return true;
    }

    /// <summary>
    ///     With nobody to chase, walks over to a dead fellow Joe that is still burning and pats its flames out,
    ///     before any repairs. A living Joe pats out its own fire. True while it is busy with one.
    /// </summary>
    private bool TryPatFellowJoe(Entity<CMUHostileWorkingJoeComponent> ent, HTNComponent htn, bool preyInSight,
        bool pattedSelf, TimeSpan now)
    {
        if (preyInSight || ent.Comp.EyesRed)
        {
            ent.Comp.PatPatient = null;
            return false;
        }

        var burning = ent.Comp.PatPatient is { } current && CanPatFellow(ent, current) ? current : FindBurningJoe(ent);
        ent.Comp.PatPatient = burning;
        if (burning is not { } target)
            return false;

        StopRepair(ent, htn);
        if (!_interaction.InRangeUnobstructed(ent.Owner, target, ent.Comp.RepairRange))
        {
            htn.Blackboard.SetValue(RepairKey, _transform.GetMoverCoordinates(target));
            htn.Blackboard.Remove<float>(RepairWaitKey);
            return true;
        }

        HoldAt(htn, _transform.GetMoverCoordinates(ent));
        if (pattedSelf || now < ent.Comp.NextPat)
            return true;

        ent.Comp.NextPat = now + ent.Comp.PatCooldown;
        _rmcFlammable.Pat(target, ent.Comp.PatStacks);
        _audio.PlayPvs(ent.Comp.PatSound, ent);
        _popup.PopupEntity(Loc.GetString("cmu-working-joe-pats-fellow-fire", ("joe", ent.Owner), ("target", target)),
            target, PopupType.SmallCaution);
        return true;
    }

    private bool CanPatFellow(Entity<CMUHostileWorkingJoeComponent> ent, EntityUid other)
    {
        return other != ent.Owner &&
               !TerminatingOrDeleted(other) &&
               HasComp<CMUHostileWorkingJoeComponent>(other) &&
               _mobState.IsDead(other) &&
               _rmcFlammable.IsOnFire(other) &&
               _examine.InRangeUnOccluded(ent, other, ent.Comp.SightRange);
    }

    private EntityUid? FindBurningJoe(Entity<CMUHostileWorkingJoeComponent> ent)
    {
        EntityUid? best = null;
        var bestDistance = float.MaxValue;
        var origin = _transform.GetMapCoordinates(ent);

        _nearby.Clear();
        _lookup.GetEntitiesInRange(origin, ent.Comp.SightRange, _nearby);
        foreach (var other in _nearby)
        {
            if (!CanPatFellow(ent, other))
                continue;

            var distance = (_transform.GetMapCoordinates(other).Position - origin.Position).LengthSquared();
            if (distance >= bestDistance)
                continue;

            bestDistance = distance;
            best = other;
        }

        return best;
    }

    private void UpdateRepair(Entity<CMUHostileWorkingJoeComponent> ent, HTNComponent htn, bool chasing, TimeSpan now)
    {
        if (chasing || ent.Comp.EyesRed || htn.Blackboard.TryGetValue<EntityCoordinates>(SearchKey, out _, EntityManager))
        {
            StopRepair(ent, htn);
            ent.Comp.HeldForRepairUntil = TimeSpan.Zero;
            return;
        }

        // Another Joe is repairing this one: stand still for it.
        if (now < ent.Comp.HeldForRepairUntil && ent.Comp.RepairedBy is { } repairer && !TerminatingOrDeleted(repairer))
        {
            StopRepair(ent, htn);
            HoldAt(htn, _transform.GetMoverCoordinates(ent));
            return;
        }

        if (FindRunningRepair(ent) is { } running)
        {
            ent.Comp.RepairDoAfter = running;
            if (ent.Comp.RepairPatient is { } held)
                Hold(ent, held, htn, now);

            return;
        }

        ent.Comp.RepairDoAfter = null;

        var patient = ent.Comp.RepairPatient is { } current && CanRepair(ent, current) ? current : FindPatient(ent);
        if (patient is not { } next)
        {
            if (ent.Comp.RepairPatient != null)
                TrySayLine(ent, ent.Comp.RepairDoneLines);

            StopRepair(ent, htn);
            return;
        }

        if (next != ent.Comp.RepairPatient)
        {
            ent.Comp.RepairPatient = next;
            TrySayLine(ent, ent.Comp.RepairLines);
        }

        if (!_interaction.InRangeUnobstructed(ent.Owner, next, ent.Comp.RepairRange))
        {
            htn.Blackboard.SetValue(RepairKey, _transform.GetMoverCoordinates(next));
            htn.Blackboard.Remove<float>(RepairWaitKey);
            return;
        }

        Hold(ent, next, htn, now);

        if (!TryComp(next, out SynthComponent? synth))
        {
            StopRepair(ent, htn);
            return;
        }

        if (_mobState.IsDead(next) && ReadyToReboot(ent, next))
        {
            TryReboot(ent, next, htn, now);
            return;
        }

        if (PickRepairTool(ent, (next, synth)) is not { } tool)
        {
            StopRepair(ent, htn);
            return;
        }

        DrawTool(ent, tool, now);
        if (HasComp<BlowtorchComponent>(tool))
        {
            if (!_toggle.IsActivated(tool))
                _toggle.TryActivate(tool, ent, predicted: false, showPopup: false);

            if (!_repairable.UseFuel(tool, ent, ent.Comp.RepairFuel, true))
            {
                StopRepair(ent, htn);
                return;
            }
        }

        // The same do-after a player repairing a synthetic starts, so the heal, fuel and cable come from it.
        var args = new DoAfterArgs(EntityManager, ent, _synth.GetRepairTime((next, synth), ent), new RMCSynthRepairEvent(),
            next, target: next, used: tool)
        {
            BreakOnMove = true,
            BreakOnDropItem = true,
            BlockDuplicate = true,
            DuplicateCondition = DuplicateConditions.SameEvent,
        };

        if (_doAfter.TryStartDoAfter(args, out var id))
            ent.Comp.RepairDoAfter = id;
    }

    /// <summary>Takes the reset key in hand, switches it on and boots the patient, like a player would.</summary>
    private void TryReboot(Entity<CMUHostileWorkingJoeComponent> ent, EntityUid patient, HTNComponent htn, TimeSpan now)
    {
        if (FindTool(ent, IsChargedResetKey) is not { } key ||
            !DrawTool(ent, key, now))
        {
            StopRepair(ent, htn);
            return;
        }

        if (!_toggle.IsActivated(key))
            _toggle.TryActivate(key, ent, predicted: false, showPopup: false);

        if (!_defib.TryStartZap(key, patient, ent))
        {
            StopRepair(ent, htn);
            return;
        }

        ent.Comp.RepairDoAfter = FindRunningRepair(ent);
        TrySayLine(ent, ent.Comp.RebootLines);
    }

    /// <summary>A usable blowtorch for brute damage, else cable for burns; null when it has nothing for the damage.</summary>
    private EntityUid? PickRepairTool(Entity<CMUHostileWorkingJoeComponent> ent, Entity<SynthComponent> patient)
    {
        if (GroupDamage(patient, patient.Comp.WelderDamageGroup) > 0 &&
            FindTool(ent, uid => IsUsableWelder(ent, uid)) is { } welder)
        {
            return welder;
        }

        if (GroupDamage(patient, patient.Comp.CableCoilDamageGroup) > 0 && FindTool(ent, IsCable) is { } cable)
            return cable;

        return null;
    }

    private FixedPoint2 GroupDamage(EntityUid uid, ProtoId<DamageGroupPrototype> group)
    {
        return TryComp(uid, out DamageableComponent? damage) &&
               _damageable.GetDamagePerGroup((uid, damage)).TryGetValue(group, out var amount)
            ? amount
            : FixedPoint2.Zero;
    }

    /// <summary>A dead Joe repaired back to <see cref="CMUHostileWorkingJoeComponent.RebootHealthFraction"/> of its health.</summary>
    private bool ReadyToReboot(Entity<CMUHostileWorkingJoeComponent> ent, EntityUid patient)
    {
        if (!_thresholds.TryGetThresholdForState(patient, MobState.Dead, out var threshold) ||
            !TryComp(patient, out DamageableComponent? damage))
        {
            return false;
        }

        return _damageable.GetTotalDamage((patient, damage)) <= threshold.Value * (1 - ent.Comp.RebootHealthFraction);
    }

    /// <summary>Keeps both the repairer and its patient standing where they are for a little longer.</summary>
    private void Hold(Entity<CMUHostileWorkingJoeComponent> ent, EntityUid patient, HTNComponent htn, TimeSpan now)
    {
        HoldAt(htn, _transform.GetMoverCoordinates(ent));
        if (!TryComp(patient, out CMUHostileWorkingJoeComponent? patientJoe))
            return;

        patientJoe.RepairedBy = ent;
        patientJoe.HeldForRepairUntil = now + TimeSpan.FromSeconds(RepairHold + 1);
        if (TryComp(patient, out HTNComponent? patientHtn))
            HoldAt(patientHtn, _transform.GetMoverCoordinates(patient));
    }

    private void HoldAt(HTNComponent htn, EntityCoordinates coordinates)
    {
        htn.Blackboard.SetValue(RepairKey, coordinates);
        htn.Blackboard.SetValue(RepairWaitKey, RepairHold);
    }

    private void StopRepair(Entity<CMUHostileWorkingJoeComponent> ent, HTNComponent htn)
    {
        htn.Blackboard.Remove<EntityCoordinates>(RepairKey);
        htn.Blackboard.Remove<float>(RepairWaitKey);

        if (ent.Comp.RepairDoAfter is { } running)
            _doAfter.Cancel(running);

        ent.Comp.RepairDoAfter = null;
        if (ent.Comp.RepairPatient is { } patient && TryComp(patient, out CMUHostileWorkingJoeComponent? patientJoe) &&
            patientJoe.RepairedBy == ent.Owner)
        {
            patientJoe.RepairedBy = null;
        }

        ent.Comp.RepairPatient = null;
        if (ent.Comp.DrawnTool is { } tool && HasComp<BlowtorchComponent>(tool) && _toggle.IsActivated(tool))
            _toggle.TryDeactivate(tool, ent, predicted: false, showPopup: false);
    }

    /// <summary>
    ///     A damaged fellow hostile Joe in sight that this Joe has the tool for and no other Joe is already
    ///     repairing. A dead one only with a charged reset key to boot it afterwards.
    /// </summary>
    private bool CanRepair(Entity<CMUHostileWorkingJoeComponent> ent, EntityUid patient)
    {
        if (patient == ent.Owner ||
            TerminatingOrDeleted(patient) ||
            !TryComp(patient, out CMUHostileWorkingJoeComponent? patientJoe) ||
            !TryComp(patient, out SynthComponent? synth) ||
            !_mobQuery.TryComp(patient, out var mob))
        {
            return false;
        }

        if (_mobState.IsDead(patient, mob))
        {
            if (HasComp<UnrevivableComponent>(patient) || FindTool(ent, IsChargedResetKey) == null)
                return false;

            if (!ReadyToReboot(ent, patient) && PickRepairTool(ent, (patient, synth)) == null)
                return false;
        }
        else if (PickRepairTool(ent, (patient, synth)) == null)
        {
            return false;
        }

        if (patientJoe.RepairedBy is { } other && other != ent.Owner && !TerminatingOrDeleted(other) &&
            _timing.CurTime < patientJoe.HeldForRepairUntil)
        {
            return false;
        }

        return _examine.InRangeUnOccluded(ent, patient, ent.Comp.SightRange);
    }

    private EntityUid? FindPatient(Entity<CMUHostileWorkingJoeComponent> ent)
    {
        EntityUid? best = null;
        var bestDistance = float.MaxValue;
        var origin = _transform.GetMapCoordinates(ent).Position;

        _nearby.Clear();
        _lookup.GetEntitiesInRange(_transform.GetMapCoordinates(ent), ent.Comp.SightRange, _nearby);
        foreach (var other in _nearby)
        {
            if (!CanRepair(ent, other))
                continue;

            var distance = (_transform.GetMapCoordinates(other).Position - origin).LengthSquared();
            if (distance >= bestDistance)
                continue;

            bestDistance = distance;
            best = other;
        }

        return best;
    }
}
