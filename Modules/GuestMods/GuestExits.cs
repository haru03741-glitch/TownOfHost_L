using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using Hazel;
using InnerNet;

namespace TownOfHostL.Modules.GuestMods;

/// 差し替えた命令の行き先。数えるだけで、ゲームへは何も出さない。
public static class GuestExits
{
    public static readonly SortedDictionary<string, int> Calls = new();
    private static void Hit(string name) => Calls[name] = Calls.TryGetValue(name, out int n) ? n + 1 : 1;

    public static void Count(string name) => Hit("止めた " + name);
    public static void Refuse(string name) { Hit("断った " + name); throw new InvalidOperationException("試験中は通信を止めています: " + name); }

    public static void PatchAll(Harmony self) => Hit("PatchAll");
    public static void PatchAllType(Harmony self, Type type) => Hit("PatchAll(Type)");
    public static void PatchAllAssembly(Harmony self, Assembly assembly) => Hit("PatchAll(Assembly)");
    public static MethodInfo Patch(Harmony self, MethodBase original, HarmonyMethod prefix, HarmonyMethod postfix, HarmonyMethod transpiler, HarmonyMethod finalizer) { Hit("Patch"); return null; }
    public static List<MethodInfo> PatchClass(PatchClassProcessor self) { Hit("PatchClass"); return new(); }
    public static void RegisterType<T>() where T : class
    {
        // 名前の空間が MOD ごとに違うので、本物を登録しても重ならない。設定の部品が使う
        Hit("RegisterType (本物) " + typeof(T).Name);
        Il2CppInterop.Runtime.Injection.ClassInjector.RegisterTypeInIl2Cpp<T>();
    }
    public static T AddComponent<T>(BasePlugin self) where T : Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase 
    {
        // 画面や毎フレームの処理を持つ部品は足さない。コルーチンを回すだけの部品は、中の処理が待ちに使うので本物を足す
        bool real = typeof(T).Name == "Coroutines";
        Hit((real ? "AddComponent (本物) " : "AddComponent ") + typeof(T).Name);
        return real ? self.AddComponent<T>() : null;
    }
    public static void AddQuitting(Il2CppSystem.Action value) => Hit("Application.quitting");
    public static MessageWriter StartRpcImmediately(InnerNetClient self, uint netId, byte callId, SendOption option, int target) { Hit("StartRpcImmediately " + callId); return MessageWriter.Get(option); }
    public static void FinishRpcImmediately(InnerNetClient self, MessageWriter writer) { Hit("FinishRpcImmediately"); writer.Recycle(); }
    public static MessageWriter StartRpc(InnerNetClient self, uint netId, byte callId, SendOption option) { Hit("StartRpc " + callId); return MessageWriter.Get(option); }
}
