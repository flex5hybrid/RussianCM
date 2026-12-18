using System.Linq;
using Content.Shared._RMC14.Attachable.Components;
using Content.Shared.CMU14.Attachable;
using Content.Shared.Examine;
using Content.Shared.Popups;
using Content.Shared.Verbs;
using Content.Shared.Whitelist;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Shared._RMC14.Attachable.Systems;

public sealed partial class AttachableHolderSystem
{
    [Dependency] private IPrototypeManager _attachmentPrototypes = default!;
    [Dependency] private ExamineSystemShared _attachmentExamine = default!;
    [Dependency] private SharedPopupSystem _attachmentPopup = default!;

    private void InitializeAttachmentExamine()
    {
        SubscribeLocalEvent<AttachableHolderComponent, ExaminedEvent>(OnAttachmentHolderExamined);
        SubscribeLocalEvent<AttachableHolderComponent, GetVerbsEvent<ExamineVerb>>(OnAttachmentHolderVerb);
    }

    private static bool HasCMUSlingRail(IReadOnlyDictionary<string, AttachableSlot> slots)
    {
        return slots.TryGetValue(CMUSlingRailSlot, out var rail) &&
               rail.Whitelist?.Tags is { } tags &&
               (tags.Contains("RMCAttachmentMagneticHarness") || tags.Contains("RMCAttachmentRail"));
    }

    private static bool IsAttachmentMountCompatible(IReadOnlyDictionary<string, AttachableSlot> slots,
        string slotId, AttachableSlot slot, CMUSlingMount? mount, Func<EntityWhitelist?, bool> matches)
    {
        return mount switch
        {
            null => matches(slot.Whitelist),
            CMUSlingMount.Rail => slotId == CMUSlingRailSlot && matches(slot.Whitelist),
            // CMU14: explicit carry slots can exist without a rail. Respect both whitelists when present.
            CMUSlingMount.Sling => slotId == CMUSlingSlot && !slot.Locked && matches(slot.Whitelist) &&
                (!slots.TryGetValue(CMUSlingRailSlot, out var rail) || matches(rail.Whitelist)),
            CMUSlingMount.Underbarrel => slotId == CMUSlingUnderbarrelSlot && !slot.Locked &&
                slots.TryGetValue(CMUSlingRailSlot, out var rail) && !rail.Locked && matches(rail.Whitelist),
            _ => false,
        };
    }

    private void OnAttachmentHolderExamined(Entity<AttachableHolderComponent> holder, ref ExaminedEvent args)
    {
        foreach (var (slot, state) in GetSlotsForStripUi(holder))
        {
            var key = state.Item2 && state.Item1 != null ? "rumc-attachment-fixed" :
                state.Item1 == null ? "rumc-attachment-empty" : "rumc-attachment-current";
            args.PushText(Loc.GetString(key, ("slot", Loc.GetString(slot)), ("item", state.Item1 ?? string.Empty)));
        }
    }

    private void OnAttachmentHolderVerb(Entity<AttachableHolderComponent> holder, ref GetVerbsEvent<ExamineVerb> args)
    {
        if (!args.CanAccess || holder.Comp.Slots.Count == 0)
            return;

        var attachments = _attachmentPrototypes.EnumeratePrototypes<EntityPrototype>()
            .Where(p => !p.Abstract && p.TryGetComponent<AttachableComponent>(out _))
            .ToArray();
        var message = new FormattedMessage();
        foreach (var (id, slot) in holder.Comp.Slots)
        {
            var names = attachments.Where(p => MatchesAttachmentPrototype(holder.Comp.Slots, id, slot, p))
                .Select(p => p.Name);
            AddCompatibilityList(message, Loc.GetString(id), names);
        }

        AddCompatibilityVerb(args, holder.Comp, message);
    }

