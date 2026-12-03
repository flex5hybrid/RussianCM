using System.Numerics;
using Content.Shared.Actions;
using Content.Shared.Body.Part;
using Content.Shared.CMU14.Input;
using Content.Shared.CMU14.Medical.Anatomy.Bones;
using Content.Shared.CMU14.Medical.Core;
using Content.Shared.DoAfter;
using Content.Shared.Hands;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Popups;
using Content.Shared.Stunnable;
using Content.Shared.Throwing;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Input.Binding;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Random;

namespace Content.Shared.CMU14.Weapons.TwoBore;

/// <summary>
///     Brace-or-suffer recoil for <see cref="CMUTwoBoreRecoilComponent"/> guns, after CM13's twobore_recoil(). The
///     brace is an item action (and the <see cref="CMUKeyFunctions.CMUBraceWeapon"/> keybind) taking half a second.
///     A braced shot just ends the stance. An unbraced one throws the rifle back out of your hands, flings you 2-3 tiles
///     back, knocks you down and has a <see cref="CMUTwoBoreRecoilComponent.FractureChance"/> to break the arm
///     holding it.
/// </summary>
public sealed partial class CMUTwoBoreRecoilSystem : EntitySystem
{
    [Dependency] private SharedActionsSystem _actions = default!;
    [Dependency] private CMUMedicalBodyIndexSystem _bodyIndex = default!;
    [Dependency] private SharedBoneSystem _bones = default!;
    [Dependency] private SharedDoAfterSystem _doAfter = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private INetManager _net = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private SharedStunSystem _stun = default!;
    [Dependency] private ThrowingSystem _throwing = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CMUTwoBoreRecoilComponent, GetItemActionsEvent>(OnGetActions);
        SubscribeLocalEvent<CMUTwoBoreRecoilComponent, CMUTwoBoreBraceActionEvent>(OnBraceAction);
        SubscribeLocalEvent<CMUTwoBoreRecoilComponent, CMUTwoBoreBraceDoAfterEvent>(OnBraceDoAfter);
        SubscribeLocalEvent<CMUTwoBoreRecoilComponent, GunShotEvent>(OnGunShot);
        SubscribeLocalEvent<CMUTwoBoreRecoilComponent, GotUnequippedHandEvent>(OnUnequippedHand);
        SubscribeLocalEvent<CMUTwoBoreBracedComponent, MoveEvent>(OnBracedMove);

