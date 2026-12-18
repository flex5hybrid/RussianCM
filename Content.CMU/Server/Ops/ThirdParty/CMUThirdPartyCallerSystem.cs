using Content.Server.Chat.Managers;
using Content.Server.Ghost.Roles.Components;
using Content.Shared.Access.Components;
using Content.Shared.Access.Systems;
using Content.Shared.Access;
using Content.Shared.CMU14.Threats;
using Content.Shared.Inventory;
using Content.Shared.Radio.Components;
using Robust.Shared.Containers;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;

namespace Content.Server.CMU14.Ops.ThirdParty;

/// <summary>
/// Tells third-party members who called them in: in the ghost role's description, and in chat once a player
/// takes the body (including players placed straight into it by the interest queue, who never see the menu).
/// </summary>
public sealed partial class CMUThirdPartyCallerSystem : EntitySystem
{
    [Dependency] private IChatManager _chat = default!;

    [Dependency] private SharedIdCardSystem _ids = default!;
    [Dependency] private SharedAccessSystem _access = default!;
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private SharedContainerSystem _containers = default!;

    private static readonly ProtoId<AccessLevelPrototype> IntelOffice = "CMUAccessGovforIntelRoom";
    private static readonly EntProtoId GovforIntelKey = "AU14EncryptionKeyGovforIntel";
    private static readonly EntProtoId OpforIntelKey = "AU14EncryptionKeyOpforIntel";

    public void IssueCommunications(EntityUid member, string faction, ThirdPartyCallerCommunications communications)
    {
        // The party spawner calls this once, after the ghost role's map-init has equipped its starting gear.
        var receiver = EnsureComp<CMUThirdPartyAnnouncementReceiverComponent>(member);
        receiver.Faction = faction;
        if (communications != ThirdPartyCallerCommunications.Intelligence)
            return;

        if (faction == "govfor" && _ids.TryFindIdCard(member, out var card) &&
            TryComp<AccessComponent>(card, out var access) && !access.Tags.Contains(IntelOffice))
            _access.TrySetTags(card, [.. access.Tags, IntelOffice], access);

        if (!_inventory.TryGetSlotEntity(member, "ears", out var headset) ||
            !TryComp<EncryptionKeyHolderComponent>(headset, out var holder))
            return;

        var keyId = faction == "govfor" ? GovforIntelKey : OpforIntelKey;
        foreach (var slotted in holder.KeyContainer.ContainedEntities)
        {
            if (MetaData(slotted).EntityPrototype?.ID == keyId.Id)
                return;
        }
        var key = Spawn(keyId, Transform(member).Coordinates);
        if (!_containers.Insert(key, holder.KeyContainer))
            QueueDel(key);
    }

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CMUThirdPartyCallerComponent, PlayerAttachedEvent>(OnPlayerAttached);
    }

    public void ApplyCaller(EntityUid member, ThirdPartyCaller caller)
    {
        var comp = EnsureComp<CMUThirdPartyCallerComponent>(member);
        comp.CallerName = caller.Name;
        comp.CallerFaction = caller.Faction;

        if (TryComp<GhostRoleComponent>(member, out var ghostRole))
        {
            var line = GetMessage(comp);
            ghostRole.RoleDescription = string.IsNullOrWhiteSpace(ghostRole.RoleDescription)
                ? line
                : $"{ghostRole.RoleDescription}\n{line}";
        }
    }

    private void OnPlayerAttached(Entity<CMUThirdPartyCallerComponent> ent, ref PlayerAttachedEvent args)
    {
        if (ent.Comp.Notified)
            return;

        ent.Comp.Notified = true;
        _chat.DispatchServerMessage(args.Player, GetMessage(ent.Comp));
    }

    private string GetMessage(CMUThirdPartyCallerComponent comp)
    {
        return Loc.GetString("cmu-third-party-called-by",
            ("name", comp.CallerName),
            ("faction", comp.CallerFaction));
    }
}
