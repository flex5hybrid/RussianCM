using Content.Client.Clothing;
using Content.Shared._RuCM.VoiceChat;
using Content.Shared.Clothing;
using Content.Shared.Item;
using Robust.Client.GameObjects;
using Robust.Shared.Containers;
using Robust.Shared.Utility;

namespace Content.Client._RuCM.VoiceChat;

public sealed partial class PortableRadioVisualSystem : EntitySystem
{
    private static readonly ResPath Art = new("_RuCM/Objects/portable_radio.rsi");

    [Dependency] private PortableRadioSystem _radios = default!;
    [Dependency] private SharedItemSystem _items = default!;
    [Dependency] private SpriteSystem _sprites = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<PortableRadioComponent, ComponentStartup>(OnRadioStartup);
        SubscribeLocalEvent<PortableRadioMountComponent, GetEquipmentVisualsEvent>(OnArmorWorn, after: [typeof(ClientClothingSystem)]);
        SubscribeLocalEvent<PortableRadioMountComponent, EntInsertedIntoContainerMessage>(OnMounted);
        SubscribeLocalEvent<PortableRadioMountComponent, EntRemovedFromContainerMessage>(OnUnmounted);
        SubscribeLocalEvent<PortableRadioMountComponent, ComponentStartup>(OnMountStartup);
    }

    private void OnRadioStartup(Entity<PortableRadioComponent> radio, ref ComponentStartup args)
    {
        if (TryComp(radio, out SpriteComponent? sprite))
            _sprites.LayerSetRsi((radio.Owner, sprite), 0, Art, IconState(radio.Comp));
    }

    private void OnArmorWorn(Entity<PortableRadioMountComponent> armor, ref GetEquipmentVisualsEvent args)
    {
        if (args.Slot == PortableRadioSystem.ArmorSlot && _radios.GetMountedRadio(armor) is { } item
            && TryComp(item, out PortableRadioComponent? radio))
        {
            AddWornLayer("rucm-radio-armor", radio, ref args, 0.22f);
        }
    }

    private void OnMounted(Entity<PortableRadioMountComponent> armor, ref EntInsertedIntoContainerMessage args)
    {
        if (args.Container.ID == PortableRadioSystem.Mount)
            _items.VisualsChanged(armor);
    }

    private void OnUnmounted(Entity<PortableRadioMountComponent> armor, ref EntRemovedFromContainerMessage args)
    {
        if (args.Container.ID == PortableRadioSystem.Mount)
            _items.VisualsChanged(armor);
    }

    private void OnMountStartup(Entity<PortableRadioMountComponent> armor, ref ComponentStartup args) =>
        _items.VisualsChanged(armor);

    private static string IconState(PortableRadioComponent radio) => radio.Civilian ? "civil" : "military";

    private static void AddWornLayer(string key, PortableRadioComponent radio, ref GetEquipmentVisualsEvent args, float height = 0)
    {
        args.Layers.Add((key, new PrototypeLayerData
        {
            RsiPath = Art.ToString(),
            State = $"worn-{IconState(radio)}",
            Offset = new System.Numerics.Vector2(0, height),
            Visible = true,
        }));
    }
}
