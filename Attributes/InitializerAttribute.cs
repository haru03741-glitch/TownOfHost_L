using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace TownOfHostL.Attributes;

[AttributeUsage(AttributeTargets.Method)]
public abstract class InitializerAttributeBase : Attribute
{
    private static bool scanned;

    internal abstract void Bind(MethodInfo method);

    internal static void ScanOnce()
    {
        if (scanned) return;
        Scan(TownOfHostL.Modules.Packs.AllTypes);
        scanned = true;
    }

    internal static void Add(IEnumerable<Type> types)
    {
        if (!scanned) return;
        foreach (var (attribute, method) in Scan(types))
        {
            if (attribute is not PluginModuleInitializerAttribute) continue;
            try { method.Invoke(null, null); }
            catch (Exception ex) { Logger.Exception(ex.InnerException ?? ex, $"Initializer {method.DeclaringType?.Name}.{method.Name}"); }
        }
    }

    private static List<(InitializerAttributeBase attribute, MethodInfo method)> Scan(IEnumerable<Type> types)
    {
        var found = new List<(InitializerAttributeBase, MethodInfo)>();
        foreach (var type in types)
        {
            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                foreach (var attribute in method.GetCustomAttributes<InitializerAttributeBase>(false))
                {
                    attribute.Bind(method);
                    found.Add((attribute, method));
                }
            }
        }
        return found;
    }
}

public abstract class InitializerAttribute<T> : InitializerAttributeBase
{
    private static MethodInfo[] allInitializers = null;
    private static readonly List<InitializerAttribute<T>> found = new(32);

    public InitializerAttribute() : this(InitializePriority.Normal) { }
    public InitializerAttribute(InitializePriority priority)
    {
        this.priority = priority;
    }

    private readonly InitializePriority priority = InitializePriority.Normal;
    private MethodInfo targetMethod;

    internal override void Bind(MethodInfo method)
    {
        targetMethod = method;
        found.Add(this);
        allInitializers = null;
    }

    private static void FindInitializers()
    {
        ScanOnce();
        allInitializers = found.OrderBy(initializer => initializer.priority).Select(initializer => initializer.targetMethod).ToArray();
    }
    public static void InitializeAll()
    {
        if (allInitializers == null)
        {
            FindInitializers();
        }
        foreach (var initializer in allInitializers)
        {
            try { initializer.Invoke(null, null); }
            catch (System.Exception ex) { Logger.Exception(ex.InnerException ?? ex, $"Initializer {initializer.DeclaringType?.Name}.{initializer.Name}"); }
        }
    }
}

public enum InitializePriority
{
    VeryHigh,
    High,
    Normal,
    Low,
    VeryLow,
}
