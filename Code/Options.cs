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
    [SettingsUISection("Main", "Automatic")] public bool DetailedLogging { get; set; }
    public override void SetDefaults() { Enabled = true; DetailedLogging = false; }
    internal sealed class Locale : IDictionarySource
    {
        private readonly Options settings;
        internal Locale(Options value) { settings = value; }
        public IEnumerable<KeyValuePair<string, string>> ReadEntries(IList<IDictionaryEntryError> errors, Dictionary<string, int> counts) => new Dictionary<string, string>
        {
            { settings.GetSettingsLocaleID(), "Auto lane balance" },
            { settings.GetOptionTabLocaleID("Main"), "設定 / Settings" },
            { settings.GetOptionGroupLocaleID("Automatic"), "交差点の車線接続 / Junction connections" },
            { settings.GetOptionLabelLocaleID(nameof(Enabled)), "自動分散を有効化 / Enable automatic balancing" },
            { settings.GetOptionDescLocaleID(nameof(Enabled)), "一方通行・双方向道路とその混在交差点に適用します。既存の手動接続は保護します。 / Balance one-way, two-way and mixed intersections. Existing manual connections are protected." },
            { settings.GetOptionLabelLocaleID(nameof(DetailedLogging)), "詳細ログ / Detailed logging" },
            { settings.GetOptionDescLocaleID(nameof(DetailedLogging)), "問題調査用に方向別の配分や選択した道路を記録します。 / Record per-direction allocations and selected roads for diagnosis." },
            { settings.GetOptionLabelLocaleID(nameof(ScanExisting)), "既存交差点を再走査 / Scan existing intersections" },
            { settings.GetOptionDescLocaleID(nameof(ScanExisting)), "有効化中のみ実行。Logs/AutoLaneBalance.logに結果を記録します。 / Requires enabled; results are in the mod log." }
        };
        public void Unload() { }
    }
}
