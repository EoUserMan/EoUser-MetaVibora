using System.Reflection;
using System.IO;
using BepInEx.Logging;
using HarmonyLib;

namespace EoUser.MetaVibora;

internal static class MetaViboraRuntime
{
    private const BindingFlags AnyInstance =
        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private const BindingFlags AnyStatic =
        BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    private enum ActiveRoleKind { None, Viper, Shapeshifter }

    private static ManualLogSource _log;
    private static object _activeRole;
    private static ActiveRoleKind _activeRoleKind;
    private static object _originalSecondaryAbility;
    private static object _secondarySettings;
    private static object _secondarySprite;
    private static object _secondaryTexture;

    // The Shapeshifter role definition is borrowed only as the game's existing
    // ability engine. No new RoleBehaviour component is created or assigned.
    private static object _borrowedShapeshifterRole;
    private static object _borrowedShapeshifterOriginalPlayer;
    private static object _viperRoleDefinition;

    private static int? _expectedViperVictimId;
    private static int _expectedViperKillTicks;

    public static void Install(Harmony harmony, ManualLogSource log)
    {
        _log = log;

        PatchInitialization(harmony, "ViperRole");
        PatchInitialization(harmony, "ShapeshifterRole");
        PatchSecondaryButtonClick(harmony);
        PatchBorrowedShapeshifterTick(harmony);
        PatchShapeshifterKillAnimation(harmony);

        _log.LogInfo("MetaVibora: native secondary-button bridge installed for FreePlay.");
    }

    private static void PatchInitialization(Harmony harmony, string roleName)
    {
        Type roleType = RuntimeAccess.FindType(roleName);
        MethodInfo initialize = RuntimeAccess.FindRoleMethod(roleType, "Initialize", 1);
        if (initialize == null)
        {
            _log.LogError($"MetaVibora: {roleName}.Initialize was not found.");
            return;
        }

        MethodInfo postfix = typeof(MetaViboraRuntime).GetMethod(
            nameof(RoleInitializePostfix), AnyStatic);

        harmony.Patch(initialize, postfix: new HarmonyMethod(postfix));
        _log.LogInfo($"MetaVibora: initialization hook installed for {roleName}.");
    }

    private static void PatchSecondaryButtonClick(Harmony harmony)
    {
        Type buttonType = RuntimeAccess.FindType("SecondaryAbilityButton");
        MethodInfo click = RuntimeAccess.FindRoleMethod(buttonType, "DoClick", 0);
        if (click == null)
        {
            _log.LogError("MetaVibora: SecondaryAbilityButton.DoClick was not found.");
            return;
        }

        MethodInfo prefix = typeof(MetaViboraRuntime).GetMethod(
            nameof(SecondaryButtonDoClickPrefix), AnyStatic);

        harmony.Patch(click, prefix: new HarmonyMethod(prefix));
    }

    private static void PatchBorrowedShapeshifterTick(Harmony harmony)
    {
        Type hudType = RuntimeAccess.FindType("HudManager");
        MethodInfo tick = RuntimeAccess.FindRoleMethod(hudType, "FixedUpdate", 0);
        if (tick == null)
            tick = RuntimeAccess.FindRoleMethod(hudType, "Update", 0);

        if (tick == null)
        {
            _log.LogWarning("MetaVibora: no HUD update method was found; the borrowed Metamorph timer may not advance.");
            return;
        }

        MethodInfo postfix = typeof(MetaViboraRuntime).GetMethod(
            nameof(HudTickPostfix), AnyStatic);

        harmony.Patch(tick, postfix: new HarmonyMethod(postfix));
    }

    private static void PatchShapeshifterKillAnimation(Harmony harmony)
    {
        Type shapeshifterType = RuntimeAccess.FindType("ShapeshifterRole");
        MethodInfo killSetup = RuntimeAccess.FindRoleMethod(
            shapeshifterType, "KillAnimSpecialSetup", 3);

        if (killSetup == null)
        {
            _log.LogWarning("MetaVibora: Shapeshifter kill-animation hook was not found; Viper dissolve cannot be bridged.");
            return;
        }

        MethodInfo prefix = typeof(MetaViboraRuntime).GetMethod(
            nameof(ShapeshifterKillAnimPrefix), AnyStatic);

        harmony.Patch(killSetup, prefix: new HarmonyMethod(prefix));
    }

