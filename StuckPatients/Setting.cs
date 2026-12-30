using System.Collections.Generic;
using Colossal;
using Colossal.IO.AssetDatabase;
using Game.Modding;
using Game.Settings;

namespace StuckPatients
{
    [FileLocation("ModsSettings/" + nameof(StuckPatients) + "/" + nameof(StuckPatients))]
    [SettingsUIGroupOrder(kScanGroup, kFixGroup, kAutoGroup)]
    [SettingsUIShowGroupName(kScanGroup, kFixGroup, kAutoGroup)]
    public class Setting : ModSetting
    {
        public const string kSection = "Main";
        public const string kScanGroup = "Scan";
        public const string kFixGroup = "Fix";
        public const string kAutoGroup = "Auto";

        public Setting(IMod mod) : base(mod) { }

        // Greys out every fix control when the game version isn't the one this build was tested on.
        public bool FixesDisabled() => !Mod.VersionSupported;

        [SettingsUIButton]
        [SettingsUISection(kSection, kScanGroup)]
        public bool Scan { set { StuckPatientSystem.Request(StuckPatientSystem.StuckAction.Scan); } }

        [SettingsUISection(kSection, kScanGroup)]
        public string LastResult => StuckPatientSystem.LastSummary;

        [SettingsUIButton]
        [SettingsUIConfirmation]
        [SettingsUISection(kSection, kFixGroup)]
        [SettingsUIDisableByCondition(typeof(Setting), nameof(FixesDisabled))]
        public bool RemoveDead { set { StuckPatientSystem.Request(StuckPatientSystem.StuckAction.RemoveDead); } }

        [SettingsUIButton]
        [SettingsUIConfirmation]
        [SettingsUISection(kSection, kFixGroup)]
        [SettingsUIDisableByCondition(typeof(Setting), nameof(FixesDisabled))]
        public bool ReleaseLiving { set { StuckPatientSystem.Request(StuckPatientSystem.StuckAction.ReleaseLiving); } }

        [SettingsUISection(kSection, kAutoGroup)]
        [SettingsUIDisableByCondition(typeof(Setting), nameof(FixesDisabled))]
        public bool AutoRemoveDead { get; set; } = true;

        [SettingsUISection(kSection, kAutoGroup)]
        [SettingsUIDisableByCondition(typeof(Setting), nameof(FixesDisabled))]
        public bool PreventStuck { get; set; } = true;

        public override void SetDefaults()
        {
            AutoRemoveDead = true;
            PreventStuck = true;
        }
    }

    public class LocaleEN : IDictionarySource
    {
        private readonly Setting m_Setting;
        public LocaleEN(Setting setting) { m_Setting = setting; }

        public IEnumerable<KeyValuePair<string, string>> ReadEntries(IList<IDictionaryEntryError> errors, Dictionary<string, int> indexCounts)
        {
            return new Dictionary<string, string>
            {
                { m_Setting.GetSettingsLocaleID(), "Stuck Patients Fix" },
                { m_Setting.GetOptionTabLocaleID(Setting.kSection), "Main" },

                { m_Setting.GetOptionGroupLocaleID(Setting.kScanGroup), "Diagnose" },
                { m_Setting.GetOptionGroupLocaleID(Setting.kFixGroup), "Fix now" },
                { m_Setting.GetOptionGroupLocaleID(Setting.kAutoGroup), "Automatic" },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.Scan)), "Scan hospitals" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.Scan)),
                    "Finds dead cims the hospital will never process and healthy cims stuck with purpose InHospital. Full details go to the StuckPatients log. Runs when the game is unpaused." },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.LastResult)), "Last result" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.LastResult)), "Summary of the last scan or fix. Reopen options to refresh." },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.RemoveDead)), "Remove dead cims stuck in hospitals" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.RemoveDead)),
                    "Deletes dead cims inside a hospital that are missing from its patient list, the same way the hospital deletes the dead patients it does process. Frees their homes." },
                { m_Setting.GetOptionWarningLocaleID(nameof(Setting.RemoveDead)), "Delete all dead cims stuck in hospitals? Save a backup first." },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.ReleaseLiving)), "Release stuck healthy cims" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.ReleaseLiving)),
                    "Clears the leftover InHospital purpose from healthy cims the hospital already dropped, so they walk out and resume normal life. Sick cims are never touched." },
                { m_Setting.GetOptionWarningLocaleID(nameof(Setting.ReleaseLiving)), "Release all stuck healthy cims? Save a backup first." },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.AutoRemoveDead)), "Auto-remove stuck dead" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.AutoRemoveDead)), "Every ~3 in-game hours, removes dead cims the hospital will never process." },

                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.PreventStuck)), "Prevent stuck patients" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.PreventStuck)),
                    "Continuously releases healthy cims left as InHospital after the hospital drops them. This stops new cims from getting stuck, and so stops new stuck dead from piling up." },
            };
        }

        public void Unload() { }
    }
}
