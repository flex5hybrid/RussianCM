using Content.Shared._RMC14.Attachable.Systems;
using Content.Shared._RMC14.Random;
using Content.Shared._RMC14.Weapons.Common;
using Content.Shared.ActionBlocker;
using Content.Shared.Examine;
using Content.Shared.Popups;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Network;
using Robust.Shared.Timing;

namespace Content.Shared.CMU14.Weapons.Heat;

/// <summary>
/// Heats guns with <see cref="CMUGunHeatComponent"/> as they fire and locks them out when they overheat. While a gun
/// is overheated it vents: the heat drains, and the unique action pressed while the drain is inside the window cools
/// it at once.
/// </summary>
public sealed partial class CMUGunHeatSystem : EntitySystem
{
    [Dependency] private ActionBlockerSystem _actionBlocker = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private INetManager _net = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private IGameTiming _timing = default!;

    /// <summary>Keeps the vent window roll apart from the gun's other rolls on the same tick.</summary>
    private const uint VentSalt = 0x7F4A7C15;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<CMUGunHeatComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<CMUGunHeatComponent, GunShotEvent>(OnGunShot);
        SubscribeLocalEvent<CMUGunHeatComponent, AttemptShootEvent>(OnAttemptShoot);
        SubscribeLocalEvent<CMUGunHeatComponent, UniqueActionEvent>(OnUniqueAction,
            after: [typeof(AttachableHolderSystem)]);
        SubscribeLocalEvent<CMUGunHeatComponent, ExaminedEvent>(OnExamined);
    }

    /// <summary>The gun's heat right now, from 0 to 1, after cooling since the last change.</summary>
    public float GetHeat(CMUGunHeatComponent comp)
    {
        if (comp.Heat <= 0f)
            return 0f;

        var elapsed = _timing.CurTime - comp.LastUpdate;
        if (!comp.Overheated)
            elapsed -= comp.CoolDelay;

        if (elapsed <= TimeSpan.Zero)
            return comp.Heat;

        var rate = comp.Overheated ? comp.OverheatCoolRate : comp.CoolRate;
        return MathF.Max(0f, comp.Heat - rate * (float) elapsed.TotalSeconds);
    }

    /// <summary>Locked out and venting: overheated and not yet cooled all the way.</summary>
    public bool IsOverheated(CMUGunHeatComponent comp)
    {
        return comp.Overheated && GetHeat(comp) > 0f;
    }

    /// <summary>How far the vent has drained, from 0 (just overheated) to 1 (cool).</summary>
    public float GetVentProgress(CMUGunHeatComponent comp)
    {
        return Math.Clamp(1f - GetHeat(comp), 0f, 1f);
    }

    /// <summary>Whether the unique action would try for an instant cooldown right now.</summary>
    public bool CanVent(CMUGunHeatComponent comp)
    {
        return IsOverheated(comp) && !comp.VentAttempted;
    }

    /// <summary>How strongly the barrel glows at the given heat, from 0 to 1.</summary>
    public static float GetGlow(CMUGunHeatComponent comp, float heat)
    {
        var range = 1f - comp.GlowHeat;
        return range <= 0f ? 0f : Math.Clamp((heat - comp.GlowHeat) / range, 0f, 1f);
    }

    private void OnMapInit(Entity<CMUGunHeatComponent> ent, ref MapInitEvent args)
    {
        ent.Comp.LastUpdate = _timing.CurTime;
        Dirty(ent);
    }

    private void OnGunShot(Entity<CMUGunHeatComponent> ent, ref GunShotEvent args)
    {
        if (args.Ammo.Count == 0)
            return;

        var heat = GetHeat(ent.Comp);
        if (ent.Comp.Overheated && heat <= 0f)
            ClearOverheat(ent.Comp);

        heat += ent.Comp.HeatPerShot * args.Ammo.Count;
        ent.Comp.LastUpdate = _timing.CurTime;
        if (heat >= 1f)
        {
            Overheat(ent, args.User);
            return;
        }

        ent.Comp.Heat = heat;
        Dirty(ent);
    }

    private void OnAttemptShoot(Entity<CMUGunHeatComponent> ent, ref AttemptShootEvent args)
    {
        if (!IsOverheated(ent.Comp))
            return;

        args.Cancelled = true;

        if (_timing.CurTime < ent.Comp.NextPopupTime)
            return;

        ent.Comp.NextPopupTime = _timing.CurTime + ent.Comp.PopupCooldown;
        _popup.PopupClient(Loc.GetString("cmu-gun-heat-overheated-blocked"), ent, args.User, PopupType.SmallCaution);
    }

    private void OnUniqueAction(Entity<CMUGunHeatComponent> ent, ref UniqueActionEvent args)
    {
        // only while it's venting: otherwise the key does whatever else the gun uses it for
        if (args.Handled || !IsOverheated(ent.Comp))
            return;

        args.Handled = true;
        TryInstantCool(ent, args.UserUid);
    }

    /// <summary>The one try per overheat: inside the window it cools at once, otherwise it keeps cooling on its own.</summary>
    public bool TryInstantCool(Entity<CMUGunHeatComponent> ent, EntityUid user)
    {
        if (!CanVent(ent.Comp) || !_actionBlocker.CanInteract(user, ent))
            return false;

        var progress = GetVentProgress(ent.Comp);
        var hit = progress >= ent.Comp.VentWindowStart && progress <= ent.Comp.VentWindowStart + ent.Comp.VentWindow;
        if (!hit)
        {
            ent.Comp.VentAttempted = true;
            Dirty(ent);
            _audio.PlayPredicted(ent.Comp.VentMissSound, ent, user);
            _popup.PopupClient(Loc.GetString("cmu-gun-heat-vent-miss"), ent, user, PopupType.SmallCaution);
            return false;
        }

        ent.Comp.Heat = 0f;
        ent.Comp.LastUpdate = _timing.CurTime;
        ClearOverheat(ent.Comp);
        Dirty(ent);
        _audio.PlayPredicted(ent.Comp.VentSuccessSound, ent, user);
        _popup.PopupClient(Loc.GetString("cmu-gun-heat-vent-success"), ent, user);
        return true;
    }

    /// <summary>The same roll on the client and the server for a given tick and gun, so the window is predicted.</summary>
    private float RollVentWindow(EntityUid gun)
    {
        long seed = _timing.CurTick.Value;
        seed <<= 32;
        seed |= (uint) GetNetEntity(gun).Id ^ VentSalt;
        return new Xoroshiro64S(seed).NextFloat();
    }

    private void Overheat(Entity<CMUGunHeatComponent> ent, EntityUid? user)
    {
        ent.Comp.Heat = 1f;
        ent.Comp.Overheated = true;
        ent.Comp.VentAttempted = false;
        ent.Comp.LastUpdate = _timing.CurTime;
        var span = MathF.Max(0f, ent.Comp.VentWindowMax - ent.Comp.VentWindowMin);
        ent.Comp.VentWindowStart = ent.Comp.VentWindowMin + span * RollVentWindow(ent);
        Dirty(ent);

        _audio.PlayPredicted(ent.Comp.VentFailSound, ent, user);
        if (user != null)
            _popup.PopupClient(Loc.GetString("cmu-gun-heat-overheated"), ent, user.Value, PopupType.MediumCaution);

        ent.Comp.NextPopupTime = _timing.CurTime + ent.Comp.PopupCooldown;
    }

    private static void ClearOverheat(CMUGunHeatComponent comp)
    {
        comp.Overheated = false;
        comp.VentAttempted = false;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        // a vent left to run its course ends when the gun has cooled; only the server calls it
        if (_net.IsClient)
            return;

        var query = EntityQueryEnumerator<CMUGunHeatComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (!comp.Overheated || GetHeat(comp) > 0f)
                continue;

            comp.Heat = 0f;
            comp.LastUpdate = _timing.CurTime;
            ClearOverheat(comp);
            Dirty(uid, comp);
            _audio.PlayPvs(comp.VentSuccessSound, uid);
        }
    }

    private void OnExamined(Entity<CMUGunHeatComponent> ent, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange)
            return;

        var heat = GetHeat(ent.Comp);
        if (IsOverheated(ent.Comp))
            args.PushMarkup(Loc.GetString("cmu-gun-heat-examine-overheated"));
        else if (heat >= 0.75f)
            args.PushMarkup(Loc.GetString("cmu-gun-heat-examine-critical"));
        else if (heat >= ent.Comp.GlowHeat)
            args.PushMarkup(Loc.GetString("cmu-gun-heat-examine-hot"));
        else if (heat > 0.1f)
            args.PushMarkup(Loc.GetString("cmu-gun-heat-examine-warm"));
    }
}