    private static void RoleInitializePostfix(object __instance, object[] __args)
    {
        try
        {
            if (!RuntimeAccess.IsFreePlay() || __instance == null)
                return;

            string roleName = __instance.GetType().Name;
            ActiveRoleKind kind = roleName switch
            {
                "ViperRole" => ActiveRoleKind.Viper,
                "ShapeshifterRole" => ActiveRoleKind.Shapeshifter,
                _ => ActiveRoleKind.None
            };

            if (kind == ActiveRoleKind.None)
                return;

            object player = __args?.FirstOrDefault(RuntimeAccess.IsLocalPlayer)
                ?? RuntimeAccess.ReadMember(__instance, "Player");

            if (!RuntimeAccess.IsLocalPlayer(player))
                return;

            ConfigureRole(__instance, kind);
        }
        catch (Exception ex)
        {
            _log.LogError($"MetaVibora: role button setup failed: {ex}");
        }
    }

    private static void ConfigureRole(object role, ActiveRoleKind kind)
    {
        if (role == null)
            return;

        if (SameObject(_activeRole, role) && _activeRoleKind == kind)
        {
            RefreshSecondaryButton(role);
            return;
        }

        RestoreActiveRole();

        _activeRole = role;
        _activeRoleKind = kind;
        _originalSecondaryAbility = RuntimeAccess.ReadMember(role, "SecondaryAbility");

        string oppositeRoleName = kind == ActiveRoleKind.Viper
            ? "ShapeshifterRole"
            : "ViperRole";
        string oppositeEnumName = kind == ActiveRoleKind.Viper
            ? "Shapeshifter"
            : "Viper";

        object roleDefinition = FindRoleDefinition(oppositeRoleName, oppositeEnumName);
        object originalSettings = RuntimeAccess.ReadMember(roleDefinition, "Ability");

        if (originalSettings == null)
        {
            _log.LogWarning($"MetaVibora: original {oppositeEnumName} ability settings were not found.");
            RestoreActiveRole();
            return;
        }

        _secondarySettings = InstantiateUnityObject(originalSettings);
        if (_secondarySettings == null)
        {
            _log.LogWarning($"MetaVibora: could not copy {oppositeEnumName} ability settings.");
            RestoreActiveRole();
            return;
        }

        string iconResource = kind == ActiveRoleKind.Viper
            ? "Assets.MetamorphIcon.png.b64"
            : "Assets.ViperIcon.png.b64";

        _secondarySprite = LoadSpriteResource(iconResource, out _secondaryTexture);
        if (_secondarySprite != null)
        {
            WriteMember(_secondarySettings, "Image", _secondarySprite);
            WriteMember(_secondarySettings, "SecondImage", _secondarySprite);
        }

        if (!WriteMember(role, "SecondaryAbility", _secondarySettings))
        {
            _log.LogWarning("MetaVibora: could not assign the secondary ability settings.");
            RestoreActiveRole();
            return;
        }

        InitializeOrRefreshButton(
            role,
            "secondaryButtonManager",
            "SecondaryAbilityButton",
            "InitializeSecondaryAbilityButton",
            _secondarySettings);

        _log.LogInfo(kind == ActiveRoleKind.Viper
            ? "MetaVibora: Viper received a native secondary button configured with the original Metamorph settings."
            : "MetaVibora: Shapeshifter received a native secondary button configured with the original Viper settings.");
    }

    private static object FindRoleDefinition(string roleTypeName, string enumName)
    {
        Type roleTypes = RuntimeAccess.FindType("RoleTypes");
        Type wantedType = RuntimeAccess.FindType(roleTypeName);
        if (roleTypes == null || wantedType == null)
            return null;

        try
        {
            object roleId = Enum.Parse(roleTypes, enumName, true);
            return RuntimeAccess.FindRoleInstance(roleTypeName, roleId);
        }
        catch (Exception ex)
        {
            _log.LogWarning($"MetaVibora: could not find {roleTypeName}: {ex.GetBaseException().Message}");
            return null;
        }
    }

    private static void InitializeOrRefreshButton(
        object role,
        string managerMember,
        string hudButtonMember,
        string initializeMethod,
        object settings)
    {
        object button = RuntimeAccess.ReadMember(role, managerMember);

