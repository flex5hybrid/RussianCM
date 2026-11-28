using Content.Server.GameTicking;
using Content.Server.Power.Components;
using Content.Server.Station.Systems;
using Content.Shared.Administration.Logs;
using Content.Shared.RuMC.Photocopier.Paperwork;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Database;
using Content.Shared.Paper;
using Content.Shared.Power;
using Content.Shared.UserInterface;
using Robust.Server.GameObjects;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.ContentPack;
using Robust.Shared.Prototypes;

namespace Content.Server.RuMC.Photocopier.Paperwork;

public sealed class RuMCPaperworkCopierSystem : EntitySystem
{
    [Dependency] private readonly ItemSlotsSystem _itemSlotsSystem = default!;
    [Dependency] private readonly SharedAppearanceSystem _appearanceSystem = default!;
    [Dependency] private readonly PaperSystem _paperSystem = default!;
    [Dependency] private readonly SharedAudioSystem _audioSystem = default!;
    [Dependency] private readonly UserInterfaceSystem _userInterface = default!;
    [Dependency] private readonly ISharedAdminLogManager _adminLogger = default!;
    [Dependency] private readonly IResourceManager _resourceManager = default!;
    [Dependency] private readonly GameTicker _gameTicker = default!;
    [Dependency] private readonly StationSystem _station = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly MetaDataSystem _metaDataSystem = default!;

    private const string PaperSlotId = "rumc_paperwork_copier_paper";
    private const string PlainPaperPrototype = "Paper";

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<RuMCPaperworkCopierComponent, ComponentInit>(OnComponentInit);
        SubscribeLocalEvent<RuMCPaperworkCopierComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<RuMCPaperworkCopierComponent, ComponentRemove>(OnComponentRemove);

        SubscribeLocalEvent<RuMCPaperworkCopierComponent, EntInsertedIntoContainerMessage>(OnItemSlotChanged);
        SubscribeLocalEvent<RuMCPaperworkCopierComponent, EntRemovedFromContainerMessage>(OnItemSlotChanged);
        SubscribeLocalEvent<RuMCPaperworkCopierComponent, PowerChangedEvent>(OnPowerChanged);

