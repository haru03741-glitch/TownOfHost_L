using System;
using System.Reflection;
using System.Runtime.InteropServices;
using BepInEx.Logging;
using Il2CppInterop.Runtime;

namespace TownOfHostL.Modules;

// Based on https://github.com/Dolly1016/Nebula-Public (NebulaPluginNova/Utilities/IncrementalGcInvalidator.cs, GPL-3.0)
// and https://github.com/waffle-ful/Aeterna-End-K-not (Modules/IncrementalGcInvalidator.cs, GPL-3.0)
// 配布物の Il2CppInterop.Runtime.dll は tools/InteropWbPatch でこの 3 か所を barrier 経由に直してあり、
public static class IncrementalGcGate
{
    private const int ScanBytes = 24;
    private const int MaxJmpHops = 5;

    private const uint MemCommit = 0x1000;
    private const uint PageGuard = 0x100;
    private const uint Readable = 0x02 | 0x04 | 0x08 | 0x20 | 0x40 | 0x80;
    private const uint Writable = 0x04 | 0x08 | 0x40 | 0x80;

    private static readonly ManualLogSource log = BepInEx.Logging.Logger.CreateLogSource("TOH_L.IncrementalGc");

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandleW(string moduleName);

    [DllImport("kernel32.dll", CharSet = CharSet.Ansi)]
    private static extern IntPtr GetProcAddress(IntPtr module, string procName);

    [DllImport("kernel32.dll")]
    private static extern UIntPtr VirtualQuery(IntPtr address, out MemoryBasicInformation buffer, UIntPtr length);

    [DllImport("GameAssembly", CallingConvention = CallingConvention.Cdecl, EntryPoint = "il2cpp_gc_is_incremental")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool IsIncremental();

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryBasicInformation
    {
        public IntPtr BaseAddress;
        public IntPtr AllocationBase;
        public uint AllocationProtect;
        public IntPtr RegionSize;
        public uint State;
        public uint Protect;
        public uint Type;
    }

    public static void Apply()
    {
        try
        {
            if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return;

            bool incremental = IsIncremental();
            if (Environment.Is64BitProcess && HasBarrierRuntime())
            {
                log.LogInfo(incremental
                    ? "incremental GC: on (write-barrier Il2CppInterop.Runtime)"
                    : "incremental GC: off before load (GC_DISABLE_INCREMENTAL in doorstop_config.ini?)");
                return;
            }
            if (!incremental)
            {
                log.LogInfo("incremental GC: already off");
                return;
            }
            log.LogInfo($"incremental GC: turning off (64bit={Environment.Is64BitProcess}, write-barrier runtime={HasBarrierRuntime()}): {Disable()}");
        }
        catch (Exception ex)
        {
            log.LogWarning($"incremental GC: check failed, left as is ({ex.GetType().Name}: {ex.Message})");
        }
    }

    private static bool HasBarrierRuntime()
        => typeof(IL2CPP).GetMethod("WbStore", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(IntPtr), typeof(IntPtr) }, null) != null;

    private static string Disable()
    {
        IntPtr flag = FindFlag();
        if (flag == IntPtr.Zero) return "FAILED (flag not found)";
        if (!HasProtection(flag, 4, Writable)) return $"FAILED (0x{flag.ToInt64():X} is not writable)";

        int original = Marshal.ReadInt32(flag);
        if ((original != 0) != IsIncremental()) return $"FAILED (0x{flag.ToInt64():X} holds {original}, not the flag)";

        Marshal.WriteInt32(flag, 0);
        if (IsIncremental())
        {
            Marshal.WriteInt32(flag, original);
            return "FAILED (still on after write, restored)";
        }
        return $"OK (0x{flag.ToInt64():X}: {original} -> 0)";
    }

    private static IntPtr FindFlag()
    {
        IntPtr module = GetModuleHandleW("GameAssembly.dll");
        if (module == IntPtr.Zero) return IntPtr.Zero;
        IntPtr func = FollowJmp(GetProcAddress(module, "il2cpp_gc_is_incremental"));
        if (func == IntPtr.Zero) return IntPtr.Zero;

        IntPtr flag = FindGlobalRead(func);
        if (flag != IntPtr.Zero) return flag;

        IntPtr callee = FindFirstCall(func);
        return callee == IntPtr.Zero ? IntPtr.Zero : FindGlobalRead(FollowJmp(callee));
    }

    private static IntPtr FollowJmp(IntPtr addr)
    {
        for (int i = 0; i < MaxJmpHops; i++)
        {
            if (!HasProtection(addr, 5, Readable)) return IntPtr.Zero;
            if (Marshal.ReadByte(addr) != 0xE9) break;
            addr = addr + 5 + Marshal.ReadInt32(addr, 1);
        }
        return addr;
    }

    private static IntPtr FindFirstCall(IntPtr func)
    {
        if (!HasProtection(func, ScanBytes, Readable)) return IntPtr.Zero;
        for (int i = 0; i < ScanBytes - 4; i++)
        {
            if (Marshal.ReadByte(func, i) == 0xE8)
                return func + i + 5 + Marshal.ReadInt32(func, i + 1);
        }
        return IntPtr.Zero;
    }

    private static IntPtr FindGlobalRead(IntPtr func)
    {
        if (!HasProtection(func, ScanBytes, Readable)) return IntPtr.Zero;
        for (int i = 0; i < ScanBytes - 6; i++)
        {
            byte op = Marshal.ReadByte(func, i);
            if (op == 0x8B && Marshal.ReadByte(func, i + 1) == 0x05)
            {
                int disp = Marshal.ReadInt32(func, i + 2);
                return Environment.Is64BitProcess ? func + i + 6 + disp : (IntPtr)disp;
            }
            if (!Environment.Is64BitProcess && op == 0xA1)
                return (IntPtr)Marshal.ReadInt32(func, i + 1);
        }
        return IntPtr.Zero;
    }

    private static bool HasProtection(IntPtr addr, int length, uint mask)
        => addr != IntPtr.Zero && PageHas(addr, mask) && PageHas(addr + length - 1, mask);

    private static bool PageHas(IntPtr addr, uint mask)
    {
        if (VirtualQuery(addr, out var mbi, (UIntPtr)(uint)Marshal.SizeOf<MemoryBasicInformation>()) == UIntPtr.Zero) return false;
        return mbi.State == MemCommit && (mbi.Protect & PageGuard) == 0 && (mbi.Protect & mask) != 0;
    }
}
