#if DEBUG
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace TownOfHostL.Modules;

// 試験用 (コミットしない): 本編の関数の機械語と、番地→名前の表、項目の位置を書き出す
static class NativeDump
{
    public static string Run(string dir)
    {
        Directory.CreateDirectory(dir);
        var asm = typeof(PlayerControl).Assembly;
        var map = new StringBuilder();
        var fields = new StringBuilder();
        int n = 0;
        foreach (var t in asm.GetTypes())
        {
            FieldInfo[] fs;
            try { fs = t.GetFields(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public); } catch { continue; }
            foreach (var f in fs)
            {
                if (f.FieldType != typeof(IntPtr)) continue;
                try
                {
                    if (f.Name.StartsWith("NativeMethodInfoPtr_"))
                    {
                        var mi = (IntPtr)f.GetValue(null);
                        if (mi == IntPtr.Zero) continue;
                        var p = Marshal.ReadIntPtr(mi);
                        map.Append(p.ToInt64().ToString("X")).Append(' ').Append(t.FullName).Append("::").Append(f.Name[20..]).Append('\n');
                        n++;
                    }
                    else if (f.Name.StartsWith("NativeFieldInfoPtr_"))
                    {
                        var fp = (IntPtr)f.GetValue(null);
                        if (fp == IntPtr.Zero) continue;
                        var off = Il2CppInterop.Runtime.IL2CPP.il2cpp_field_get_offset(fp);
                        fields.Append(t.FullName).Append("::").Append(f.Name[19..]).Append(" 0x").Append(off.ToString("X")).Append('\n');
                    }
                }
                catch { }
            }
        }
        File.WriteAllText(Path.Combine(dir, "methods.txt"), map.ToString());
        File.WriteAllText(Path.Combine(dir, "fields.txt"), fields.ToString());
        // GameAssembly の先頭と、関数の中身を読むための写し (先頭から 0x6000000 まで・足りなければ短く)
        var ga = System.Diagnostics.Process.GetCurrentProcess().Modules.Cast<System.Diagnostics.ProcessModule>().First(m => m.ModuleName == "GameAssembly.dll");
        File.WriteAllText(Path.Combine(dir, "base.txt"), ga.BaseAddress.ToInt64().ToString("X") + " " + ga.ModuleMemorySize.ToString("X"));
        var bytes = new byte[ga.ModuleMemorySize];
        Marshal.Copy(ga.BaseAddress, bytes, 0, bytes.Length);
        File.WriteAllBytes(Path.Combine(dir, "ga.bin"), bytes);
        return $"NATIVEDUMP methods={n} base={ga.BaseAddress.ToInt64():X} size={ga.ModuleMemorySize:X}";
    }
}
#endif
