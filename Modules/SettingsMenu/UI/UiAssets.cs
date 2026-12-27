// Based on https://github.com/haru03741-glitch/More-Roles-Plus src/UI/UiAssets.cs (GPL-3.0),
// which is based on https://github.com/Dolly1016/Nebula-Public NebulaPluginNova/VanillaAsset.cs (GPL-3.0)
using System;
using System.Collections.Generic;
using HarmonyLib;
using TMPro;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TownOfHostL.SettingsUI;

[HarmonyPatch]
[TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Settings)]
internal static class UiAssets
{
    [HarmonyPatch(typeof(MainMenuManager), nameof(MainMenuManager.Start)), HarmonyPostfix]
    public static void OnMainMenu()
    {
        Load();
        VanillaArt.Prepare();
    }

    private static Sprite _box, _blank;
    private static TextMeshPro _textProto;
    private static bool _loaded;
    private static readonly Dictionary<System.IntPtr, Material> Masked = new();

    public static Sprite Box => Load() ? _box : null;
    public static Sprite Blank => Load() ? _blank : null;
    public static TextMeshPro TextProto => Load() ? _textProto : null;

    private static Sprite _circle;
    public static Sprite Circle => _circle ? _circle : _circle = BakeCircle();

    private static Sprite BakeCircle()
    {
        const int n = 64;
        var px = new byte[n * n * 4];
        for (int y = 0; y < n; y++)
        for (int x = 0; x < n; x++)
        {
            float fx = (x + 0.5f) / n - 0.5f, fy = (y + 0.5f) / n - 0.5f;
            float a = Clamp01((0.5f - MathF.Sqrt(fx * fx + fy * fy)) * n);
            int i = (y * n + x) * 4;
            px[i] = px[i + 1] = px[i + 2] = 255;
            px[i + 3] = (byte)(a * 255f + 0.5f);
        }
        var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { name = "TohlUiCircle", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
        tex.LoadRawTextureData(px);
        tex.Apply(false, true);
        tex.hideFlags = HideFlags.DontUnloadUnusedAsset;
        var sp = Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), n);
        sp.hideFlags = HideFlags.DontUnloadUnusedAsset;
        return sp;
    }

    private static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;

    public static AudioClip ClickSound { get; private set; }
    public static AudioClip HoverSound { get; private set; }

    public static bool Load()
    {
        if (_loaded) return true;
        var tm = GameObject.Find("TwitchManager");
        var popup = tm && tm.transform.childCount > 0 ? tm.transform.GetChild(0) : null;
        if (!popup) return false;
        var bg = popup.Find("Background");
        var blank = popup.Find("BackroundIgnore");
        var text = popup.Find("Text_TMP");
        var exit = popup.Find("ExitGame");
        if (exit)
        {
            var pb = exit.GetComponent<PassiveButton>();
            if (pb && pb.ClickSound) ClickSound = pb.ClickSound;
            var rh = exit.GetComponent<ButtonRolloverHandler>();
            if (rh && rh.HoverSound) HoverSound = rh.HoverSound;
            if (ClickSound) ClickSound.hideFlags |= HideFlags.DontUnloadUnusedAsset;
            if (HoverSound) HoverSound.hideFlags |= HideFlags.DontUnloadUnusedAsset;
        }
        if (!_box && bg) _box = bg.GetComponent<SpriteRenderer>()?.sprite;
        if (!_blank && blank) _blank = blank.GetComponent<SpriteRenderer>()?.sprite;
        if (!_textProto && text)
        {
            var src = text.GetComponent<TextMeshPro>();
            if (src)
            {
                _textProto = Object.Instantiate(src);
                _textProto.name = "TohlUiTextProto";
                _textProto.text = "";
                _textProto.gameObject.SetActive(false);
                _textProto.gameObject.hideFlags = HideFlags.HideAndDontSave;
                Object.DontDestroyOnLoad(_textProto.gameObject);
            }
        }
        if (_box) _box.hideFlags |= HideFlags.DontUnloadUnusedAsset;
        if (_blank) _blank.hideFlags |= HideFlags.DontUnloadUnusedAsset;
        _loaded = _box && _blank && _textProto;
        return _loaded;
    }

    private static readonly System.Collections.Generic.Dictionary<System.IntPtr, Material> Plain = new();

    public static Material PlainFont(Material src)
    {
        if (!src) return src;
        if (Plain.TryGetValue(src.Pointer, out var m) && m) return m;
        m = new Material(src) { name = src.name + " (TohlPlain)" };
        m.DisableKeyword("OUTLINE_ON");
        m.DisableKeyword("UNDERLAY_ON");
        m.SetFloat(ShaderUtilities.ID_OutlineWidth, 0f);
        m.SetFloat(ShaderUtilities.ID_FaceDilate, 0f);
        m.hideFlags = HideFlags.DontUnloadUnusedAsset;
        Plain[src.Pointer] = m;
        return m;
    }

    public static Material MaskedFont(Material src)
    {
        if (!src) return src;
        if (Masked.TryGetValue(src.Pointer, out var m) && m) return m;
        m = new Material(src) { name = src.name + " (TohlMasked)" };
        m.SetFloat(ShaderUtilities.ID_StencilID, 1f);
        m.SetFloat(ShaderUtilities.ID_StencilComp, 4f);
        m.hideFlags = HideFlags.DontUnloadUnusedAsset;
        Masked[src.Pointer] = m;
        return m;
    }
}