        SubscribeLocalEvent<RuMCPaperworkCopierComponent, AfterActivatableUIOpenEvent>(OnToggleInterface);
        SubscribeLocalEvent<RuMCPaperworkCopierComponent, RuMCPaperworkCopierChoseFormMessage>(OnFormButtonPressed);
        SubscribeLocalEvent<RuMCPaperworkCopierComponent, RuMCPaperworkCopierPrintMessage>(OnPrintButtonPressed);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<RuMCPaperworkCopierComponent, ApcPowerReceiverComponent>();
        while (query.MoveNext(out var uid, out var copier, out var receiver))
        {
            if (!receiver.Powered)
                continue;

            ProcessPrintingAnimation(uid, frameTime, copier);
            ProcessScanningAnimation(uid, frameTime, copier);
            ProcessUseTimeout(uid, frameTime, copier);
        }
    }

    private void ProcessPrintingAnimation(EntityUid uid, float frameTime, RuMCPaperworkCopierComponent comp)
    {
        if (comp.ScanningTimeRemaining > 0)
            return;

        if (comp.PrintingTimeRemaining > 0)
        {
            comp.PrintingTimeRemaining -= frameTime;
            UpdateAppearance(uid, comp);

            if (comp.PrintingTimeRemaining <= 0)
            {
                SpawnPaperFromQueue(uid, comp);
                UpdateUserInterface(uid, comp);
            }

            return;
        }

        if (comp.PrintingQueue.Count > 0)
        {
            comp.PrintingTimeRemaining = comp.PrintingTime;
            _audioSystem.PlayPvs(comp.PrintSound, uid, AudioParams.Default.WithVolume(-4f));
        }
    }

    private void ProcessScanningAnimation(EntityUid uid, float frameTime, RuMCPaperworkCopierComponent comp)
    {
        if (comp.ScanningTimeRemaining <= 0)
            return;

        comp.ScanningTimeRemaining -= frameTime;
        UpdateAppearance(uid, comp);

        if (comp.ScanningTimeRemaining > 0)
            return;

        _itemSlotsSystem.SetLock(uid, comp.PaperSlot, false);
        TryQueueCopy(uid, comp);
        UpdateUserInterface(uid, comp);
    }

    private void ProcessUseTimeout(EntityUid uid, float frameTime, RuMCPaperworkCopierComponent comp)
    {
        if (comp.UseTimeoutRemaining <= 0)
            return;

        comp.UseTimeoutRemaining -= frameTime;

        if (comp.UseTimeoutRemaining <= 0)
            UpdateUserInterface(uid, comp);
    }

    private void OnComponentInit(EntityUid uid, RuMCPaperworkCopierComponent component, ComponentInit args)
    {
        _itemSlotsSystem.AddItemSlot(uid, PaperSlotId, component.PaperSlot);
        UpdateAppearance(uid, component);
    }

    private void OnComponentRemove(EntityUid uid, RuMCPaperworkCopierComponent component, ComponentRemove args)
    {
        _itemSlotsSystem.RemoveItemSlot(uid, component.PaperSlot);
    }

    private void OnMapInit(EntityUid uid, RuMCPaperworkCopierComponent component, MapInitEvent args)
    {
        UpdateUserInterface(uid, component);
    }

    private void OnItemSlotChanged(EntityUid uid, RuMCPaperworkCopierComponent component, ContainerModifiedMessage args)
    {
        if (!component.Initialized)
            return;

        if (args.Container.ID != component.PaperSlot.ID)
            return;

        UpdateUserInterface(uid, component);
    }

    private void OnPowerChanged(EntityUid uid, RuMCPaperworkCopierComponent component, ref PowerChangedEvent args)
    {
        var isScanInterrupted = !args.Powered && component.ScanningTimeRemaining > 0;
        if (isScanInterrupted)
        {
            component.ScanningTimeRemaining = 0f;

            _itemSlotsSystem.SetLock(uid, component.PaperSlot, false);
            _itemSlotsSystem.TryEject(uid, component.PaperSlot, null, out var _, true);
        }

        var isPrintInterrupted = !args.Powered && component.PrintingTimeRemaining > 0;
        if (isPrintInterrupted)
            component.PrintingTimeRemaining = 0f;

        if (isScanInterrupted || isPrintInterrupted)
            UpdateAppearance(uid, component);

        _itemSlotsSystem.SetLock(uid, component.PaperSlot, !args.Powered);
        UpdateUserInterface(uid, component);
    }

    private void OnToggleInterface(EntityUid uid, RuMCPaperworkCopierComponent component, AfterActivatableUIOpenEvent args)
    {
        UpdateUserInterface(uid, component);
    }

    private void OnFormButtonPressed(EntityUid uid, RuMCPaperworkCopierComponent component, RuMCPaperworkCopierChoseFormMessage args)
    {
        // The id comes from the client: only an existing form of an allowed faction.
        if (!_proto.TryIndex(args.PaperworkForm, out var form))
            return;

        if (component.AllowedFormCategories?.Contains(form.Category) != true)
            return;

        component.ChosenPaper = args.PaperworkForm;
        UpdateUserInterface(uid, component);
    }

    private void OnPrintButtonPressed(EntityUid uid, RuMCPaperworkCopierComponent component, RuMCPaperworkCopierPrintMessage args)
    {
        // The window disables the buttons while busy, so a request in this state is forged.
        if (IsPowered(uid) && component.UseTimeoutRemaining <= 0 && component.ScanningTimeRemaining <= 0)
        {
            switch (args.Mode)
            {
                case RuMCPaperworkCopierMode.Copy:
                    StartCopy(uid, component, args.Actor);
                    break;
                case RuMCPaperworkCopierMode.Print:
                    StartFormPrint(uid, component, args.Actor);
                    break;
            }
        }

        UpdateUserInterface(uid, component);
    }

    private void StartCopy(EntityUid uid, RuMCPaperworkCopierComponent component, EntityUid actor)
    {
        if (component.PaperSlot.Item == null)
            return;

        component.ScanningTimeRemaining = component.ScanningTime;
        component.UseTimeoutRemaining += component.UseTimeout + component.ScanningTime;
        component.JobDuration = component.UseTimeoutRemaining;
        _itemSlotsSystem.SetLock(uid, component.PaperSlot, true);
        _audioSystem.PlayPvs(component.ScanSound, uid);
        UpdateAppearance(uid, component);

        _adminLogger.Add(LogType.Action, LogImpact.Low, $"{ToPrettyString(actor):actor} started copying a document on photocopier");
    }

    private void StartFormPrint(EntityUid uid, RuMCPaperworkCopierComponent component, EntityUid actor)
    {
        if (component.ChosenPaper is not { } form || !_proto.TryIndex(form, out var formPrototype))
            return;

        using var reader = _resourceManager.ContentFileReadText(formPrototype.Text);
        var text = reader.ReadToEnd();

        var stationName = _station.GetOwningStation(uid) is { } station ? Name(station) : null;
        text = RuMCPaperworkTextSubstitutions.ApplyBase(text, GetFormName(formPrototype), _gameTicker.RoundDuration(), stationName);

        var printout = new RuMCPaperworkCopierPrintout(
            text,
            Loc.GetString("rumc-paperwork-copier-printed-document"),
            formPrototype.PaperPrototype,
            null,
            null);

        component.PrintingQueue.Enqueue(printout);
        component.UseTimeoutRemaining += component.UseTimeout;
        component.JobDuration = component.UseTimeoutRemaining;

        _adminLogger.Add(LogType.Action, LogImpact.Low, $"{ToPrettyString(actor):actor} started printing form '{GetFormName(formPrototype)}' on photocopier");
    }

    private bool TryQueueCopy(EntityUid uid, RuMCPaperworkCopierComponent component)
    {
        var copyEntity = component.PaperSlot.Item;
        if (copyEntity == null)
            return false;

        if (!TryComp<MetaDataComponent>(copyEntity, out var metadata) ||
            !TryComp<PaperComponent>(copyEntity, out var paper))
            return false;

        component.PrintingQueue.Enqueue(new RuMCPaperworkCopierPrintout(
            paper.Content,
            metadata.EntityName,
            PlainPaperPrototype,
            paper.StampState,
            paper.StampedBy));

        return true;
    }

    /// <summary>
    /// Form name: a localization key if one exists, otherwise the text from the prototype as is.
    /// </summary>
    private string GetFormName(RuMCPaperworkFormPrototype form)
    {
        return Loc.TryGetString(form.Name, out var name) ? name : form.Name;
    }

    private void UpdateAppearance(EntityUid uid, RuMCPaperworkCopierComponent? component = null)
    {
        if (!Resolve(uid, ref component))
            return;

        if (component.ScanningTimeRemaining > 0)
            _appearanceSystem.SetData(uid, RuMCPaperworkCopierVisuals.VisualState, RuMCPaperworkCopierVisualState.Scanning);
        else if (component.PrintingTimeRemaining > 0)
            _appearanceSystem.SetData(uid, RuMCPaperworkCopierVisuals.VisualState, RuMCPaperworkCopierVisualState.Printing);
        else
            _appearanceSystem.SetData(uid, RuMCPaperworkCopierVisuals.VisualState, RuMCPaperworkCopierVisualState.Normal);
    }

    private void UpdateUserInterface(EntityUid uid, RuMCPaperworkCopierComponent? component = null)
    {
        if (!Resolve(uid, ref component))
            return;

        string? paperName = null;
        string? paperContent = null;

        if (component.PaperSlot.Item is { } paperUid)
        {
            paperName = Name(paperUid);
            paperContent = TryComp<PaperComponent>(paperUid, out var paper) ? paper.Content : null;
        }

        var powered = IsPowered(uid);
        var stage = GetStage(component);
        var busyRemaining = Math.Max(0f, component.UseTimeoutRemaining);
        var busyTotal = Math.Max(component.JobDuration, busyRemaining);

        var state = new RuMCPaperworkCopierUiState(
            powered && stage == RuMCPaperworkCopierStage.Idle,
            powered,
            stage,
            busyRemaining,
            busyTotal,
            paperName,
            paperContent,
            component.ChosenPaper,
            component.AllowedFormCategories);
        _userInterface.SetUiState(uid, RuMCPaperworkCopierUiKey.Key, state);
    }

    private bool IsPowered(EntityUid uid)
    {
        return !TryComp<ApcPowerReceiverComponent>(uid, out var receiver) || receiver.Powered;
    }

    private static RuMCPaperworkCopierStage GetStage(RuMCPaperworkCopierComponent component)
    {
        if (component.ScanningTimeRemaining > 0)
            return RuMCPaperworkCopierStage.Scanning;

        if (component.PrintingTimeRemaining > 0 || component.PrintingQueue.Count > 0)
            return RuMCPaperworkCopierStage.Printing;

        return component.UseTimeoutRemaining > 0
            ? RuMCPaperworkCopierStage.Cooldown
            : RuMCPaperworkCopierStage.Idle;
    }

    private void SpawnPaperFromQueue(EntityUid uid, RuMCPaperworkCopierComponent? component = null)
    {
        if (!Resolve(uid, ref component) || component.PrintingQueue.Count == 0)
            return;

        var printout = component.PrintingQueue.Dequeue();

        var printed = Spawn(printout.PrototypeId, Transform(uid).Coordinates);
        _metaDataSystem.SetEntityName(printed, Loc.GetString("rumc-paperwork-copier-printed-document"));

        if (!TryComp<PaperComponent>(printed, out var paper))
            return;

        _paperSystem.SetContent((printed, paper), printout.Content);

        if (printout.StampState == null)
            return;

        foreach (var stamp in printout.StampedBy)
        {
            _paperSystem.TryStamp((printed, paper), stamp, printout.StampState);
        }
    }
}
