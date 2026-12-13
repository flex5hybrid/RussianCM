using Robust.Shared.Configuration;

namespace Content.Shared._RuCM.VoiceChat;

[CVarDefs]
public static class VoiceChatConfig
{
    public static readonly CVarDef<bool> Enabled =
        CVarDef.Create("rucm.voice_enabled", true, CVar.SERVER | CVar.REPLICATED);

    public static readonly CVarDef<bool> EqualizerEnabled =
        CVarDef.Create("rucm.voice_equalizer_enabled", true, CVar.SERVER | CVar.REPLICATED);

    public static readonly CVarDef<bool> Transcribe =
        CVarDef.Create("rucm.voice_transcribe", false, CVar.SERVER | CVar.REPLICATED);

    public static readonly CVarDef<int> TranscriptionPort =
        CVarDef.Create("rucm.voice_transcription_port", 18248, CVar.SERVERONLY);

    // Public HTTPS base URL, optionally ending in /voice. The gateway only listens on loopback.
    public static readonly CVarDef<string> BrowserOrigin =
        CVarDef.Create("rucm.voice_browser_origin", "", CVar.SERVER | CVar.REPLICATED);

    public static readonly CVarDef<int> BrowserPort =
        CVarDef.Create("rucm.voice_browser_port", 18247, CVar.SERVERONLY);

    public static readonly CVarDef<bool> Ooc =
        CVarDef.Create("rucm.voice_ooc", false, CVar.SERVER | CVar.REPLICATED);

    public static readonly CVarDef<bool> RequireMicrophone =
        CVarDef.Create("rucm.voice_require_microphone", false, CVar.SERVER | CVar.REPLICATED);

    public static readonly CVarDef<string> Device =
        CVarDef.Create("rucm.voice_device", "", CVar.CLIENTONLY | CVar.ARCHIVE);

    public static readonly CVarDef<string> Presets =
        CVarDef.Create("rucm.voice_presets", "", CVar.CLIENTONLY | CVar.ARCHIVE);

    public static readonly CVarDef<float> Volume =
        CVarDef.Create("rucm.voice_volume", 0.85f, CVar.CLIENTONLY | CVar.ARCHIVE);

    public static readonly CVarDef<float> InputGain =
        CVarDef.Create("rucm.voice_input_gain", 6f, CVar.CLIENTONLY | CVar.ARCHIVE);

    public static readonly CVarDef<bool> AutomaticGain =
        CVarDef.Create("rucm.voice_agc", true, CVar.CLIENTONLY | CVar.ARCHIVE);

    public static readonly CVarDef<bool> NoiseSuppression =
        CVarDef.Create("rucm.voice_noise_suppression", false, CVar.CLIENTONLY | CVar.ARCHIVE);

    public static readonly CVarDef<string> HudPosition =
        CVarDef.Create("rucm.voice_hud_position", "Right", CVar.CLIENTONLY | CVar.ARCHIVE);

    public static readonly CVarDef<bool> Sidetone =
        CVarDef.Create("rucm.voice_sidetone", false, CVar.CLIENTONLY | CVar.ARCHIVE);

    public static readonly CVarDef<bool> CompactHud =
        CVarDef.Create("rucm.voice_hud_compact", false, CVar.CLIENTONLY | CVar.ARCHIVE);
}
