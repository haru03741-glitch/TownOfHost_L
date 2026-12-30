using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace TownOfHostL.Modules.GuestMods;

/// 読み込む前の DLL で、ゲームへ手を出す命令 (パッチ・送信・部品の追加) の行き先を GuestExits へ差し替える。
public static class GuestRewriter
{
    public sealed class Report
    {
        public readonly SortedDictionary<string, int> Cut = new();
        public readonly SortedDictionary<string, int> Left = new();
        public readonly SortedDictionary<string, int> Wired = new();
        public readonly SortedDictionary<string, int> Unused = new();
    }

    /// MOD の中の「型.関数」の中身を、Wire の同じ意味の関数を呼ぶだけに変える
    private static void ApplyWires(ModuleDefinition module, int mod, Report report)
    {
        var wires = typeof(Wire).GetMethods().SelectMany(m => m.GetCustomAttributes(typeof(WireAttribute), false).Cast<WireAttribute>().Select(a => (a.Target, Stub: m))).ToLookup(w => w.Target, w => w.Stub);
        foreach (var type in module.Types)
            foreach (var method in type.Methods)
            {
                if (!method.HasBody || !method.IsStatic) continue;
                var key = type.Name + "." + method.Name;
                if (!wires.Contains(key)) continue;
                var stub = wires[key].FirstOrDefault(s => Fits(module, method, s));
                if (stub == null) { Count(report.Left, "!! つなげない形 " + method.FullName); continue; }
                var ps = stub.GetParameters();
                bool named = ps.Length > 0 && ps[0].Name == "mod";
                method.Body = new MethodBody(method);
                var il = method.Body.GetILProcessor();
                if (named) il.Emit(OpCodes.Ldc_I4, mod);
                for (int i = 0; i < ps.Length - (named ? 1 : 0); i++) il.Emit(OpCodes.Ldarg, method.Parameters[i]);
                il.Emit(OpCodes.Call, module.ImportReference(stub));
                bool gives = stub.ReturnType != typeof(void), wants = method.ReturnType.MetadataType != MetadataType.Void;
                if (gives && !wants) il.Emit(OpCodes.Pop);
                else if (!gives && wants)
                {
                    if (method.ReturnType.MetadataType == MetadataType.Boolean) il.Emit(OpCodes.Ldc_I4_1);
                    else { method.Body.InitLocals = true; method.Body.Variables.Add(new VariableDefinition(method.ReturnType)); il.Emit(OpCodes.Ldloc_0); }
                }
                il.Emit(OpCodes.Ret);
                Count(report.Wired, key);
            }
        foreach (var w in wires) if (!report.Wired.ContainsKey(w.Key)) Count(report.Unused, w.Key);
    }

    private static bool Fits(ModuleDefinition module, MethodDefinition method, System.Reflection.MethodInfo stub)
    {
        var ps = stub.GetParameters().Where(p => p.Name != "mod").ToArray();
        if (ps.Length > method.Parameters.Count) return false;
        for (int i = 0; i < ps.Length; i++)
        {
            var have = method.Parameters[i].ParameterType;
            if (have.FullName == ps[i].ParameterType.FullName) continue;
            if (ps[i].ParameterType == typeof(int) && have.Resolve() is { IsEnum: true } e && e.Module == module) continue;
            return false;
        }
        return stub.ReturnType == typeof(void) || method.ReturnType.MetadataType == MetadataType.Void || method.ReturnType.FullName == stub.ReturnType.FullName;
    }

