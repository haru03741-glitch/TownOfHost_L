using System;
using HarmonyLib;
using TownOfHostL.Modules;
using TownOfHostL.Templates;
using UnityEngine;

namespace TownOfHostL
{
    [HarmonyPatch(typeof(MainMenuManager))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
    public class MainMenuManagerPatch
    {
        private static SimpleButton discordButton;
        private static SimpleButton roleDictionaryButton;
        private static SimpleButton gitHubButton;
        private static SimpleButton siteButton;
        public static SimpleButton UpdateButton { get; private set; }

        [HarmonyPatch(nameof(MainMenuManager.Start)), HarmonyPostfix, HarmonyPriority(Priority.Normal)]
        public static void StartPostfix(MainMenuManager __instance)
        {
            SimpleButton.SetBase(__instance.quitButton);
            if (SimpleButton.IsNullOrDestroyed(siteButton))
                siteButton = CreateCard("SiteButton", -1, 0, new(38, 118, 88, byte.MaxValue), () => Application.OpenURL("https://toh-l.nkzk.win"), Translator.GetString("Home.Site"), "Home.SiteInfo");
            if (SimpleButton.IsNullOrDestroyed(discordButton))
                discordButton = CreateCard("DiscordButton", 0, 1, new(78, 88, 204, byte.MaxValue), () => Application.OpenURL(Main.DiscordInviteUrl), "Discord", "Home.DiscordInfo", Main.ShowDiscordButton);
            if (SimpleButton.IsNullOrDestroyed(gitHubButton))
                gitHubButton = CreateCard("GitHubButton", 1, 1, new(82, 86, 96, byte.MaxValue), () => Application.OpenURL("https://github.com/haru03741-glitch/TownOfHost_L"), "GitHub", "Home.GitHubInfo");

            if (SimpleButton.IsNullOrDestroyed(UpdateButton))
            {
                UpdateButton = CreateButton(
                    "UpdateButton",
                    new(0f, -0.88f, -10f),
                    new(38, 186, 96, byte.MaxValue),
                    new(72, 222, 132, byte.MaxValue),
                    () =>
                    {
                        UpdateButton.Button.gameObject.SetActive(false);
                        ModUpdater.StartUpdate(ModUpdater.downloadUrl);
                    },
                    "",
                    isActive: false);
                var fill = RoundedSprite();
                UpdateButton.NormalSprite.sprite = fill;
                UpdateButton.HoverSprite.sprite = fill;
                UpdateButton.NormalSprite.drawMode = UpdateButton.HoverSprite.drawMode = SpriteDrawMode.Sliced;
                UpdateButton.Scale = new(4.2f, 0.7f);
                UpdateButton.Label.enableWordWrapping = false;
                UpdateButton.Label.lineSpacing = -18f;
                UpdateButton.FontSize = 2.7f;
                UpdateButton.Label.color = Color.white;
                UpdateButton.Label.outlineWidth = 0.18f;
                UpdateButton.Label.outlineColor = new Color32(12, 70, 36, byte.MaxValue);
            }

        }

        private const float CardW = 2.75f, CardH = 0.6f;
        private static SimpleButton CreateCard(string name, int column, int row, Color32 color, Action action, string label, string info, bool isActive = true)
        {
            float w = column < 0 ? CardW * 2f + 0.18f : CardW, x = column < 0 ? 0f : (column - 0.5f) * 2.45f;
            var button = CreateButton(name, new(-0.02f + x, -1.47f - row * 0.58f, 0.5f),
                color, Color32.Lerp(color, new Color32(255, 255, 255, byte.MaxValue), 0.25f), action,
                $"<b>{label}</b>\n<size=56%>{Translator.GetString(info)}</size>", new(w, CardH), isActive);
            button.NormalSprite.sprite = button.HoverSprite.sprite = RoundedSprite();
            button.NormalSprite.drawMode = button.HoverSprite.drawMode = SpriteDrawMode.Sliced;
            button.Scale = new(w, CardH);
            button.Label.enableWordWrapping = false;
            button.Label.lineSpacing = -22f;
            button.Label.color = Color.white;
            button.FontSize = 2.7f;
            AddIcon(button, name.Replace("Button", ""), column < 0 ? -1.75f : -w / 2f + 0.36f);
            button.Label.transform.parent.SetLocalX(column < 0 ? 0.1f : 0.24f);
            return button;
        }

        private static void AddIcon(SimpleButton button, string icon, float x)
        {
            var sprite = Utils.LoadSprite($"TownOfHost_L.Resources.Icon_{icon}.png", 300f, mipmaps: true);
            if (sprite == null) return;
            var go = new GameObject("Icon") { layer = button.Button.gameObject.layer };
            go.transform.SetParent(button.Button.transform, false);
            go.transform.localPosition = new(x, 0f, -0.1f);
            var renderer = go.AddComponent<SpriteRenderer>();
            renderer.sprite = sprite;
            renderer.sortingLayerID = button.NormalSprite.sortingLayerID;
            renderer.sortingOrder = button.NormalSprite.sortingOrder + 1;
        }

        private static Sprite roundedSprite;
        private static Sprite RoundedSprite()
        {
            if (roundedSprite != null) return roundedSprite;
            const int size = 64, r = 18;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float cx = Mathf.Clamp(x + 0.5f, r, size - r), cy = Mathf.Clamp(y + 0.5f, r, size - r);
                    float d = Vector2.Distance(new(x + 0.5f, y + 0.5f), new(cx, cy));
                    float a = Mathf.Clamp01(r - d + 0.5f);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            tex.Apply();
            tex.hideFlags |= HideFlags.HideAndDontSave;
            roundedSprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(r, r, r, r));
            roundedSprite.hideFlags |= HideFlags.HideAndDontSave;
            return roundedSprite;
        }

        private static SimpleButton CreateButton(
                    string name,
                    Vector3 localPosition,
                    Color32 normalColor,
                    Color32 hoverColor,
                    Action action,
                    string label,
                    Vector2? scale = null,
                    bool isActive = true)
        {
            var button = new SimpleButton(CredentialsPatch.TohLogo.transform, name, localPosition, normalColor, hoverColor, action, label, isActive);

            if (scale.HasValue) button.Scale = scale.Value;
            return button;
        }

        [HarmonyPatch(nameof(MainMenuManager.OpenGameModeMenu))]
        [HarmonyPatch(nameof(MainMenuManager.OpenOnlineMenu))]
        [HarmonyPatch(nameof(MainMenuManager.ClickBackOnline))]
        [HarmonyPatch(nameof(MainMenuManager.OpenAccountMenu))]
        [HarmonyPatch(nameof(MainMenuManager.OpenCredits))]
        [HarmonyPatch(nameof(MainMenuManager.OpenRedeemCodeMenu))]
        [HarmonyPatch(nameof(MainMenuManager.OpenEnterCodeMenu))]
        [HarmonyPostfix]
        public static void OpenMenuPostfix()
        {
            if (CredentialsPatch.TohLogo != null)
            {
                CredentialsPatch.TohLogo.gameObject.SetActive(false);
            }
        }
        [HarmonyPatch(nameof(MainMenuManager.ResetScreen)), HarmonyPostfix]
        public static void ResetScreenPostfix()
        {
            if (CredentialsPatch.TohLogo != null)
            {
                CredentialsPatch.TohLogo.gameObject.SetActive(true);
            }
        }
    }
}