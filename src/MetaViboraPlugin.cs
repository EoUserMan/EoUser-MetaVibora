using BepInEx;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;

namespace EoUser.MetaVibora;

[BepInPlugin(PluginGuid, PluginName, PluginVersion)]
public sealed class MetaViboraPlugin : BasePlugin
{
    public const string PluginGuid = "com.eouser.metavibora";
    public const string PluginName = "MetaVibora";
    public const string PluginVersion = "0.5.0";

    private Harmony _harmony;

    public override void Load()
    {
        try
        {
            _harmony = new Harmony(PluginGuid);
            MetaViboraPatches.Install(_harmony, Log);

            Log.LogInfo($"{PluginName} {PluginVersion} loaded.");
            Log.LogInfo("In FreePlay, Viper receives a Metamorph secondary button and Shapeshifter receives a Viper secondary button.");
            Log.LogInfo("Secondary clicks are routed through the original game ability/kill entry points; in-game behavior still requires verification.");
        }
        catch (Exception ex)
        {
            Log.LogError($"MetaVibora failed to initialize: {ex}");
            throw;
        }
    }

    public override bool Unload()
    {
        try
        {
            MetaViboraPatches.Unload();
            _harmony?.UnpatchSelf();
            _harmony = null;
            Log.LogInfo("MetaVibora unloaded.");
            return true;
        }
        catch (Exception ex)
        {
            Log.LogError($"MetaVibora unload failed: {ex}");
            return false;
        }
    }
}