    public static byte[] Rewrite(byte[] source, IAssemblyResolver resolver, Report report, int mod)
    {
        using var module = ModuleDefinition.ReadModule(new MemoryStream(source), new ReaderParameters { AssemblyResolver = resolver, InMemory = true });
        ApplyWires(module, mod, report);
        var passes = typeof(Wire).GetMethods().Where(m => m.Name.Contains('_')).ToDictionary(m => m.Name);
        var stubs = typeof(GuestExits).GetMethods().Where(m => m.IsStatic).ToDictionary(m => m.Name);
        var denied = new Dictionary<string, MethodDefinition>();
        foreach (var type in module.GetTypes().ToArray())
            foreach (var method in type.Methods)
            {
                if (!method.HasBody) continue;
                foreach (var ins in method.Body.Instructions)
                {
                    if (ins.Operand is not MethodReference callee) continue;
                    var owner = callee.DeclaringType.GetElementType();
                    if (owner.Scope == module) continue;
                    if (passes.TryGetValue(owner.Name + "_" + callee.Name, out var pass) && ins.OpCode.FlowControl == FlowControl.Call)
                    {
                        ins.OpCode = OpCodes.Call;
                        ins.Operand = module.ImportReference(pass);
                        Count(report.Wired, pass.Name);
                        continue;
                    }
                    var key = KeyOf(owner.FullName, callee);
                    if (key == null || !stubs.ContainsKey(key))
                    {
                        if (key == null && !IsReach(owner, callee)) continue;
                        // 専用の行き先が無い物は、同じ形の「数えて何もしない」関数を DLL の中に作って差し替える
                        if (IsFile(owner)) Count(report.Left, owner.Name + "." + callee.Name);
                        else if (ins.OpCode != OpCodes.Call && ins.OpCode != OpCodes.Callvirt || callee is GenericInstanceMethod) Count(report.Left, "!! " + ins.OpCode + " " + owner.Name + "." + callee.Name);
                        else { ins.OpCode = OpCodes.Call; ins.Operand = Denied(module, denied, callee); Count(report.Cut, owner.Name + "." + callee.Name); }
                        continue;
                    }
                    var stub = stubs[key];
                    // デリゲートに取られた物 (ldftn) は形が合わないので数えるだけにする
                    if (ins.OpCode != OpCodes.Call && ins.OpCode != OpCodes.Callvirt) { Count(report.Left, "ldftn " + owner.Name + "." + callee.Name); continue; }
                    var to = module.ImportReference(stub);
                    if (stub.IsGenericMethodDefinition)
                    {
                        var made = new GenericInstanceMethod(to);
                        foreach (var a in ((GenericInstanceMethod)callee).GenericArguments) made.GenericArguments.Add(a);
                        to = made;
                    }
                    ins.OpCode = OpCodes.Call;
                    ins.Operand = to;
                    Count(report.Cut, owner.Name + "." + callee.Name);
                }
            }
        if (denied.Count > 0) module.Types.Add(denied.Values.First().DeclaringType);
        var output = new MemoryStream();
        module.Write(output);
        return output.ToArray();
    }

    private static bool IsFile(TypeReference owner) => owner.FullName is "System.IO.File" or "System.IO.Directory";

    private static MethodDefinition Denied(ModuleDefinition module, Dictionary<string, MethodDefinition> made, MethodReference callee)
    {
        if (made.TryGetValue(callee.FullName, out var done)) return done;
        var home = made.Count > 0 ? made.Values.First().DeclaringType
            : new TypeDefinition("", "GuestDenied", TypeAttributes.Class | TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed, module.TypeSystem.Object);
        var m = new MethodDefinition("D" + made.Count + "_" + callee.Name, MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig, callee.ReturnType);
        if (callee.HasThis) m.Parameters.Add(new ParameterDefinition(callee.DeclaringType));
        foreach (var p in callee.Parameters) m.Parameters.Add(new ParameterDefinition(p.ParameterType));
        home.Methods.Add(m);
        var il = m.Body.GetILProcessor();
        il.Emit(OpCodes.Ldstr, callee.DeclaringType.Name + "." + callee.Name);
        bool task = callee.ReturnType.Name.StartsWith("Task", StringComparison.Ordinal);
        il.Emit(OpCodes.Call, module.ImportReference(typeof(GuestExits).GetMethod(task ? nameof(GuestExits.Refuse) : nameof(GuestExits.Count))));
        if (callee.ReturnType.MetadataType != MetadataType.Void)
        {
            m.Body.InitLocals = true;
            m.Body.Variables.Add(new VariableDefinition(callee.ReturnType));
            il.Emit(OpCodes.Ldloc_0);
        }
        il.Emit(OpCodes.Ret);
        return made[callee.FullName] = m;
    }

