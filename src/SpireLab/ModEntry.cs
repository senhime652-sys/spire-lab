using HarmonyLib;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Modding;
using SpireLab.Adapters;

namespace SpireLab;

[ModInitializer(nameof(Initialize))]
public static class ModEntry
{
    private const string HarmonyId = "SpireLab";
    internal static Harmony Harmony { get; } = new(HarmonyId);
    internal static string Version => typeof(ModEntry).Assembly.GetName().Version!.ToString(3);
    internal static bool IsolationInstalled { get; private set; }

    public static void Initialize()
    {
        Harmony.PatchAll(typeof(ModEntry).Assembly);
        IsolationInstalled = true;
        Log.Info($"[SpireLab] {Version}: sandbox isolation patches installed.");

        CthunReflectionAdapter.InitializeAndSelfCheck();
        ModManager.OnModDetected += mod =>
        {
            if (mod.state == ModLoadState.Loaded && mod.manifest?.id == "CthunMod")
            {
                CthunReflectionAdapter.InitializeAndSelfCheck();
            }
        };
    }
}
