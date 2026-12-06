using System.Collections.Generic;
using Colossal.IO.AssetDatabase;
using Game.Modding;
using Game.Settings;
namespace AutoLaneBalance;
[FileLocation("AutoLaneBalance")]
public sealed class Options : ModSetting
{
    public Options(IMod mod) : base(mod) { SetDefaults(); }
    [SettingsUISection("Main", "Automatic")] public bool Enabled { get; set; }
    [SettingsUISection("Main", "Automatic"), SettingsUIButton] public bool ScanExisting { set { Mod.ScanRequested = true; } }
    [SettingsUISection("Main", "Automatic")] public bool DetailedLogging { get; set; }
    public override void SetDefaults() { Enabled = true; DetailedLogging = false; }
    // Resource keys map to game-generated IDs; UI text belongs in Locales/*.json.
    internal IReadOnlyDictionary<string, string> GetLocalizationKeys() => new Dictionary<string, string>
    {
        { "settings.title", GetSettingsLocaleID() },
        { "settings.tab", GetOptionTabLocaleID("Main") },
        { "settings.group", GetOptionGroupLocaleID("Automatic") },
        { "enabled.label", GetOptionLabelLocaleID(nameof(Enabled)) },
        { "enabled.description", GetOptionDescLocaleID(nameof(Enabled)) },
        { "detailedLogging.label", GetOptionLabelLocaleID(nameof(DetailedLogging)) },
        { "detailedLogging.description", GetOptionDescLocaleID(nameof(DetailedLogging)) },
        { "scanExisting.label", GetOptionLabelLocaleID(nameof(ScanExisting)) },
        { "scanExisting.description", GetOptionDescLocaleID(nameof(ScanExisting)) }
    };
}