        if (button == null)
        {
            InvokeBest(role, initializeMethod);
            button = RuntimeAccess.ReadMember(role, managerMember);
        }

        if (button == null)
        {
            object hud = RuntimeAccess.ReadStaticMember(
                RuntimeAccess.FindType("HudManager"), "Instance");
            button = RuntimeAccess.ReadMember(hud, hudButtonMember);
        }

        if (button == null || settings == null)
            return;

        InvokeBest(button, "SetFromSettings", settings);
        InvokeBest(button, "SetEnabled");
    }

    private static void RefreshSecondaryButton(object role)
    {
        InitializeOrRefreshButton(
            role,
            "secondaryButtonManager",
            "SecondaryAbilityButton",
            "InitializeSecondaryAbilityButton",
            _secondarySettings);
    }

    private static bool SecondaryButtonDoClickPrefix(object __instance)
    {
        if (_activeRole == null || !RuntimeAccess.IsFreePlay() ||
            !IsOurSecondaryButton(__instance))
            return true;

        try
        {
            if (_activeRoleKind == ActiveRoleKind.Viper)
            {
                UseOriginalMetamorphAbility();
                return false;
            }

            if (_activeRoleKind == ActiveRoleKind.Shapeshifter)
            {
                UseOriginalViperKill();
                return false;
            }
        }
        catch (Exception ex)
        {
            _log.LogError($"MetaVibora: secondary ability failed: {ex}");
            return false;
        }

        return true;
    }

    private static bool IsOurSecondaryButton(object button)
    {
        object roleButton = RuntimeAccess.ReadMember(_activeRole, "secondaryButtonManager");
        if (SameObject(button, roleButton))
            return true;

        object hud = RuntimeAccess.ReadStaticMember(
            RuntimeAccess.FindType("HudManager"), "Instance");
        object hudButton = RuntimeAccess.ReadMember(hud, "SecondaryAbilityButton");
        return SameObject(button, hudButton);
    }

    private static void UseOriginalMetamorphAbility()
    {
        object player = RuntimeAccess.GetLocalPlayer();
        object role = FindRoleDefinition("ShapeshifterRole", "Shapeshifter");

        if (player == null || role == null)
        {
            _log.LogWarning("MetaVibora: Metamorph ability engine or local player was unavailable.");
            return;
        }

        if (!SameObject(_borrowedShapeshifterRole, role))
        {
            RestoreBorrowedShapeshifter();
            _borrowedShapeshifterRole = role;
            _borrowedShapeshifterOriginalPlayer = RuntimeAccess.ReadMember(role, "Player");
        }

        if (!WriteMember(role, "Player", player))
        {
            _log.LogError("MetaVibora: could not bind the original Metamorph ability to the local player.");
            return;
        }

        MethodInfo useAbility = RuntimeAccess.FindRoleMethod(
            role.GetType(), "UseAbility", 0);

        if (useAbility == null)
        {
            _log.LogError("MetaVibora: ShapeshifterRole.UseAbility was not found.");
            return;
        }

        try
        {
            useAbility.Invoke(role, null);
            _log.LogInfo("MetaVibora: forwarded the secondary click to the original ShapeshifterRole.UseAbility.");
        }
        catch (Exception ex)
        {
            _log.LogError($"MetaVibora: original Metamorph ability invocation failed: {ex.GetBaseException()}");
        }
    }

    private static void UseOriginalViperKill()
    {
        object target = InvokeBest(_activeRole, "FindClosestTarget");
        if (ReferenceEquals(target, InvokeFailure.Value) || target == null)
        {
            _log.LogInfo("MetaVibora: Viper secondary click ignored because there is no valid nearby target.");
            return;
        }

        object targetIdValue = RuntimeAccess.ReadMember(target, "PlayerId");
        if (targetIdValue == null)
        {
            _log.LogWarning("MetaVibora: could not read the selected kill target ID.");
            return;
        }

        int targetId = Convert.ToInt32(targetIdValue);
        object hud = RuntimeAccess.ReadStaticMember(
            RuntimeAccess.FindType("HudManager"), "Instance");
        object killButton = RuntimeAccess.ReadMember(hud, "KillButton");

        if (killButton == null)
        {
            _log.LogError("MetaVibora: HudManager.KillButton was not found.");
            return;
        }

        _expectedViperVictimId = targetId;
        _expectedViperKillTicks = 250;

        object result = InvokeBest(killButton, "DoClick");
        if (ReferenceEquals(result, InvokeFailure.Value))
        {
            _expectedViperVictimId = null;
            _expectedViperKillTicks = 0;
            _log.LogWarning("MetaVibora: native KillButton.DoClick could not be invoked.");
            return;
        }

        _log.LogInfo($"MetaVibora: requested a native kill on target {targetId}; Viper animation setup is armed for that victim.");
    }

