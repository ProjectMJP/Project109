using System;
using System.Collections;
using System.Reflection;

/// <summary>
/// Predefined Assembly-CSharp에 위치한 런타임 타입들을 PlayMode 테스트 어셈블리에서 안전하게 조회·호출하는 경량 리플렉션 브릿지입니다.
/// </summary>
internal static class PlayModeRuntimeBridge
{
    private static Assembly _runtimeAssembly;

    public static Assembly RuntimeAssembly
    {
        get
        {
            if (_runtimeAssembly != null) return _runtimeAssembly;

            Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < assemblies.Length; i++)
            {
                if (string.Equals(assemblies[i].GetName().Name, "Assembly-CSharp", StringComparison.Ordinal))
                {
                    _runtimeAssembly = assemblies[i];
                    return _runtimeAssembly;
                }
            }

            return null;
        }
    }

    public static Type GetTypeOrThrow(string fullTypeName)
    {
        Assembly asm = RuntimeAssembly;
        if (asm == null)
        {
            throw new InvalidOperationException("Assembly-CSharp 어셈블리를 찾을 수 없습니다.");
        }

        Type t = asm.GetType(fullTypeName);
        if (t == null)
        {
            throw new InvalidOperationException($"Assembly-CSharp에서 타입 '{fullTypeName}'을 찾을 수 없습니다.");
        }

        return t;
    }

    public static object GetStaticMember(string typeName, string memberName)
    {
        Type t = GetTypeOrThrow(typeName);
        const BindingFlags flags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        PropertyInfo prop = t.GetProperty(memberName, flags);
        if (prop != null) return prop.GetValue(null);

        FieldInfo field = t.GetField(memberName, flags);
        if (field != null) return field.GetValue(null);

        throw new MissingMemberException(typeName, memberName);
    }

    public static void SetStaticMember(string typeName, string memberName, object value)
    {
        Type t = GetTypeOrThrow(typeName);
        const BindingFlags flags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        PropertyInfo prop = t.GetProperty(memberName, flags);
        if (prop != null && prop.CanWrite)
        {
            prop.SetValue(null, value);
            return;
        }

        FieldInfo field = t.GetField(memberName, flags) ?? t.GetField($"<{memberName}>k__BackingField", flags);
        if (field != null)
        {
            field.SetValue(null, value);
            return;
        }

        throw new MissingMemberException(typeName, memberName);
    }

    public static object GetMember(object instance, string memberName)
    {
        if (instance == null) return null;
        Type t = instance.GetType();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        PropertyInfo prop = t.GetProperty(memberName, flags);
        if (prop != null) return prop.GetValue(instance);

        FieldInfo field = t.GetField(memberName, flags);
        if (field != null) return field.GetValue(instance);

        throw new MissingMemberException(t.FullName, memberName);
    }

    public static void SetMember(object instance, string memberName, object value)
    {
        if (instance == null) throw new ArgumentNullException(nameof(instance));
        Type t = instance.GetType();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        PropertyInfo prop = t.GetProperty(memberName, flags);
        if (prop != null && prop.CanWrite)
        {
            prop.SetValue(instance, value);
            return;
        }

        FieldInfo field = t.GetField(memberName, flags) ?? t.GetField($"<{memberName}>k__BackingField", flags);
        if (field != null)
        {
            field.SetValue(instance, value);
            return;
        }

        throw new MissingMemberException(t.FullName, memberName);
    }

    public static object InvokeStatic(string typeName, string methodName, params object[] args)
    {
        Type t = GetTypeOrThrow(typeName);
        MethodInfo method = FindMatchingMethod(t, methodName, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, args);
        if (method == null)
        {
            throw new MissingMethodException(typeName, methodName);
        }
        return method.Invoke(null, PadOptionalArgs(method, args));
    }

    public static object Invoke(object instance, string methodName, params object[] args)
    {
        if (instance == null) throw new ArgumentNullException(nameof(instance));
        Type t = instance.GetType();
        MethodInfo method = FindMatchingMethod(t, methodName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, args);
        if (method == null)
        {
            throw new MissingMethodException(t.FullName, methodName);
        }
        return method.Invoke(instance, PadOptionalArgs(method, args));
    }

    public static bool IsUnityAlive(object obj)
    {
        if (obj == null) return false;
        if (obj is UnityEngine.Object unityObj)
        {
            return unityObj != null;
        }
        return true;
    }

    public static int GetCollectionCount(object collection)
    {
        if (collection == null) return 0;
        if (collection is ICollection col) return col.Count;
        PropertyInfo prop = collection.GetType().GetProperty("Count");
        return prop != null ? Convert.ToInt32(prop.GetValue(collection)) : 0;
    }

    private static MethodInfo FindMatchingMethod(Type type, string methodName, BindingFlags flags, object[] args)
    {
        int argCount = args != null ? args.Length : 0;
        MethodInfo[] methods = type.GetMethods(flags);
        MethodInfo fallback = null;

        for (int i = 0; i < methods.Length; i++)
        {
            MethodInfo m = methods[i];
            if (!string.Equals(m.Name, methodName, StringComparison.Ordinal)) continue;
            if (m.IsGenericMethodDefinition) continue;

            ParameterInfo[] parameters = m.GetParameters();
            if (argCount > parameters.Length) continue;

            bool match = true;
            for (int p = 0; p < parameters.Length; p++)
            {
                if (p < argCount)
                {
                    if (args[p] != null && !parameters[p].ParameterType.IsAssignableFrom(args[p].GetType()))
                    {
                        match = false;
                        break;
                    }
                }
                else if (!parameters[p].HasDefaultValue)
                {
                    match = false;
                    break;
                }
            }

            if (match)
            {
                if (parameters.Length == argCount) return m;
                if (fallback == null) fallback = m;
            }
        }

        return fallback;
    }

    private static object[] PadOptionalArgs(MethodInfo method, object[] args)
    {
        ParameterInfo[] parameters = method.GetParameters();
        int argCount = args != null ? args.Length : 0;
        if (parameters.Length == argCount) return args;

        object[] padded = new object[parameters.Length];
        for (int i = 0; i < argCount; i++)
        {
            padded[i] = args[i];
        }
        for (int i = argCount; i < parameters.Length; i++)
        {
            padded[i] = parameters[i].DefaultValue;
        }
        return padded;
    }
}
