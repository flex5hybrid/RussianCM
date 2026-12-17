using System.Numerics;
using Content.Client.Gameplay;
using Content.Shared._RMC14.Announce;
using Content.Shared._RMC14.CCVar;
using Robust.Client.Audio;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controllers;
using Robust.Shared.Configuration;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;
using Content.Shared.CMU14.Announce.Overlay;
using Content.Shared.CMU14.Announce.Overlay.Animations;
using Content.Client._RMC14.Announce;
using Content.Shared.Ghost;
using Content.Shared.Ghost.Components;

namespace Content.Client.CMU14.Announce.Overlay;

public sealed class CMUAnnouncementUIController : UIController,
    IOnStateEntered<GameplayState>,
    IOnStateExited<GameplayState>,
    IOnSystemChanged<CMUAnnouncementOverlayUISystem>
{
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IComponentFactory _compFactory = default!;
    [Dependency] private IEntityManager _entities = default!;
    [Dependency] private IPrototypeManager _prototype = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private ISharedPlayerManager _player = default!;

    [UISystemDependency] private readonly AudioSystem? _audio = default!;

    public const int MinVisible = 1;
    public const int MaxVisible = 4;
    private const int MaxQueued = 32;
    private const string GlitchCharacters = "#$%&*@!?/|<>{}";

    private readonly List<ActiveAnnouncement> _active = new();
    private readonly List<CMUAnnouncementDisplay> _queue = new();
    private bool _inGameplay;
    private long _nextOrder;
    private int _maxVisible = 2;
    private Dictionary<string, CMUAnnouncementOverride> _overrides = new();
    private AnnouncementDisplayPreference _style = AnnouncementDisplayPreference.Default;
    private Dictionary<string, AnnouncementDisplayPreference> _styleOverrides = new();
    private CMUAnnouncementArea? _updatingArea;

    /// <summary>How long an observer's <see cref="CMUAnnouncementPresetComponent.ObserverAfterClassic"/> card waits for a classic card sent with it.</summary>
    private static readonly TimeSpan ObserverClassicGrace = TimeSpan.FromSeconds(0.75);

    /// <summary>Observer cards held back until the classic portrait card is done.</summary>
    private readonly List<(CMUAnnouncementDisplay Display, TimeSpan NotBefore)> _observerHeld = new();

    public override void Initialize()
    {
        base.Initialize();
        _cfg.OnValueChanged(CMUAnnouncementCVars.CMUAnnouncementMaxVisible, OnMaxVisibleChanged, true);
        _cfg.OnValueChanged(CMUAnnouncementCVars.CMUAnnouncementOverrides, OnOverridesChanged, true);
        // The Accessibility tab's announcement style, overall and per announcement, applies to overlay cards too.
        _cfg.OnValueChanged(RMCCVars.RMCAnnouncementStyle, OnStyleChanged, true);
        _cfg.OnValueChanged(RMCCVars.RMCAnnouncementStyleOverrides, OnStyleOverridesChanged, true);
        UIManager.OnScreenChanged += _ => FillSlots();
    }

    public void OnSystemLoaded(CMUAnnouncementOverlayUISystem system)
    {
        system.AnnouncementReceived += OnAnnouncementReceived;
    }

    public void OnSystemUnloaded(CMUAnnouncementOverlayUISystem system)
    {
        system.AnnouncementReceived -= OnAnnouncementReceived;
    }

    public void OnStateEntered(GameplayState state)
    {
        _inGameplay = true;
        FillSlots();
    }

    public void OnStateExited(GameplayState state)
    {
        for (var i = _active.Count - 1; i >= 0; i--)
        {
            RemoveActive(i);
        }

        _queue.Clear();
        _observerHeld.Clear();
        _inGameplay = false;
        GetArea();
    }

    public static Vector2 GetDefaultPivot(CMUAnnouncementPosition position)
    {
        return position switch
        {
            CMUAnnouncementPosition.TopLeft => new Vector2(0, 0),
            CMUAnnouncementPosition.TopCenter => new Vector2(0.5f, 0),
            CMUAnnouncementPosition.TopRight => new Vector2(1, 0),
            CMUAnnouncementPosition.MiddleLeft => new Vector2(0, 0.5f),
            CMUAnnouncementPosition.MiddleCenter => new Vector2(0.5f, 0.5f),
            CMUAnnouncementPosition.MiddleRight => new Vector2(1, 0.5f),
            CMUAnnouncementPosition.BottomLeft => new Vector2(0, 1),
            CMUAnnouncementPosition.BottomCenter => new Vector2(0.5f, 1),
            CMUAnnouncementPosition.BottomRight => new Vector2(1, 1),
            _ => Vector2.Zero,
        };
    }

    private void OnMaxVisibleChanged(int value)
    {
        _maxVisible = Math.Clamp(value, MinVisible, MaxVisible);
        while (CountStacked() > _maxVisible)
        {
            var lowest = FindLowestPriorityActive();
            if (lowest < 0)
                break;

            RemoveActive(lowest);
        }

        FillSlots();
    }

    private void OnOverridesChanged(string serialized)
    {
        _overrides = CMUAnnouncementOverrides.Parse(serialized);
        RefreshActive();
    }

    private void OnStyleChanged(AnnouncementDisplayPreference style)
    {
        _style = style;
        RefreshActive();
    }

    private void OnStyleOverridesChanged(string serialized)
    {
        _styleOverrides = AnnouncementPreferenceOverrides.Parse(serialized);
        RefreshActive();
    }

    /// <summary>
    /// The announcement style for an overlay settings group: its own Accessibility choice, else the overall style.
    /// Stylized and Default play the card as designed, Simplified turns its effects off and Disabled hides it.
    /// </summary>
    public AnnouncementDisplayPreference GetStyle(string groupId)
    {
        return _styleOverrides.TryGetValue(groupId, out var style) ? style : _style;
    }

    private bool IsHidden(CMUAnnouncementDisplay display)
    {
        return ResolveSettings(display).Show == false ||
               GetStyle(GetSettingsKey(display.PresetId, display.Preset)) == AnnouncementDisplayPreference.Disabled;
    }

    private void OnAnnouncementReceived(CMUAnnouncementOverlayMsg msg)
    {
        if (!_prototype.TryIndex(msg.Preset, out var prototype) ||
            !prototype.TryGetComponent(out CMUAnnouncementPresetComponent? preset, _compFactory))
        {
            return;
        }

        var display = new CMUAnnouncementDisplay
        {
            PresetId = msg.Preset,
            Preset = preset,
            Text = msg.Text,
            Title = GetTitle(preset, msg.Title),
            MessageAccent = msg.Accent ?? preset.AccentColor,
            Accent = msg.Accent ?? preset.AccentColor,
            SpeakerName = msg.SpeakerName,
            SpeakerJob = msg.SpeakerJob,
            Speaker = msg.Portrait,
            Order = _nextOrder++,
        };

        if (IsHidden(display))
            return;

        if (display.Preset.ObserverAfterClassic && IsObserver())
        {
            _observerHeld.Add((display, _timing.RealTime + ObserverClassicGrace));
            return;
        }

        Place(display);
    }

    private void Place(CMUAnnouncementDisplay display)
    {
        if (GetArea() == null)
        {
            Enqueue(display);
            return;
        }

        if (display.Preset.Standalone || CountStacked() < _maxVisible)
        {
            Show(display);
            return;
        }

        var replace = FindInterruptible(display.Preset.Priority);
        if (replace >= 0)
        {
            RemoveActive(replace);
            Show(display);
            return;
        }

        Enqueue(display);
    }

    private void Show(CMUAnnouncementDisplay display)
    {
        if (GetArea() is not { } area)
        {
            Enqueue(display);
            return;
        }

        if (IsHidden(display))
            return;

        ApplySettings(display, ResolveSettings(display), area.ScreenScale, IsSimplified(display));

        if (_entities.TryGetEntity(display.Speaker, out var portrait))
            display.Portrait = portrait;

        var view = CreateView(display);
        var active = new ActiveAnnouncement(display, view, area, _timing.RealTime, GetRevealTime(display));
        _active.Add(active);
        area.Add(view, display.Pivot, display.AvoidHud);
        UpdateActive(active, _timing.RealTime);
    }

    public static string? GetTitle(CMUAnnouncementPresetComponent preset, string? title)
    {
        return title ?? (preset.Title is { } titleId ? Loc.GetString(titleId) : null);
    }

    private bool IsSimplified(CMUAnnouncementDisplay display)
    {
        return GetStyle(GetSettingsKey(display.PresetId, display.Preset)) == AnnouncementDisplayPreference.Simplified;
    }

    public static void ApplySettings(CMUAnnouncementDisplay display, CMUAnnouncementOverride settings, float screenScale, bool simplified)
    {
        display.Settings = settings;
        display.Effects = CMUAnnouncementEffects.Resolve(settings, simplified);
        display.Accent = settings.AccentColor ?? display.MessageAccent;
        display.ScreenScale = screenScale;
        display.Scale = (settings.Scale ?? 1) * display.Preset.Scale * screenScale;
        display.Pivot = settings.Pivot ?? GetDefaultPivot(display.Preset.Position);
        display.AvoidHud = settings.Pivot == null;
    }

    public static Control CreateView(CMUAnnouncementDisplay display)
    {
        Control view = display.Preset.Template == CMUAnnouncementTemplate.TitleCard
            ? new CMUAnnouncementTitleCard()
            : new CMUAnnouncementCard();

        ((ICMUAnnouncementView) view).Setup(display);
        return view;
    }

    private void RemoveActive(int index)
    {
        var active = _active[index];
        _active.RemoveAt(index);
        active.Area.Remove(active.View);

        if (active.Display.Preset.ObserverAfterClassic && !ObserverCardActive)
            UIManager.GetUIController<GeneralAnnounceUIController>().CMUOverlayFinished();
    }

    private bool IsObserver()
    {
        return _entities.HasComponent<GhostComponent>(_player.LocalEntity);
    }

    /// <summary>An observer is watching a card the classic portrait card has to wait for.</summary>
    public bool ObserverCardActive
    {
        get
        {
            if (!IsObserver())
                return false;

            foreach (var active in _active)
            {
                if (active.Display.Preset.ObserverAfterClassic)
                    return true;
            }

            return false;
        }
    }

    /// <summary>Shows held observer cards once their grace is up and no classic card is showing or waiting.</summary>
    private void ReleaseObserverHeld(TimeSpan time)
    {
        if (_observerHeld.Count == 0 || UIManager.GetUIController<GeneralAnnounceUIController>().CMUIsBusy)
            return;

        for (var i = 0; i < _observerHeld.Count; i++)
        {
            var (display, notBefore) = _observerHeld[i];
            if (time < notBefore)
                continue;

            _observerHeld.RemoveAt(i);
            Place(display);
            return;
        }
    }

    private CMUAnnouncementOverride ResolveSettings(CMUAnnouncementDisplay display)
    {
        return CMUAnnouncementOverrides.Resolve(_overrides, display.PresetId.Id, GetSettingsKey(display.PresetId, display.Preset));
    }

    private void RefreshActive()
    {
        _queue.RemoveAll(IsHidden);

        for (var i = _active.Count - 1; i >= 0; i--)
        {
            var active = _active[i];
            var display = active.Display;
            if (IsHidden(display))
            {
                RemoveActive(i);
                continue;
            }

            var settings = ResolveSettings(display);
            var simplified = IsSimplified(display);
            var screenScale = active.Area.ScreenScale;
            if (settings == display.Settings &&
                CMUAnnouncementEffects.Resolve(settings, simplified) == display.Effects &&
                MathHelper.CloseTo(screenScale, display.ScreenScale))
            {
                continue;
            }

            ApplySettings(display, settings, screenScale, simplified);
            active.Area.Remove(active.View);
            ((ICMUAnnouncementView) active.View).Setup(display);
            ((ICMUAnnouncementView) active.View).SetBody(active.Shown, active.Fade, UsesCursor(display), active.CursorVisible);
            ((ICMUAnnouncementView) active.View).SetPower(active.Power);
            ((ICMUAnnouncementView) active.View).SetExit(active.Exit);
            active.Area.Add(active.View, display.Pivot, display.AvoidHud);
        }

        FillSlots();
    }

    private void FillSlots()
    {
        if (GetArea() == null)
            return;

        while (_queue.Count > 0)
        {
            var next = FindNextQueued();
            var display = _queue[next];
            if (!display.Preset.Standalone && CountStacked() >= _maxVisible)
                break;

            _queue.RemoveAt(next);
            Show(display);
        }
    }

    private void Enqueue(CMUAnnouncementDisplay display)
    {
        if (_queue.Count >= MaxQueued)
        {
            var lowest = FindLowestQueued();
            if (!IsHigherPriority(display, _queue[lowest]))
                return;

            _queue.RemoveAt(lowest);
        }

        _queue.Add(display);
    }

    private int CountStacked()
    {
        var count = 0;
        foreach (var active in _active)
        {
            if (!active.Display.Preset.Standalone)
                count++;
        }

        return count;
    }

    private int FindInterruptible(int priority)
    {
        for (var i = 0; i < _active.Count; i++)
        {
            var preset = _active[i].Display.Preset;
            if (!preset.Standalone && preset.Interruptible && preset.Priority < priority)
                return i;
        }

        return -1;
    }

    private int FindLowestPriorityActive()
    {
        var index = -1;
        for (var i = 0; i < _active.Count; i++)
        {
            var display = _active[i].Display;
            if (display.Preset.Standalone)
                continue;

            if (index < 0 || !IsHigherPriority(display, _active[index].Display))
                index = i;
        }

        return index;
    }

    private int FindNextQueued()
    {
        var best = 0;
        for (var i = 1; i < _queue.Count; i++)
        {
            if (IsHigherPriority(_queue[i], _queue[best]))
                best = i;
        }

        return best;
    }

    private int FindLowestQueued()
    {
        var worst = 0;
        for (var i = 1; i < _queue.Count; i++)
        {
            if (IsHigherPriority(_queue[worst], _queue[i]))
                worst = i;
        }

        return worst;
    }

    private static bool IsHigherPriority(CMUAnnouncementDisplay a, CMUAnnouncementDisplay b)
    {
        if (a.Preset.Priority != b.Preset.Priority)
            return a.Preset.Priority > b.Preset.Priority;

        return a.Order < b.Order;
    }

    private static TimeSpan GetRevealTime(CMUAnnouncementDisplay display)
    {
        // Without text animation the whole text shows at once.
        return display.Effects.TextAnimation
            ? CMUAnnouncementOverlaySystem.GetRevealTime(display.Preset, display.Text.Length)
            : TimeSpan.Zero;
    }

    private void OnAreaFrameUpdate(FrameEventArgs args)
    {
        var time = _timing.RealTime;
        ReleaseObserverHeld(time);
        var finished = false;
        for (var i = _active.Count - 1; i >= 0; i--)
        {
            if (UpdateActive(_active[i], time))
                continue;

            RemoveActive(i);
            finished = true;
        }

        if (finished)
            FillSlots();
    }

    private bool UpdateActive(ActiveAnnouncement active, TimeSpan time)
    {
        var display = active.Display;
        var preset = display.Preset;
        var elapsed = time - active.Start;
        var effects = display.Effects;
        var decrypt = display.Title != null && display.Settings.ShowTitle != false && effects.TextAnimation
            ? preset.TitleDecrypt
            : TimeSpan.Zero;
        var textElapsed = elapsed - decrypt;
        var hold = CMUAnnouncementOverlaySystem.GetHoldTime(preset, decrypt, active.RevealTime, display.Text.Length);
        var holdEnd = decrypt + active.RevealTime + hold * (display.Settings.ReadTime ?? 1);
        if (elapsed >= holdEnd + preset.FadeOut)
            return false;

        var titleProgress = decrypt > TimeSpan.Zero ? Math.Clamp((float) (elapsed / decrypt), 0, 1) : 1;
        if (titleProgress < 1 || active.TitleProgress < 1)
        {
            active.TitleProgress = titleProgress;
            ((ICMUAnnouncementView) active.View).SetTitleProgress(titleProgress);
        }

        var text = display.Text;
        var fade = 0;
        var alpha = 1f;
        var power = 1f;
        var typing = false;
        if (effects.Flicker && preset.PowerOn > TimeSpan.Zero && elapsed < preset.PowerOn)
            power = (float) (elapsed / preset.PowerOn);

        if (textElapsed < TimeSpan.Zero)
        {
            text = string.Empty;
        }
        else if (textElapsed < active.RevealTime)
        {
            var progress = (float) (textElapsed / active.RevealTime);
            var revealed = (int) (text.Length * progress);
            switch (preset.Animation)
            {
                case TypewriterAnimationConfig:
                    text = text[..revealed];
                    typing = true;
                    break;
                case GlitchAnimationConfig glitch:
                    text = Glitch(text[..revealed], glitch.GlitchChance);
                    typing = true;
                    break;
                case WaveAnimationConfig wave:
                    var head = (int) ((text.Length + wave.FadeChars) * progress);
                    fade = Math.Min(wave.FadeChars, head);
                    text = text[..Math.Clamp(head - wave.FadeChars, 0, text.Length)];
                    break;
                case FadeAnimationConfig:
                    alpha = progress;
                    break;
            }

            if (typing && effects.TypingSound)
                PlayTypingSound(active, revealed);
        }

        var exit = 0f;
        if (elapsed > holdEnd && preset.FadeOut > TimeSpan.Zero)
            exit = Math.Clamp((float) ((elapsed - holdEnd) / preset.FadeOut), 0, 1);

        if (!MathHelper.CloseTo(power, active.Power))
        {
            active.Power = power;
            ((ICMUAnnouncementView) active.View).SetPower(power);
        }

        if (!MathHelper.CloseTo(exit, active.Exit))
        {
            active.Exit = exit;
            ((ICMUAnnouncementView) active.View).SetExit(exit);
        }

        var usesCursor = UsesCursor(display);
        var cursorVisible = usesCursor && elapsed <= holdEnd && (typing || (int) (elapsed.TotalSeconds * 2) % 2 == 0);
        if (text != active.Shown || fade != active.Fade || cursorVisible != active.CursorVisible)
        {
            active.Shown = text;
            active.Fade = fade;
            active.CursorVisible = cursorVisible;
            ((ICMUAnnouncementView) active.View).SetBody(text, fade, usesCursor, cursorVisible);
        }

        var pulse = 0f;
        if (effects.Pulse && (preset.PulseForever || elapsed < preset.PulseDuration))
        {
            pulse = 0.5f - 0.5f * MathF.Cos((float) elapsed.TotalSeconds * preset.PulseSpeed * MathF.Tau);
            if (!preset.PulseForever)
                pulse *= 1f - (float) (elapsed / preset.PulseDuration);

            pulse *= preset.PulseStrength;
        }

        if (!MathHelper.CloseTo(pulse, active.Pulse))
        {
            active.Pulse = pulse;
            ((ICMUAnnouncementView) active.View).SetPulse(pulse);
        }

        active.View.Modulate = Color.White.WithAlpha(Math.Clamp(alpha, 0, 1));
        return true;
    }

    private static bool UsesCursor(CMUAnnouncementDisplay display)
    {
        var preset = display.Preset;
        return display.Effects.TextAnimation &&
               preset.Cursor &&
               preset.Animation is TypewriterAnimationConfig or GlitchAnimationConfig;
    }

    private void PlayTypingSound(ActiveAnnouncement active, int revealed)
    {
        var preset = active.Display.Preset;
        if (preset.TypingSound == null || _audio == null)
            return;

        var step = revealed / Math.Max(1, preset.TypingSoundInterval);
        if (step <= active.SoundStep)
            return;

        active.SoundStep = step;
        _audio.PlayGlobal(preset.TypingSound, Filter.Local(), false);
    }

    private string Glitch(string text, float chance)
    {
        var characters = text.ToCharArray();
        for (var i = 0; i < characters.Length; i++)
        {
            if (!char.IsWhiteSpace(characters[i]) && _random.Prob(chance))
                characters[i] = GlitchCharacters[_random.Next(GlitchCharacters.Length)];
        }

        return new string(characters);
    }

    public static string GetSettingsKey(EntProtoId id, CMUAnnouncementPresetComponent preset)
    {
        return preset.SettingsGroup?.Id ?? id.Id;
    }

    public CMUAnnouncementArea? GetArea()
    {
        var area = _inGameplay ? UIManager.ActiveScreen?.GetOrAddWidget<CMUAnnouncementLayer>().Area : null;
        if (area == _updatingArea)
            return area;

        if (_updatingArea != null)
        {
            _updatingArea.FrameUpdated -= OnAreaFrameUpdate;
            _updatingArea.ScreenScaleChanged -= RefreshActive;
        }

        _updatingArea = area;
        if (area != null)
        {
            // animate from the control, UIController FrameUpdate runs after layout & draws text unwrapped for a frame
            area.FrameUpdated += OnAreaFrameUpdate;
            area.ScreenScaleChanged += RefreshActive;
        }

        MoveActive(area);
        return area;
    }

    private void MoveActive(CMUAnnouncementArea? area)
    {
        for (var i = _active.Count - 1; i >= 0; i--)
        {
            var active = _active[i];
            active.Area.Remove(active.View);
            if (area == null)
            {
                _active.RemoveAt(i);
                Enqueue(active.Display);
                continue;
            }

            active.Area = area;
            area.Add(active.View, active.Display.Pivot, active.Display.AvoidHud);
        }
    }

    private sealed class ActiveAnnouncement(
        CMUAnnouncementDisplay display,
        Control view,
        CMUAnnouncementArea area,
        TimeSpan start,
        TimeSpan revealTime)
    {
        public readonly CMUAnnouncementDisplay Display = display;
        public readonly Control View = view;
        public CMUAnnouncementArea Area = area;
        public readonly TimeSpan Start = start;
        public readonly TimeSpan RevealTime = revealTime;
        public string Shown = string.Empty;
        public int Fade;
        public float Pulse;
        public bool CursorVisible;
        public float Power = 1;
        public float Exit;
        public float TitleProgress = 1;
        public int SoundStep;
    }
}
