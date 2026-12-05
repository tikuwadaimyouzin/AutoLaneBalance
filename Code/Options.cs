using System.Collections.Generic;
using Colossal;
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
    public override void SetDefaults() { Enabled = true; }
    internal sealed class Locale : IDictionarySource
    {
        private readonly Options settings;
        internal Locale(Options value) { settings = value; }
        public IEnumerable<KeyValuePair<string, string>> ReadEntries(IList<IDictionaryEntryError> errors, Dictionary<string, int> counts) => new Dictionary<string, string>
        {
            { settings.GetSettingsLocaleID(), "Auto lane balance" },
            { settings.GetOptionTabLocaleID("Main"), "設定 / Settings" },
            { settings.GetOptionGroupLocaleID("Automatic"), "一方通行の車線接続 / One-way connections" },
            { settings.GetOptionLabelLocaleID(nameof(Enabled)), "自動分散を有効化 / Enable automatic balancing" },
            { settings.GetOptionDescLocaleID(nameof(Enabled)), "通常の一方通行交差点のみ。既存のTraffic接続は変更しません。 / Only plain one-way intersections without custom connections are changed." },
            { settings.GetOptionLabelLocaleID(nameof(ScanExisting)), "既存交差点を再走査 / Scan existing intersections" },
            { settings.GetOptionDescLocaleID(nameof(ScanExisting)), "有効化中のみ実行。Logs/AutoLaneBalance.logに結果を記録します。 / Requires enabled; results are in the mod log." }
        };
        public void Unload() { }
    }
}
