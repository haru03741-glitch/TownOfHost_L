using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace TownOfHostL.Attributes;

/// <summary>初期化メソッドの属性の共通の土台。アセンブリの走査を 1 回で済ませるために使う。</summary>
[AttributeUsage(AttributeTargets.Method)]
public abstract class InitializerAttributeBase : Attribute
{
    private static bool scanned;

    internal abstract void Bind(MethodInfo method);

    /// <summary>
    /// アセンブリ内の初期化メソッドを、種類 (起動時・試合ごと) を問わず 1 回の走査で集める。
    /// 以前は種類ごとに全型の全 public メソッドを走査していて、試合ごとの分は最初の試合の開始の瞬間に走っていた。
    /// 初期化メソッドは Invoke(null, null) で呼ぶので static に限られ、static メソッドだけを見ればよい。
    /// </summary>
    internal static void ScanOnce()
    {
        if (scanned) return;
        Scan(TownOfHostL.Modules.Packs.AllTypes);
        // 走査が途中で投げた時は、途中まで集めた分で黙って進まないよう、済みの印は最後に付ける
        scanned = true;
    }

    /// <summary>後から読んだ役職パックの初期化メソッドを足し、起動の時の分はその場で呼ぶ</summary>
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
        // 見つかった初期化メソッドをpriority順に並べ替えて配列に変換 (同じ priority の中では見つかった順)
        allInitializers = found.OrderBy(initializer => initializer.priority).Select(initializer => initializer.targetMethod).ToArray();
    }
    public static void InitializeAll()
    {
        if (allInitializers == null)
        {
            FindInitializers();
        }
        // 1 つの初期化の例外で残りの初期化を飛ばさない (飛ぶと前の試合の状態が残り、開始の処理ごと止まって部屋を抜ける)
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
    /// <summary>既定値より前に実行される</summary>
    High,
    Normal,
    /// <summary>既定値より後に実行される</summary>
    Low,
    /// <summary>一番最後に実行される</summary>
    VeryLow,
}