    private static void ShapeshifterKillAnimPrefix(object[] __args)
    {
        if (_activeRoleKind != ActiveRoleKind.Shapeshifter ||
            !_expectedViperVictimId.HasValue ||
            __args == null || __args.Length < 3)
            return;

        object body = __args[0];
        object killer = __args[1];
        object victim = __args[2];
        object victimIdValue = RuntimeAccess.ReadMember(victim, "PlayerId");

        if (victimIdValue == null ||
            Convert.ToInt32(victimIdValue) != _expectedViperVictimId.Value)
            return;

        try
        {
            object viperRole = FindRoleDefinition("ViperRole", "Viper");
            MethodInfo setup = RuntimeAccess.FindRoleMethod(
                viperRole?.GetType(), "KillAnimSpecialSetup", 3);

            if (setup == null || viperRole == null)
            {
                _log.LogWarning("MetaVibora: original ViperRole.KillAnimSpecialSetup was unavailable.");
                return;
            }

            object player = RuntimeAccess.GetLocalPlayer();
            object previousPlayer = RuntimeAccess.ReadMember(viperRole, "Player");
            WriteMember(viperRole, "Player", player);

            setup.Invoke(viperRole, new[] { body, killer, victim });

            WriteMember(viperRole, "Player", previousPlayer);
            _log.LogInfo("MetaVibora: forwarded the kill-animation setup to the original ViperRole method.");
        }
        catch (Exception ex)
        {
            _log.LogError($"MetaVibora: Viper special kill setup failed: {ex.GetBaseException()}");
        }
        finally
        {
            _expectedViperVictimId = null;
            _expectedViperKillTicks = 0;
        }
    }

    private static void HudTickPostfix()
    {
        if (_expectedViperKillTicks > 0)
        {
            _expectedViperKillTicks--;
            if (_expectedViperKillTicks == 0)
                _expectedViperVictimId = null;
        }

        if (_activeRoleKind != ActiveRoleKind.Viper ||
            _borrowedShapeshifterRole == null ||
            !RuntimeAccess.IsFreePlay())
            return;

        try
        {
            object player = RuntimeAccess.GetLocalPlayer();
            if (player != null)
                WriteMember(_borrowedShapeshifterRole, "Player", player);

            InvokeBest(_borrowedShapeshifterRole, "FixedUpdate");
        }
        catch (Exception ex)
        {
            _log.LogWarning($"MetaVibora: borrowed Metamorph update failed: {ex.GetBaseException().Message}");
        }
    }

    private static object LoadSpriteResource(string resourceSuffix, out object texture)
    {
        texture = null;

