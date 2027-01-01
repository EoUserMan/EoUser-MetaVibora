using BepInEx.Logging;
using HarmonyLib;

namespace EoUser.MetaVibora;

internal static class MetaViboraPatches
{
    public static void Install(Harmony harmony, ManualLogSource log)
        => MetaViboraRuntime.Install(harmony, log);

    public static void Unload()
        => MetaViboraRuntime.Unload();
}
