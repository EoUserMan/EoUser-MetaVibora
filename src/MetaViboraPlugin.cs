using BepInEx;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;

namespace EoUser.MetaVibora;

[BepInPlugin(PluginGuid, PluginName, PluginVersion)]
public sealed class MetaViboraPlugin : BasePlugin
{
    public const string PluginGuid = "com.eouser.metavibora";
    public const string PluginName = "MetaVibora";
    public const string PluginVersion = "0.3.1";

    private Harmony _harmony;

    public override void Load()
    {
        try
        {
            _harmony = new Harmony(PluginGuid);
            MetaViboraPatches.Install(_harmony, Log);

            Log.LogInfo($"{PluginName} {PluginVersion} loaded.");
            Log.LogInfo("Mode: FreePlay only; the assigned role is never replaced.");
            Log.LogInfo("Viper gets the original Shapeshifter ability as a native secondary button.");
            Log.LogInfo("Shapeshifter gets the copied Viper kill/dissolve ability as a native secondary button.");
            Log.LogInfo("No duplicate RoleBehaviour component is created. Runtime behavior still requires an in-game test.");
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
