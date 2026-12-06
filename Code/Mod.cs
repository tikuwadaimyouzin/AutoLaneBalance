using System;
using System.Linq;
using System.Runtime.CompilerServices;
using Colossal.IO.AssetDatabase;
using Colossal.Logging;
using Game;
using Game.Modding;
using Game.SceneFlow;
namespace AutoLaneBalance;
public sealed class Mod : IMod
{
    internal static readonly ILog Log = LogManager.GetLogger("AutoLaneBalance").SetShowsErrorsInUI(false);
    private Localization.LocalizationRegistration localization;
    internal static Options Settings;
    internal static bool ScanRequested;
    internal static bool CityLoaded;
    internal static readonly VanillaRestoreQueue<Unity.Entities.Entity> VanillaRestore = new();
    internal static bool Verbose => Settings != null && Settings.DetailedLogging;
    public void OnLoad(UpdateSystem updateSystem)
    {
        var traffic = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "Traffic");
        if (traffic == null)
        {
            Log.Error("Traffic (80095) must be enabled. AutoLaneBalance is inactive.");
            return;
        }
        if (traffic.GetName().Version != new System.Version(0, 2, 14, 0))
        {
            Log.Error("This version requires Traffic 0.2.14. Automatic changes are disabled for other versions.");
            return;
        }
        Register(updateSystem);
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void Register(UpdateSystem updateSystem)
    {
        Settings = new Options(this);
        Settings.RegisterInOptionsUI();
        localization = new Localization.LocalizationRegistration(GameManager.instance.localizationManager, Settings);
        AssetDatabase.global.LoadSettings("AutoLaneBalance", Settings, new Options(this));
        updateSystem.UpdateBefore<RoadCommitBeginSystem, Game.Tools.ToolOutputSystem>(SystemUpdatePhase.ToolUpdate);
        updateSystem.UpdateAfter<RoadCommitCaptureSystem, Game.Tools.ToolOutputBarrier>(SystemUpdatePhase.ToolUpdate);
        updateSystem.UpdateBefore<BalanceSystem, Game.Common.ModificationSystem>(SystemUpdatePhase.MainLoop);
        updateSystem.UpdateAfter<RoadChangeCollectorSystem, Game.Common.ModificationSystem>(SystemUpdatePhase.MainLoop);
        updateSystem.UpdateBefore<ResetOverlayRefreshSystem, Traffic.Systems.LaneConnections.GenerateConnectorsSystem>(SystemUpdatePhase.Modification5);
        Log.Info($"Loaded AutoLaneBalance {typeof(Mod).Assembly.GetName().Version}. Enabled={Settings.Enabled}, detailedLogging={Settings.DetailedLogging}. Existing manual connections are protected.");
    }
    public void OnDispose() { CityLoaded = false; VanillaRestore.Reset(); localization?.Dispose(); localization = null; Settings?.UnregisterInOptionsUI(); Settings = null; Log.Info("Disposed; generated connections remain Traffic data."); }
}
