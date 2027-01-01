using BepInEx;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;

namespace EoUser.MetaVibora;

[BepInPlugin(PluginGuid, PluginName, PluginVersion)]
public sealed class MetaViboraPlugin : BasePlugin
{
    public const string PluginGuid = "com.eouser.metavibora";
    public const string PluginName = "MetaVibora";
    public const string PluginVersion = "0.2.0";

    private Harmony _harmony;

    public override void Load()
    {
        try
        {
            _harmony = new Harmony(PluginGuid);
            MetaViboraPatches.Install(_harmony, Log);

            Log.LogInfo($"{PluginName} {PluginVersion} loaded.");
            Log.LogInfo("Mode: FreePlay only. Local Viper remains Viper and keeps its native dissolve-on-kill behavior.");
            Log.LogInfo("A separate native ShapeshifterRole helper is initialized for the local Viper to provide the additional Metamorfar button.");
            Log.LogInfo("This build is experimental; the helper button and transformation still require an in-game test.");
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
