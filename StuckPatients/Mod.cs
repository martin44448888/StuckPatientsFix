using Colossal.IO.AssetDatabase;
using Colossal.Logging;
using Game;
using Game.Modding;
using Game.SceneFlow;

namespace StuckPatients
{
    public class Mod : IMod
    {
        public static ILog log = LogManager.GetLogger($"{nameof(StuckPatients)}.{nameof(Mod)}").SetShowsErrorsInUI(false);
        public static Setting Settings;

        // Fixes only run on the game version this build was tested on. After a game patch,
        // re-test (Paradox may have fixed the bug), update this list, and publish a new version.
        // Several versions can be listed, e.g. the current release and the current beta.
        public static readonly string[] kSupportedGameVersions = { "1.6.2f1", "1.6.3f1", "1.6.4f1", "1.7.0f1" };
        public static string RunningGameVersion { get; private set; } = "?";
        public static bool VersionSupported { get; private set; }

        public void OnLoad(UpdateSystem updateSystem)
        {
            log.Info(nameof(OnLoad));

            RunningGameVersion = Game.Version.current.shortVersion;
            VersionSupported = System.Array.IndexOf(kSupportedGameVersions, RunningGameVersion) >= 0;
            if (VersionSupported)
                log.Info($"Game version {RunningGameVersion} supported; fixes enabled.");
            else
                log.Warn($"Built for game version {string.Join(" / ", kSupportedGameVersions)}, running on {RunningGameVersion}. " +
                         "Fixes and prevention are disabled; Scan still works.");

            Settings = new Setting(this);
            Settings.RegisterInOptionsUI();
            GameManager.instance.localizationManager.AddSource("en-US", new LocaleEN(Settings));
            AssetDatabase.global.LoadSettings(nameof(StuckPatients), Settings, new Setting(this));

            updateSystem.UpdateAt<StuckPatientSystem>(SystemUpdatePhase.GameSimulation);
        }

        public void OnDispose()
        {
            log.Info(nameof(OnDispose));
            Settings?.UnregisterInOptionsUI();
            Settings = null;
        }
    }
}