    internal void AddAttachableCompatibilityVerb(Entity<AttachableComponent> attachable, ref GetVerbsEvent<ExamineVerb> args)
    {
        if (!args.CanAccess)
            return;

        var message = new FormattedMessage();
        TryComp<CMUSlingComponent>(attachable, out var sling);
        var matches = new Dictionary<string, List<string>>();
        foreach (var weapon in _attachmentPrototypes.EnumeratePrototypes<EntityPrototype>())
        {
            if (weapon.Abstract || !weapon.TryGetComponent<AttachableHolderComponent>(out var holder) ||
                !weapon.TryGetComponent<Content.Shared.Weapons.Ranged.Components.GunComponent>(out _))
                continue;

            var slots = holder.Slots;
            if (sling != null && HasCMUSlingRail(slots))
            {
                slots = new Dictionary<string, AttachableSlot>(slots);
                slots.TryAdd(CMUSlingUnderbarrelSlot, new AttachableSlot());
                slots.TryAdd(CMUSlingSlot, new AttachableSlot
                {
                    Whitelist = new EntityWhitelist { Components = ["CMUSling"] },
                });
            }

            foreach (var (id, slot) in slots)
            {
                if (!IsAttachmentMountCompatible(slots, id, slot, sling?.Mount, list => _whitelist.IsWhitelistPass(list, attachable.Owner)))
                    continue;

                if (!matches.TryGetValue(id, out var names))
                    matches.Add(id, names = new List<string>());
                names.Add(weapon.Name);
            }
        }

        foreach (var (id, names) in matches.OrderBy(pair => Loc.GetString(pair.Key), StringComparer.CurrentCulture))
            AddCompatibilityList(message, Loc.GetString(id), names);

        if (message.IsEmpty)
            message.AddText(Loc.GetString("rumc-attachment-no-compatible"));
        AddCompatibilityVerb(args, attachable.Comp, message);
    }

    private bool MatchesAttachmentPrototype(IReadOnlyDictionary<string, AttachableSlot> slots, string id,
        AttachableSlot slot, EntityPrototype attachment)
    {
        attachment.TryGetComponent<CMUSlingComponent>(out var sling);
        return IsAttachmentMountCompatible(slots, id, slot, sling?.Mount,
            list => _whitelist.IsWhitelistPass(list, attachment));
    }

    private void AddCompatibilityList(FormattedMessage message, string title, IEnumerable<string> names)
    {
        message.AddText(title);
        message.PushNewline();
        var entries = names.Distinct().Order(StringComparer.CurrentCulture).ToArray();
        if (entries.Length == 0)
        {
            message.AddText(Loc.GetString("rumc-attachment-no-compatible"));
            message.PushNewline();
            return;
        }

        foreach (var group in entries.Chunk(4))
        {
            message.AddText(string.Join(", ", group));
            message.PushNewline();
        }
    }

    private void AddCompatibilityVerb(GetVerbsEvent<ExamineVerb> args, Component component, FormattedMessage message)
    {
        _attachmentExamine.AddDetailedExamineVerb(args, component, message,
            Loc.GetString("rumc-attachment-compatibility"), "/Textures/Interface/VerbIcons/information.svg.192dpi.png");
    }

    private void ReportAttachmentFailure(Entity<AttachableHolderComponent> holder, EntityUid item, EntityUid user, string slotId)
    {
        TryComp<CMUSlingComponent>(item, out var sling);
        var blocked = holder.Comp.Slots.Any(slot => (string.IsNullOrEmpty(slotId) || slot.Key == slotId) &&
            slot.Value.Locked && TryGetAttachable(holder, slot.Key, out _) &&
            IsAttachmentMountCompatible(holder.Comp.Slots, slot.Key, slot.Value, sling?.Mount,
                list => _whitelist.IsWhitelistPass(list, item)));
        var key = blocked ? "rumc-attachment-install-fixed" : !string.IsNullOrEmpty(slotId) ? "rumc-attachment-install-wrong-slot" :
            sling != null ? "rumc-attachment-install-sling-mode" : "rumc-attachment-install-incompatible";
        _attachmentPopup.PopupClient(Loc.GetString(key), holder, user);
    }
}
