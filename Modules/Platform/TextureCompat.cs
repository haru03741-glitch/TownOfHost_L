using System;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace TownOfHostL.Platform;

public static unsafe class TextureCompat
{
    public static Texture2D Downscale(Texture2D src, int w, int h)
    {
        var dst = new Texture2D(w, h, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
#if ANDROID
        var from = src.GetPixels32();
        var to = new Il2CppStructArray<Color32>((long)w * h);
        BoxFilter((uint*)Data(from), src.width, src.height, (uint*)Data(to), w, h);
        dst.SetPixels32(to);
#else
        var rt = RenderTexture.GetTemporary(w, h, 0);
        Graphics.Blit(src, rt);
        var prev = RenderTexture.active;
        RenderTexture.active = rt;
        dst.ReadPixels(new Rect(0, 0, w, h), 0, 0);
        RenderTexture.active = prev;
        RenderTexture.ReleaseTemporary(rt);
#endif
        dst.Apply(false, true);
        return dst;
    }

    static byte* Data<T>(Il2CppArrayBase<T> a) => (byte*)IL2CPP.Il2CppObjectBaseToPtrNotNull(a) + 4 * IntPtr.Size;

    public static void BoxFilter(uint* src, int sw, int sh, uint* dst, int dw, int dh)
    {
        for (int y = 0; y < dh; y++)
        {
            int y0 = (int)((long)y * sh / dh), y1 = Math.Max(y0 + 1, (int)((long)(y + 1) * sh / dh));
            for (int x = 0; x < dw; x++)
            {
                int x0 = (int)((long)x * sw / dw), x1 = Math.Max(x0 + 1, (int)((long)(x + 1) * sw / dw));
                ulong r = 0, g = 0, b = 0, a = 0;
                for (int yy = y0; yy < y1; yy++)
                {
                    uint* row = src + (long)yy * sw;
                    for (int xx = x0; xx < x1; xx++)
                    {
                        uint p = row[xx];
                        r += p & 0xFF;
                        g += (p >> 8) & 0xFF;
                        b += (p >> 16) & 0xFF;
                        a += p >> 24;
                    }
                }
                ulong n = (ulong)((y1 - y0) * (x1 - x0)), half = n / 2;
                dst[(long)y * dw + x] = (uint)((r + half) / n) | ((uint)((g + half) / n) << 8) | ((uint)((b + half) / n) << 16) | ((uint)((a + half) / n) << 24);
            }
        }
    }
}