        CommandBinds.Builder
            .Bind(CMUKeyFunctions.CMUBraceWeapon,
                InputCmdHandler.FromDelegate(session =>
                    {
                        if (session?.AttachedEntity is { } user)
                            TryBraceHeld(user);
                    },
                    handle: false))
            .Register<CMUTwoBoreRecoilSystem>();
    }

    public override void Shutdown()
    {
        base.Shutdown();
        CommandBinds.Unregister<CMUTwoBoreRecoilSystem>();
    }

    private void OnGetActions(Entity<CMUTwoBoreRecoilComponent> ent, ref GetItemActionsEvent args)
    {
        if (!args.InHands)
            return;

        args.AddAction(ref ent.Comp.BraceAction, ent.Comp.BraceActionId);
        Dirty(ent);
    }

    private void OnBraceAction(Entity<CMUTwoBoreRecoilComponent> ent, ref CMUTwoBoreBraceActionEvent args)
    {
        if (args.Handled)
            return;

        args.Handled = true;
        TryBrace(ent, args.Performer);
    }

    private void TryBraceHeld(EntityUid user)
    {
        if (_hands.TryGetActiveItem(user, out var held) && TryComp(held, out CMUTwoBoreRecoilComponent? recoil))
            TryBrace((held.Value, recoil), user);
    }

    public void TryBrace(Entity<CMUTwoBoreRecoilComponent> ent, EntityUid user)
    {
        if (ent.Comp.BracedBy == user)
        {
            _popup.PopupClient(Loc.GetString("cmu-twobore-already-braced"), user, user);
            return;
        }

        if (!_hands.IsHolding(user, ent))
            return;

        var args = new DoAfterArgs(EntityManager, user, ent.Comp.BraceDelay, new CMUTwoBoreBraceDoAfterEvent(), ent, used: ent)
        {
            BreakOnMove = true,
            BreakOnDropItem = true,
            NeedHand = true,
            BlockDuplicate = true,
        };

        _doAfter.TryStartDoAfter(args);
    }

    private void OnBraceDoAfter(Entity<CMUTwoBoreRecoilComponent> ent, ref CMUTwoBoreBraceDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled || !_hands.IsHolding(args.User, ent))
            return;

        args.Handled = true;
        ent.Comp.BracedBy = args.User;
        Dirty(ent);

        var braced = EnsureComp<CMUTwoBoreBracedComponent>(args.User);
        braced.Gun = ent;
        Dirty(args.User, braced);

        _popup.PopupPredicted(Loc.GetString("cmu-twobore-brace-self", ("gun", ent)),
            Loc.GetString("cmu-twobore-brace-others", ("user", args.User), ("gun", ent)),
            args.User, args.User, PopupType.SmallCaution);
        if (ent.Comp.BraceAction is { } action)
            _actions.SetToggled(action, true);
    }

    private void OnUnequippedHand(Entity<CMUTwoBoreRecoilComponent> ent, ref GotUnequippedHandEvent args)
    {
        Unbrace(ent, false);
    }

    private void OnBracedMove(Entity<CMUTwoBoreBracedComponent> ent, ref MoveEvent args)
    {
        // Turning on the spot is fine; stepping off breaks the stance.
        if (args.OldPosition.Equals(args.NewPosition))
            return;

        if (TryComp(ent.Comp.Gun, out CMUTwoBoreRecoilComponent? recoil))
            Unbrace((ent.Comp.Gun.Value, recoil), true);
        else
            RemCompDeferred<CMUTwoBoreBracedComponent>(ent);
    }

    private void Unbrace(Entity<CMUTwoBoreRecoilComponent> ent, bool popup)
    {
        if (ent.Comp.BracedBy is not { } user)
            return;

        ent.Comp.BracedBy = null;
        Dirty(ent);
        RemCompDeferred<CMUTwoBoreBracedComponent>(user);
        if (ent.Comp.BraceAction is { } action)
            _actions.SetToggled(action, false);

        if (popup)
            _popup.PopupClient(Loc.GetString("cmu-twobore-relax"), user, user);
    }

    private void OnGunShot(Entity<CMUTwoBoreRecoilComponent> ent, ref GunShotEvent args)
    {
        var user = args.User;
        if (ent.Comp.BracedBy == user)
        {
            // CM13: a braced shot rocks you back and ends the stance, nothing more.
            Unbrace(ent, false);
            _popup.PopupPredicted(Loc.GetString("cmu-twobore-braced-shot-self", ("gun", ent)),
                Loc.GetString("cmu-twobore-braced-shot-others", ("user", user), ("gun", ent)),
                user, user, PopupType.SmallCaution);
            return;
        }

        // The rest is physics and randomness: leave it to the server so the client doesn't mispredict a broken arm.
        if (_net.IsClient)
            return;

        var userPos = _transform.GetMapCoordinates(user);
        var targetPos = _transform.ToMapCoordinates(args.ToCoordinates);
        var forward = targetPos.MapId == userPos.MapId ? targetPos.Position - userPos.Position : Vector2.Zero;
        var back = forward.LengthSquared() > 0.0001f
            ? -Vector2.Normalize(forward)
            : _random.NextAngle().ToVec();

        // Which arm takes it: the one holding the rifle.
        _hands.IsHolding(user, ent, out var handId);
        var side = BodyPartSymmetry.Right;
        if (handId != null && _hands.TryGetHand(user, handId, out var hand) && hand.Value.Location == HandLocation.Left)
            side = BodyPartSymmetry.Left;

        // The rifle leaves your hands and flies back over your shoulder.
        if (handId != null && _hands.TryDrop(user, ent.Owner, checkActionBlocker: false))
        {
            var spread = new Angle(_random.NextFloat(-MathF.PI / 4f, MathF.PI / 4f));
            _throwing.TryThrow(ent, spread.RotateVec(back) * ent.Comp.GunThrow, 6f, user, recoil: false);
        }

        _popup.PopupEntity(Loc.GetString("cmu-twobore-unbraced-self", ("gun", ent)), user, user, PopupType.LargeCaution);
        _popup.PopupEntity(Loc.GetString("cmu-twobore-unbraced-others", ("user", user), ("gun", ent)), user,
            Filter.PvsExcept(user), true, PopupType.MediumCaution);

        var fling = _random.NextFloat(ent.Comp.UserFlingMin, ent.Comp.UserFlingMax);
        _throwing.TryThrow(user, back * fling, 7f, recoil: false, doSpin: false);
        _stun.TryKnockdown(user, ent.Comp.KnockdownTime, refresh: true);

        if (_random.Prob(ent.Comp.FractureChance) &&
            _bodyIndex.TryGetBodyPart(user, new CMUMedicalBodyPartKey(BodyPartType.Arm, side), out var arm) &&
            _bones.SeedFracture(arm, FractureSeverity.Simple))
        {
            _popup.PopupEntity(Loc.GetString("cmu-twobore-fracture"), user, user, PopupType.LargeCaution);
        }
    }
}