        try
        {
            Assembly assembly = typeof(MetaViboraRuntime).Assembly;
            string resourceName = assembly.GetManifestResourceNames()
                .FirstOrDefault(n => n.EndsWith(resourceSuffix, StringComparison.OrdinalIgnoreCase));

            if (resourceName == null)
            {
                _log.LogWarning($"MetaVibora: embedded image resource not found: {resourceSuffix}");
                return null;
            }

            using Stream stream = assembly.GetManifestResourceStream(resourceName);
            if (stream == null)
                return null;

            using StreamReader reader = new StreamReader(stream);
            byte[] imageBytes = Convert.FromBase64String(reader.ReadToEnd().Trim());

            Type textureType = RuntimeAccess.FindType("Texture2D");
            Type rectType = RuntimeAccess.FindType("Rect");
            Type vector2Type = RuntimeAccess.FindType("Vector2");
            Type spriteType = RuntimeAccess.FindType("Sprite");

            if (textureType == null || rectType == null ||
                vector2Type == null || spriteType == null)
                throw new InvalidOperationException("Unity Texture2D, Rect, Vector2 or Sprite type was not found.");

            texture = Activator.CreateInstance(textureType, new object[] { 2, 2 });
            if (texture == null || !LoadTextureBytes(texture, imageBytes))
                throw new InvalidOperationException("Unity could not decode the embedded PNG.");

            object loadedTexture = texture;
            int width = Convert.ToInt32(RuntimeAccess.ReadMember(loadedTexture, "width"));
            int height = Convert.ToInt32(RuntimeAccess.ReadMember(loadedTexture, "height"));

            object rect = Activator.CreateInstance(
                rectType, new object[] { 0f, 0f, (float)width, (float)height });
            object pivot = Activator.CreateInstance(
                vector2Type, new object[] { 0.5f, 0.5f });

            MethodInfo create = spriteType.GetMethods(AnyStatic)
                .Where(m => m.Name == "Create")
                .Where(m =>
                {
                    ParameterInfo[] p = m.GetParameters();
                    return p.Length >= 3 &&
                        p[0].ParameterType.IsInstanceOfType(loadedTexture) &&
                        p[1].ParameterType.IsInstanceOfType(rect) &&
                        p[2].ParameterType.IsInstanceOfType(pivot);
                })
                .OrderBy(m => m.GetParameters().Length)
                .FirstOrDefault();

            if (create == null)
                throw new MissingMethodException("Sprite.Create(Texture2D, Rect, Vector2, ...) was not found.");

            ParameterInfo[] parameters = create.GetParameters();
            object[] args = new object[parameters.Length];
            args[0] = loadedTexture;
            args[1] = rect;
            args[2] = pivot;

            for (int i = 3; i < parameters.Length; i++)
            {
                if (parameters[i].HasDefaultValue &&
                    parameters[i].DefaultValue != DBNull.Value &&
                    parameters[i].DefaultValue != Type.Missing)
                    args[i] = parameters[i].DefaultValue;
                else if (parameters[i].ParameterType.IsValueType)
                    args[i] = Activator.CreateInstance(parameters[i].ParameterType);
                else
                    args[i] = null;
            }

            return create.Invoke(null, args);
        }
        catch (Exception ex)
        {
            _log.LogWarning($"MetaVibora: image load failed for {resourceSuffix}: {ex.GetBaseException().Message}");
            DestroyUnityObject(texture);
            texture = null;
            return null;
        }
    }

    private static bool LoadTextureBytes(object texture, byte[] bytes)
    {
        Type textureType = texture.GetType();

        foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            Type[] types;
            try { types = assembly.GetTypes(); }
            catch (ReflectionTypeLoadException ex) { types = ex.Types.Where(t => t != null).ToArray(); }
            catch { continue; }

            foreach (Type type in types)
            {
                MethodInfo[] methods;
                try { methods = type.GetMethods(AnyStatic | BindingFlags.DeclaredOnly); }
                catch { continue; }

                foreach (MethodInfo method in methods)
                {
                    if (method.Name != "LoadImage")
                        continue;

                    ParameterInfo[] p = method.GetParameters();
                    if (p.Length < 2 || p.Length > 3 ||
                        !p[0].ParameterType.IsAssignableFrom(textureType) ||
                        p[1].ParameterType != typeof(byte[]))
                        continue;

                    object[] args = p.Length == 2
                        ? new object[] { texture, bytes }
                        : new object[] { texture, bytes, true };

                    try
                    {
                        object result = method.Invoke(null, args);
                        return result == null || Convert.ToBoolean(result);
                    }
                    catch
                    {
                        // Try another ImageConversion.LoadImage wrapper.
                    }
                }
            }
        }

