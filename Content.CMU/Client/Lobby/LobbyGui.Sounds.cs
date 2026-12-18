using Content.Shared.CCVar;
using Robust.Client.Audio;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Sources;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Client.Lobby.UI;

public sealed partial class LobbyGui
{
    private enum OsTone
    {
        Power, Bios, Key, Open, Close, Minimize, Restore, Confirm, Deny, Notice, Vote, Point, Deploy,
    }

    private const string SoundBank = "/Audio/CMU14/Terminal/";
    private IAudioSource? _hum;
    private TimeSpan _nextTone;
    private bool _bootPlaying;
    private float _powerAge;
    private bool _audioBound;

    private float DeskGain => !_terminal || !_cfg.GetCVar(CCVars.CMULobbyKeyTones)
        ? 0
        : Math.Clamp(_cfg.GetCVar(CCVars.CMULobbyToneVolume), 0, 1) *
          Math.Clamp(_cfg.GetCVar(CCVars.InterfaceVolume), 0, 1);

    private void PlayOsTone(OsTone tone)
    {
        if ((!_audioBound || !IsInsideTree) && tone != OsTone.Deploy)
            return;
        var gain = DeskGain;
        if (gain <= 0)
            return;
        var now = IoCManager.Resolve<IGameTiming>().RealTime;
        if (now < _nextTone && tone is not (OsTone.Deploy or OsTone.Deny or OsTone.Vote))
            return;
        _nextTone = now + TimeSpan.FromSeconds(tone is OsTone.Key or OsTone.Point ? 0.055 : 0.13);
        var file = SoundBank + tone.ToString().ToLowerInvariant() + ".ogg";
        IoCManager.Resolve<IEntityManager>().System<AudioSystem>().PlayGlobal(
            new ResolvedPathSpecifier(file), Filter.Local(), false,
            AudioParams.Default.WithVolume(-7 + 20 * MathF.Log10(gain)));
    }

    private void RefreshHum()
    {
        var gain = DeskGain;
        if (!_audioBound || !IsInsideTree || gain <= 0 || !_cfg.GetCVar(CCVars.CMULobbyHum))
        {
            _hum?.Dispose();
            _hum = null;
            return;
        }
        if (_hum != null)
        {
            _hum.Gain = gain * 0.13f;
            return;
        }
        if (!IoCManager.Resolve<IResourceCache>().TryGetResource<AudioResource>(SoundBank + "hum.ogg", out var sound)
            || IoCManager.Resolve<IAudioManager>().CreateAudioSource(sound) is not { } source)
            return;
        _hum = source;
        source.Global = true;
        source.Looping = true;
        source.Gain = gain * 0.13f;
        source.StartPlaying();
    }

    private void GainChanged(float _) => RefreshHum();

    private void SoundChanged(bool _)
    {
        UpdateSoundKey();
        RefreshHum();
    }

    private void BindDeskSound(bool bind)
    {
        _audioBound = bind;
        _nextTone = default;
        _bootPlaying = false;
        if (bind)
        {
            _cfg.OnValueChanged(CCVars.CMULobbyToneVolume, GainChanged);
            _cfg.OnValueChanged(CCVars.InterfaceVolume, GainChanged);
            _cfg.OnValueChanged(CCVars.CMULobbyKeyTones, SoundChanged);
            _cfg.OnValueChanged(CCVars.CMULobbyHum, SoundChanged);
        }
        else
        {
            _cfg.UnsubValueChanged(CCVars.CMULobbyToneVolume, GainChanged);
            _cfg.UnsubValueChanged(CCVars.InterfaceVolume, GainChanged);
            _cfg.UnsubValueChanged(CCVars.CMULobbyKeyTones, SoundChanged);
            _cfg.UnsubValueChanged(CCVars.CMULobbyHum, SoundChanged);
        }
        RefreshHum();
    }

    private void BootAudio(float elapsed)
    {
        if (!_bootPlaying && DesktopBoot.Active)
        {
            _powerAge = 0;
            PlayOsTone(OsTone.Power);
        }
        _bootPlaying = DesktopBoot.Active;
        if (!_bootPlaying || _powerAge >= 0.46f)
            return;
        _powerAge += elapsed;
        if (_powerAge >= 0.46f)
            PlayOsTone(OsTone.Bios);
    }

    private void AddToneControls(BoxContainer body, Slider music)
    {
        var volume = new Slider
        {
            MinValue = 0, MaxValue = 1, Value = _cfg.GetCVar(CCVars.CMULobbyToneVolume), MinHeight = 24,
            BackgroundStyleBoxOverride = music.BackgroundStyleBoxOverride,
            GrabberStyleBoxOverride = music.GrabberStyleBoxOverride,
            FillStyleBoxOverride = music.FillStyleBoxOverride,
            ForegroundStyleBoxOverride = music.ForegroundStyleBoxOverride,
        };
        var name = new Label { StyleClasses = { "CrtHeadingSmall" } };
        void Refresh() => name.Text = Loc.GetString("cmu-os-tone-volume", ("level", (int)MathF.Round(volume.Value * 100)));
        volume.OnValueChanged += args =>
        {
            _cfg.SetCVar(CCVars.CMULobbyToneVolume, args.Value);
            Refresh();
        };
        Refresh();
        body.AddChild(name);
        body.AddChild(volume);
        var hum = new Button
        {
            Text = Loc.GetString("cmu-os-hum"), Pressed = _cfg.GetCVar(CCVars.CMULobbyHum),
            ToggleMode = true, StyleClasses = { "CrtCommandCell" }, MinHeight = 31,
        };
        hum.OnToggled += args => _cfg.SetCVar(CCVars.CMULobbyHum, args.Pressed);
        body.AddChild(hum);
    }
}
