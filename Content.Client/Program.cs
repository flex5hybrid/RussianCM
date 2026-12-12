using Robust.Client;
using Robust.Shared;

namespace Content.Client
{
    internal static class Program
    {
        [STAThread]
        public static void Main(string[] args)
        {
#if RUCM_STANDALONE_VOICE // CMU14: register the locally installed voice backend.
            Content.Shared._RuCM.VoiceChat.VoiceAudioBackend.Current = new Content.RuCM.VoiceAudio.NativeVoiceAudio();
#endif
            ContentStart.StartLibrary(args, new GameControllerOptions
            {
                MountOptions = new MountOptions(
                    dirMounts: new List<string> { "../../Content.CMU/Resources", "../../Content.RUMC/Resources" },
                    zipMounts: new List<string>()),
            });
        }
    }
}
