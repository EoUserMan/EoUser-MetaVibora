using System.Collections;
using System.Reflection;

namespace EoUser.MetaVibora;

internal static class RuntimeAccess
{
    private const BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private const BindingFlags AnyStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    public static Type FindType(string simpleOrFullName)
    {
        if (string.IsNullOrWhiteSpace(simpleOrFullName))
            return null;

        foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            try
            {
                Type exact = assembly.GetType(simpleOrFullName, throwOnError: false, ignoreCase: false);
                if (exact != null)
                    return exact;

                foreach (Type type in GetLoadableTypes(assembly))
                {
                    if (string.Equals(type.Name, simpleOrFullName, StringComparison.Ordinal) ||
                        string.Equals(type.FullName, simpleOrFullName, StringComparison.Ordinal))
                        return type;
                }
            }
            catch
            {
                // An unrelated assembly may contain types that cannot be reflected.
            }
        }

        return null;
    }

    private static IEnumerable<Type> GetLoadableTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            return ex.Types.Where(t => t != null);
        }
        catch
        {
            return Array.Empty<Type>();
        }
    }

    public static object ReadMember(object instance, string name)
    {
        if (instance == null || string.IsNullOrEmpty(name))
            return null;

        for (Type type = instance.GetType(); type != null; type = type.BaseType)
        {
            try
            {
                PropertyInfo property = type.GetProperty(name, AnyInstance | BindingFlags.DeclaredOnly);
                if (property != null)
                    return property.GetValue(instance);

                FieldInfo field = type.GetField(name, AnyInstance | BindingFlags.DeclaredOnly);
                if (field != null)
                    return field.GetValue(instance);
            }
            catch
            {
                // Continue walking the inheritance chain if a reflected member is unavailable.
            }
        }

        return null;
    }

    public static object ReadStaticMember(Type type, string name)
    {
        if (type == null || string.IsNullOrEmpty(name))
            return null;

        for (Type current = type; current != null; current = current.BaseType)
        {
            try
            {
                PropertyInfo property = current.GetProperty(name, AnyStatic | BindingFlags.DeclaredOnly);
                if (property != null)
                    return property.GetValue(null);

                FieldInfo field = current.GetField(name, AnyStatic | BindingFlags.DeclaredOnly);
                if (field != null)
                    return field.GetValue(null);
            }
            catch
            {
                // Continue walking the inheritance chain.
            }
        }

        return null;
    }

    public static MethodInfo FindMethodInHierarchy(Type type, string name, int parameterCount)
    {
        for (Type current = type; current != null; current = current.BaseType)
        {
            MethodInfo method = current.GetMethods(AnyInstance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                .FirstOrDefault(m => m.Name == name && m.GetParameters().Length == parameterCount);

            if (method != null)
                return method;
        }

        return null;
    }

    public static object GetLocalPlayer()
    {
        Type playerType = FindType("PlayerControl");
        return ReadStaticMember(playerType, "LocalPlayer");
    }

    public static bool IsLocalPlayer(object candidate)
    {
        if (candidate == null)
            return false;

        object local = GetLocalPlayer();
        if (local == null)
            return false;

        if (ReferenceEquals(candidate, local) || candidate.Equals(local))
            return true;

        object candidateId = ReadMember(candidate, "PlayerId");
        object localId = ReadMember(local, "PlayerId");
        return candidateId != null && localId != null && candidateId.Equals(localId);
    }

    public static bool IsFreePlay()
    {
        Type clientType = FindType("AmongUsClient");
        object client = ReadStaticMember(clientType, "Instance");
        object mode = ReadMember(client, "NetworkMode");

        // Do not guess if the game build exposes a different mode property.
        return string.Equals(mode?.ToString(), "FreePlay", StringComparison.OrdinalIgnoreCase);
    }

    public static MethodInfo FindRoleMethod(Type roleType, string methodName, int parameterCount)
        => FindMethodInHierarchy(roleType, methodName, parameterCount);

    public static object FindRoleInstance(string roleTypeName, object roleEnumValue = null)
    {
        Type wantedType = FindType(roleTypeName);
        if (wantedType == null)
            return null;

        // First try RoleManager APIs. The enum is taken from the method signature,
        // so no game assembly reference or hard-coded enum type is needed.
        Type managerType = FindType("RoleManager");
        object manager = ReadStaticMember(managerType, "Instance");
        if (manager != null)
        {
            foreach (MethodInfo method in manager.GetType().GetMethods(AnyInstance))
            {
                if (!method.Name.Contains("GetRole", StringComparison.OrdinalIgnoreCase))
                    continue;

                ParameterInfo[] parameters = method.GetParameters();
                if (parameters.Length != 1 || !parameters[0].ParameterType.IsEnum)
                    continue;

                try
                {
                    object enumValue = roleEnumValue;
                    if (enumValue == null || enumValue.GetType() != parameters[0].ParameterType)
                        enumValue = Enum.Parse(parameters[0].ParameterType, "Viper", ignoreCase: true);

                    object result = method.Invoke(manager, new[] { enumValue });
                    if (result != null && wantedType.IsInstanceOfType(result))
                        return result;
                }
                catch
                {
                    // Try the next compatible lookup method.
                }
            }
        }

        // Fallback: role definitions are commonly retained as Unity assets.
        Type resourcesType = FindType("UnityEngine.Resources");
        MethodInfo findAll = resourcesType?.GetMethods(AnyStatic)
            .FirstOrDefault(m => m.Name == "FindObjectsOfTypeAll" &&
                                 m.GetParameters().Length == 1 &&
                                 m.GetParameters()[0].ParameterType == typeof(Type));

        if (findAll == null)
            return null;

        try
        {
            if (findAll.Invoke(null, new object[] { wantedType }) is IEnumerable results)
            {
                foreach (object result in results)
                {
                    if (result != null && wantedType.IsInstanceOfType(result))
                        return result;
                }
            }
        }
        catch
        {
            // The game may not have loaded the role asset yet.
        }

        return null;
    }
}