        return false;
    }

    private static object InstantiateUnityObject(object original)
    {
        if (original == null)
            return null;

        try
        {
            Type unityObject = RuntimeAccess.FindType("UnityEngine.Object");
            MethodInfo instantiate = unityObject?.GetMethods(AnyStatic)
                .Where(m => m.Name == "Instantiate" && !m.IsGenericMethod)
                .FirstOrDefault(m =>
                {
                    ParameterInfo[] p = m.GetParameters();
                    return p.Length == 1 && p[0].ParameterType.IsInstanceOfType(original);
                });

            return instantiate?.Invoke(null, new[] { original });
        }
        catch (Exception ex)
        {
            _log.LogWarning($"MetaVibora: settings copy failed: {ex.GetBaseException().Message}");
            return null;
        }
    }

    private static void RestoreBorrowedShapeshifter()
    {
        if (_borrowedShapeshifterRole != null)
            WriteMember(_borrowedShapeshifterRole, "Player", _borrowedShapeshifterOriginalPlayer);

        _borrowedShapeshifterRole = null;
        _borrowedShapeshifterOriginalPlayer = null;
    }

    private static void RestoreActiveRole()
    {
        RestoreBorrowedShapeshifter();
        _expectedViperVictimId = null;
        _expectedViperKillTicks = 0;

        if (_activeRole != null)
        {
            WriteMember(_activeRole, "SecondaryAbility", _originalSecondaryAbility);

            InitializeOrRefreshButton(
                _activeRole,
                "secondaryButtonManager",
                "SecondaryAbilityButton",
                "InitializeSecondaryAbilityButton",
                _originalSecondaryAbility);
        }

        _activeRole = null;
        _activeRoleKind = ActiveRoleKind.None;
        _originalSecondaryAbility = null;

        DestroyUnityObject(_secondarySettings);
        DestroyUnityObject(_secondarySprite);
        DestroyUnityObject(_secondaryTexture);

        _secondarySettings = null;
        _secondarySprite = null;
        _secondaryTexture = null;
    }

    private static bool SameObject(object left, object right)
    {
        if (ReferenceEquals(left, right))
            return true;
        if (left == null || right == null)
            return false;

        try { return left.Equals(right); }
        catch { return false; }
    }

    private static bool WriteMember(object instance, string name, object value)
    {
        if (instance == null || string.IsNullOrEmpty(name))
            return false;

        for (Type type = instance.GetType(); type != null; type = type.BaseType)
        {
            try
            {
                FieldInfo field = type.GetField(name, AnyInstance | BindingFlags.DeclaredOnly);
                if (field != null)
                {
                    field.SetValue(instance, value);
                    return true;
                }

                PropertyInfo property = type.GetProperty(name, AnyInstance | BindingFlags.DeclaredOnly);
                if (property?.CanWrite == true)
                {
                    property.SetValue(instance, value);
                    return true;
                }
            }
            catch
            {
                // Continue through the inheritance chain.
            }
        }

        return false;
    }

    private enum InvokeFailure { Value }

    private static object InvokeBest(object instance, string methodName, params object[] args)
    {
        if (instance == null)
            return InvokeFailure.Value;

        for (Type type = instance.GetType(); type != null; type = type.BaseType)
        {
            foreach (MethodInfo method in type.GetMethods(AnyInstance | BindingFlags.DeclaredOnly))
            {
                if (method.Name != methodName)
                    continue;

                ParameterInfo[] parameters = method.GetParameters();
                if (parameters.Length != (args?.Length ?? 0))
                    continue;

                bool compatible = true;
                for (int i = 0; i < parameters.Length; i++)
                {
                    if (args[i] == null)
                    {
                        if (parameters[i].ParameterType.IsValueType)
                            compatible = false;
                    }
                    else if (!parameters[i].ParameterType.IsInstanceOfType(args[i]) &&
                        !(parameters[i].ParameterType.IsEnum && args[i].GetType().IsEnum))
                    {
                        compatible = false;
                    }
                }

                if (!compatible)
                    continue;

                try { return method.Invoke(instance, args); }
                catch (Exception ex)
                {
                    _log?.LogWarning($"MetaVibora: {type.Name}.{methodName} failed: {ex.GetBaseException().Message}");
                    return InvokeFailure.Value;
                }
            }
        }

        return InvokeFailure.Value;
    }

    private static void DestroyUnityObject(object value)
    {
        if (value == null)
            return;

        try
        {
            Type unityObject = RuntimeAccess.FindType("UnityEngine.Object");
            MethodInfo destroy = unityObject?.GetMethods(AnyStatic)
                .Where(m => m.Name == "Destroy" && !m.IsGenericMethod)
                .FirstOrDefault(m =>
                {
                    ParameterInfo[] p = m.GetParameters();
                    return p.Length == 1 && p[0].ParameterType.IsInstanceOfType(value);
                });

            destroy?.Invoke(null, new[] { value });
        }
        catch (Exception ex)
        {
            _log?.LogWarning($"MetaVibora: Unity cleanup warning: {ex.GetBaseException().Message}");
        }
    }

    public static void Unload()
    {
        RestoreActiveRole();
        _log?.LogInfo("MetaVibora: native secondary-button bridge unloaded.");
    }
}