    private static void Count(IDictionary<string, int> to, string key) => to[key] = to.TryGetValue(key, out int n) ? n + 1 : 1;

    private static string KeyOf(string owner, MethodReference callee) => (owner, callee.Name, callee.Parameters.Count) switch
    {
        ("HarmonyLib.Harmony", "PatchAll", 0) => nameof(GuestExits.PatchAll),
        ("HarmonyLib.Harmony", "PatchAll", 1) => callee.Parameters[0].ParameterType.Name == "Type" ? nameof(GuestExits.PatchAllType) : nameof(GuestExits.PatchAllAssembly),
        ("HarmonyLib.Harmony", "Patch", 5) => nameof(GuestExits.Patch),
        ("HarmonyLib.PatchClassProcessor", "Patch", 0) => nameof(GuestExits.PatchClass),
        ("Il2CppInterop.Runtime.Injection.ClassInjector", "RegisterTypeInIl2Cpp", 0) => nameof(GuestExits.RegisterType),
        ("BepInEx.Unity.IL2CPP.BasePlugin", "AddComponent", 0) => nameof(GuestExits.AddComponent),
        ("UnityEngine.Application", "add_quitting", 1) => nameof(GuestExits.AddQuitting),
        ("InnerNet.InnerNetClient", "StartRpcImmediately", 4) => nameof(GuestExits.StartRpcImmediately),
        ("InnerNet.InnerNetClient", "FinishRpcImmediately", 1) => nameof(GuestExits.FinishRpcImmediately),
        ("InnerNet.InnerNetClient", "SendOrDisconnect", 1) => "SendOrDisconnect",
        ("InnerNet.InnerNetClient", "StartRpc", 3) => nameof(GuestExits.StartRpc),
        ("HarmonyLib.Harmony", "PatchAll" or "Patch", _) => "?",
        ("InnerNet.InnerNetClient", "StartRpcImmediately" or "FinishRpcImmediately" or "SendOrDisconnect" or "StartRpc", _) => "?",
        _ => null,
    };

    /// まだ切っていないが、ゲームか外へ効果が出る命令。次の段で行き先を決める物の一覧になる。
    private static bool IsReach(TypeReference owner, MethodReference callee)
    {
        var n = callee.Name;
        if (owner.Scope.Name.StartsWith("Assembly-CSharp", StringComparison.Ordinal))
            return n.StartsWith("Rpc", StringComparison.Ordinal) || n.StartsWith("Cmd", StringComparison.Ordinal) || n is "MurderPlayer" or "Exiled" or "Die" or "Revive" or "Shapeshift" or "SetRole" or "Spawn" or "Despawn" or "DisconnectInternal" or "KickPlayer" or "SendInitialData" or "SetDirtyBit" or "set_IsDead" or "SnapTo";
        return owner.FullName == "System.Net.Http.HttpClient" && n.EndsWith("Async", StringComparison.Ordinal)
            || owner.FullName == "System.Diagnostics.Process" && (n is "Start" or "Kill" or "set_ProcessorAffinity" or "set_PriorityClass")
            || owner.FullName == "UnityEngine.Networking.UnityWebRequest" && n == "SendWebRequest"
            || owner.FullName is "System.IO.File" or "System.IO.Directory" && (n.StartsWith("Write") || n.StartsWith("Append") || n.StartsWith("Create") || n.StartsWith("Delete") || n.StartsWith("Move") || n.StartsWith("Copy"));
    }
}
