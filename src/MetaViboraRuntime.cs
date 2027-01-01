using System.Reflection;
using System.IO;
using BepInEx.Logging;

namespace EoUser.MetaVibora;

internal static class MetaViboraRuntime
{
    private const BindingFlags AnyInstance =
        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private const BindingFlags AnyStatic =
        BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    private static ManualLogSource _log;
    private static object _activeRole;
    private static object _originalAbility;
    private static object _originalSecondaryAbility;
    private static object _viperSettings;
    private static object _metamorphSettings;
    private static object _viperTexture;
    private static object _metamorphTexture;
    private static object _viperSprite;
    private static object _metamorphSprite;

    public static void Install(HarmonyLib.Harmony harmony, ManualLogSource log)
    {
        _log = log;

        Type viperType = RuntimeAccess.FindType("ViperRole");
        MethodInfo initialize = RuntimeAccess.FindRoleMethod(viperType, "Initialize", 1);

        if (initialize == null)
        {
            _log.LogError("MetaVibora: ViperRole.Initialize was not found.");
            return;
        }

        MethodInfo postfix = typeof(MetaViboraRuntime).GetMethod(
            nameof(ViperInitializePostfix), AnyStatic);

        harmony.Patch(initialize, postfix: new HarmonyLib.HarmonyMethod(postfix));
        _log.LogInfo("MetaVibora: Viper initialization hook installed. Stage 1 only adds the Metamorph button.");
    }

    private static void ViperInitializePostfix(object __instance, object[] __args)
    {
        try
        {
            if (!RuntimeAccess.IsFreePlay())
                return;

            object player = __args?.FirstOrDefault(RuntimeAccess.IsLocalPlayer)
                ?? RuntimeAccess.ReadMember(__instance, "Player");

            if (!RuntimeAccess.IsLocalPlayer(player))
                return;

            ConfigureViperButtons(__instance);
        }
        catch (Exception ex)
        {
            _log.LogError($"MetaVibora: Viper button setup failed: {ex}");
        }
    }

    private static void ConfigureViperButtons(object role)
    {
        if (role == null)
            return;

        if (SameObject(_activeRole, role))
        {
            RefreshButtons(role);
            return;
        }

        RestoreActiveRole();

        _activeRole = role;
        _originalAbility = RuntimeAccess.ReadMember(role, "Ability");
        _originalSecondaryAbility = RuntimeAccess.ReadMember(role, "SecondaryAbility");

        Type roleTypes = RuntimeAccess.FindType("RoleTypes");
        Type shapeshifterType = RuntimeAccess.FindType("ShapeshifterRole");
        if (roleTypes == null || shapeshifterType == null)
        {
            _log.LogWarning("MetaVibora: game role types were not available; no custom button was added.");
            return;
        }

        object shapeshifterId;
        try
        {
            shapeshifterId = Enum.Parse(roleTypes, "Shapeshifter", true);
        }
        catch (Exception ex)
        {
            _log.LogWarning($"MetaVibora: could not resolve Shapeshifter role ID: {ex.Message}");
            return;
        }

        object shapeshifterPrefab = RuntimeAccess.FindRoleInstance(
            "ShapeshifterRole", shapeshifterId);
        object shapeshifterSettings = RuntimeAccess.ReadMember(
            shapeshifterPrefab, "Ability");

        if (shapeshifterSettings == null)
        {
            _log.LogWarning("MetaVibora: original Metamorph ability settings were not found.");
            return;
        }

        _metamorphSettings = InstantiateUnityObject(shapeshifterSettings);
        if (_metamorphSettings == null)
        {
            _log.LogWarning("MetaVibora: could not copy the original Metamorph button settings.");
            return;
        }

        _metamorphSprite = LoadSpriteResource(
            "Assets.MetamorphIcon.png.b64", out _metamorphTexture);

        if (_metamorphSprite != null)
        {
            WriteMember(_metamorphSettings, "Image", _metamorphSprite);
            WriteMember(_metamorphSettings, "SecondImage", _metamorphSprite);
        }
        else
        {
            _log.LogWarning("MetaVibora: custom Metamorph image could not be loaded; the game's original icon will be used.");
        }

        // Preserve the Viper's own ability settings and only replace its display icon.
        object originalViperSettings = _originalAbility;
        if (originalViperSettings != null)
        {
            _viperSettings = InstantiateUnityObject(originalViperSettings);
            _viperSprite = LoadSpriteResource(
                "Assets.ViperIcon.png.b64", out _viperTexture);

            if (_viperSettings != null && _viperSprite != null)
            {
                WriteMember(_viperSettings, "Image", _viperSprite);
                WriteMember(_viperSettings, "SecondImage", _viperSprite);
                WriteMember(role, "Ability", _viperSettings);
            }
            else
            {
                _log.LogWarning("MetaVibora: Viper icon was not replaced; the original Viper button settings remain in use.");
            }
        }

        if (!WriteMember(role, "SecondaryAbility", _metamorphSettings))
        {
            _log.LogWarning("MetaVibora: could not assign the Metamorph settings to RoleBehaviour.SecondaryAbility.");
            RestoreActiveRole();
            return;
        }

        InitializeOrRefreshButton(
            role,
            "buttonManager",
            "AbilityButton",
            "InitializeAbilityButton",
            RuntimeAccess.ReadMember(role, "Ability") ?? _originalAbility);

        InitializeOrRefreshButton(
            role,
            "secondaryButtonManager",
            "SecondaryAbilityButton",
            "InitializeSecondaryAbilityButton",
            _metamorphSettings);

        _log.LogInfo("MetaVibora: local Viper kept its original ability and received a second native button with the supplied Metamorph icon. The new button action is intentionally not implemented yet.");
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

    private static void RefreshButtons(object role)
    {
        if (role == null)
            return;

        InitializeOrRefreshButton(
            role, "buttonManager", "AbilityButton",
            "InitializeAbilityButton",
            RuntimeAccess.ReadMember(role, "Ability"));

        InitializeOrRefreshButton(
            role, "secondaryButtonManager", "SecondaryAbilityButton",
            "InitializeSecondaryAbilityButton",
            _metamorphSettings);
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
                {
                    args[i] = parameters[i].DefaultValue;
                }
                else if (parameters[i].ParameterType.IsValueType)
                {
                    args[i] = Activator.CreateInstance(parameters[i].ParameterType);
                }
                else
                {
                    args[i] = null;
                }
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
                        // Another ImageConversion.LoadImage wrapper may be available.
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
            if (unityObject == null)
                return null;

            MethodInfo instantiate = unityObject.GetMethods(AnyStatic)
                .Where(m => m.Name == "Instantiate" && !m.IsGenericMethod)
                .FirstOrDefault(m =>
                {
                    ParameterInfo[] p = m.GetParameters();
                    return p.Length == 1 &&
                        p[0].ParameterType.IsInstanceOfType(original);
                });

            return instantiate?.Invoke(null, new[] { original });
        }
        catch (Exception ex)
        {
            _log.LogWarning($"MetaVibora: settings copy failed: {ex.GetBaseException().Message}");
            return null;
        }
    }

    private static void RestoreActiveRole()
    {
        if (_activeRole == null)
            return;

        WriteMember(_activeRole, "Ability", _originalAbility);
        WriteMember(_activeRole, "SecondaryAbility", _originalSecondaryAbility);

        InitializeOrRefreshButton(
            _activeRole, "buttonManager", "AbilityButton",
            "InitializeAbilityButton", _originalAbility);

        InitializeOrRefreshButton(
            _activeRole, "secondaryButtonManager", "SecondaryAbilityButton",
            "InitializeSecondaryAbilityButton", _originalSecondaryAbility);

        _activeRole = null;
        _originalAbility = null;
        _originalSecondaryAbility = null;
        DestroyUnityObject(_viperSettings);
        DestroyUnityObject(_metamorphSettings);
        DestroyUnityObject(_viperSprite);
        DestroyUnityObject(_metamorphSprite);
        DestroyUnityObject(_viperTexture);
        DestroyUnityObject(_metamorphTexture);
        _viperSettings = null;
        _metamorphSettings = null;
        _viperSprite = null;
        _metamorphSprite = null;
        _viperTexture = null;
        _metamorphTexture = null;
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

    private enum InvokeFailure
    {
        Value
    }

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

        _log?.LogInfo("MetaVibora: stage 1 button setup unloaded.");
    }
}
