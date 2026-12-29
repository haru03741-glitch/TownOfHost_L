using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using TMPro;
using UnityEngine;
using TownOfHostL.Attributes;
using TownOfHostL.Core.Modes;
using TownOfHostL.Roles.Core;
using TownOfHostL.SettingsUI;
using static TownOfHostL.Translator;
using Object = UnityEngine.Object;

namespace TownOfHostL.Modules;

public static class MatchCard
{
    public sealed class Player
    {
        public string Name, Role, Status, Tasks;
        public Color NameColor = Color.white;
        public int Kills;
        public bool Win, Dead;
        public NetworkedPlayerInfo.PlayerOutfit Outfit;
    }
    public sealed class Card
    {
        public string Winner, Sub, MvpReasons;
        public Color Color;
        public Player Mvp;
        public List<Player> Players = new();
    }

    private const string Folder = "TOHL_DATA/MatchCards";
    private const int Keep = 20, PixelsPerUnit = 100;
    private const float W = 16f, Margin = 0.4f, HeadH = 2.5f, TileH = 1.02f, Gap = 0.14f, FootH = 0.5f;
    private const float LoadSeconds = 2f;
    private static readonly Color Ground = new(0.055f, 0.06f, 0.085f), Tile = new(0.105f, 0.115f, 0.15f), Sub = new(0.72f, 0.75f, 0.82f), Gold = new(1f, 0.83f, 0.43f);

    private static DateTime? startedAt;
    [GameModuleInitializer]
    public static void Init() => startedAt = DateTime.UtcNow;

    public static bool Enabled => Main.MatchCardImage.Value;

    public static void Make(Action<string> done)
    {
        if (!Enabled || !AmongUsClient.Instance.AmHost || !UiAssets.Load()) { done(null); return; }
        try { Render(Collect(), done); }
        catch (Exception ex) { Logger.Exception(ex, nameof(MatchCard)); done(null); }
    }

    private static Card Collect()
    {
        var team = CustomWinnerHolder.WinnerTeam;
        var role = (CustomRoles)team;
        var card = new Card
        {
            Winner = Plain(SetEverythingUpPatch.LastWinsText),
            Color = team is CustomWinner.Draw or CustomWinner.None || role < 0 ? Color.gray : Utils.GetRoleColor(team == CustomWinner.Crewmate ? CustomRoles.Engineer : role),
        };
        var parts = new List<string> { SettingsPages.MapName() };
        if (Options.CurrentGameMode != CustomGameMode.Standard) parts.Add(GetString(Options.CurrentGameMode.ToString()));
        if (startedAt is { } at) { var t = DateTime.UtcNow - at; parts.Add(string.Format(GetString("MatchCard.Length"), (int)t.TotalMinutes, t.Seconds)); }
        parts.Add(string.Format(GetString("MatchCard.People"), PlayerState.AllPlayerStates.Count));
        parts.Add(DateTime.Now.ToString("yyyy/MM/dd HH:mm"));
        card.Sub = string.Join("  ・  ", parts.Where(p => !string.IsNullOrEmpty(p)));

        var mvp = MeetingExtras.LastMvp;
        foreach (var (id, state) in PlayerState.AllPlayerStates.OrderByDescending(p => Main.winnerList.Contains(p.Key)))
        {
            if (state == null || !Main.AllPlayerNames.TryGetValue(id, out var name)) continue;
            var task = state.taskState;
            Camouflage.PlayerSkins.TryGetValue(id, out var skin);
            var p = new Player
            {
                Name = Plain(name),
                NameColor = Main.PlayerColors.TryGetValue(id, out var c) ? c : Color.white,
                Role = RoleText.GetRoleNameText(id, true),
                Status = Utils.GetVitalText(id),
                Tasks = task != null && task.hasTasks ? $"{task.CompletedTasksCount}/{task.AllTasksCount}" : "",
                Kills = state.GetKillCount(true),
                Win = Main.winnerList.Contains(id),
                Dead = state.IsDead,
                Outfit = skin ?? Utils.GetPlayerInfoById(id)?.DefaultOutfit,
            };
            card.Players.Add(p);
            if (mvp != null && mvp.Value.Id == id) { card.Mvp = p; card.MvpReasons = string.Join(" / ", mvp.Value.Reasons); }
        }
        return card;
    }

    private static string Plain(string s) => (s ?? "").RemoveHtmlTags().Replace("\n", " ").Replace("<", "＜").Trim();

    internal static void Render(Card card, Action<string> done)
    {
        int rows = Math.Max(1, (card.Players.Count + 1) / 2);
        float h = Margin + HeadH + rows * (TileH + Gap) + FootH;
        var root = new GameObject("TohlMatchCard") { layer = 5 };
        Object.DontDestroyOnLoad(root);
        root.transform.position = new Vector3(200f, 200f, 0f);
        try
        {
            float tileW = (W - Margin * 2f - 0.2f) / 2f;
            var page = new Layers(W, h);
            page.Add(new Picture(UiAssets.Blank, W, h) { Color = Ground }, 0f, 0f);
            page.Add(new Picture(UiAssets.Blank, W, 0.14f) { Color = card.Color }, 0f, 0f);
            float headW = card.Mvp != null ? W - Margin * 2f - 5.6f : W - Margin * 2f;
            page.Add(new Label(card.Winner, 9f) { Bold = true, Color = Bright(card.Color), Width = headW, MinFontSize = 4f, NoWrap = true }, Margin, 0.42f);
            page.Add(new Label(card.Sub, 2.9f) { Color = Sub, Width = headW, MinFontSize = 1.8f, NoWrap = true }, Margin, 1.82f);
            if (card.Mvp != null)
            {
                Panel(page, W - Margin - 5.4f, 0.4f, new Vector2(5.4f, 1.95f), Gold, new Color(0.17f, 0.14f, 0.06f));
                page.Add(new Label("MVP", 3f) { Bold = true, Color = Gold, Width = 3.7f }, Margin + 0.2f, 0.52f, true);
                page.Add(new Label(card.Mvp.Name, 3.8f) { Bold = true, Width = 3.7f, MinFontSize = 1.8f, NoWrap = true }, Margin + 0.2f, 0.92f, true);
                page.Add(new Label(card.MvpReasons, 2.2f) { Color = Sub, Width = 3.7f, MinFontSize = 1.5f, MaxLines = 2 }, Margin + 0.2f, 1.52f, true);
            }
            for (int i = 0; i < card.Players.Count; i++)
            {
                var p = card.Players[i];
                float x = Margin + i % 2 * (tileW + 0.2f), y = Margin + HeadH + i / 2 * (TileH + Gap);
                Panel(page, x, y, new Vector2(tileW, TileH), p.Win ? Bright(card.Color) : new Color(0.27f, 0.29f, 0.35f), p.Win ? Color.Lerp(Tile, card.Color, 0.16f) : Tile);
                const float rightW = 2.1f;
                float nameW = tileW - 1.1f - rightW - 0.25f;
                page.Add(new Label(p.Name, 3.3f) { Bold = true, Color = Bright(p.NameColor), Width = nameW, MinFontSize = 1.8f, NoWrap = true }, x + 1.1f, y + 0.12f);
                page.Add(new Label(BrightTags(p.Role), 2.7f) { Width = nameW, MinFontSize = 1.5f, NoWrap = true }, x + 1.1f, y + 0.57f);
                var info = new List<string>();
                if (p.Kills > 0) info.Add($"<color=#ff6b6b>{string.Format(GetString("Mvp.Kills"), p.Kills)}</color>");
                if (p.Tasks.Length > 0) info.Add($"<color=#ffe27a>{string.Format(GetString("MatchCard.Tasks"), p.Tasks)}</color>");
                page.Add(new Label(p.Status, 2.6f) { Color = p.Dead ? new Color(0.95f, 0.5f, 0.5f) : new Color(0.5f, 0.92f, 0.6f), Width = rightW, MinFontSize = 1.5f, NoWrap = true, TextAlign = TextAlignmentOptions.Right }, x + tileW - rightW - 0.2f, y + 0.15f);
                page.Add(new Label(string.Join("  ", info), 2.3f) { Width = rightW, MinFontSize = 1.3f, NoWrap = true, TextAlign = TextAlignmentOptions.Right }, x + tileW - rightW - 0.2f, y + 0.6f);
            }
            page.Add(new Label($"Town Of Host_L v{Main.PluginVersion}", 2f) { Color = new Color(0.45f, 0.48f, 0.55f) }, Margin, 0.12f, true, true);
            new UiScreen(root.transform) { MaxWidth = W, BaseOrder = 1 }.Set(page);

            for (int i = 0; i < card.Players.Count; i++)
                Crew(root.transform, card.Players[i], -W / 2f + Margin + i % 2 * (tileW + 0.2f) + 0.56f, h / 2f - Margin - HeadH - i / 2 * (TileH + Gap) - TileH * 0.53f, 0.3f);
            if (card.Mvp != null) Crew(root.transform, card.Mvp, W / 2f - Margin - 4.65f, h / 2f - 1.42f, 0.56f);
        }
        catch
        {
            Object.Destroy(root);
            throw;
        }
        _ = new LateTask(() =>
        {
            byte[] rgb = null;
            int pw = (int)(W * PixelsPerUnit), ph = (int)(h * PixelsPerUnit);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            try { rgb = Shoot(root, h, pw, ph); }
            catch (Exception ex) { Logger.Exception(ex, nameof(MatchCard)); }
            finally { if (root) Object.Destroy(root); }
            if (rgb == null) { done(null); return; }
            long shot = clock.ElapsedMilliseconds;
            var save = Task.Run(() => Save(rgb, pw, ph));
            void Finish()
            {
                if (!save.IsCompleted) { _ = new LateTask(Finish, 0.1f, "MatchCard.Save", true); return; }
                if (save.Exception != null)
                {
                    Logger.Exception(save.Exception, nameof(MatchCard));
                    done(null);
                    return;
                }
                var (path, note) = save.Result;
                Logger.Info($"結果の画像を作りました: {pw}x{ph}・{note}・撮影 {shot}ms", nameof(MatchCard));
                done(path);
            }
            Finish();
        }, LoadSeconds, "MatchCard", true);
    }

    private static void Panel(Layers page, float x, float y, Vector2 size, Color edge, Color fill)
    {
        page.Add(new Box(null) { Size = size, Color = fill, Fill = fill }, x, y);
        page.Add(new Box(null) { Size = size, Color = edge, Hollow = true }, x, y);
    }

    private static void Crew(Transform root, Player p, float x, float y, float scale)
    {
        var end = Object.FindObjectOfType<EndGameManager>();
        var prefab = end ? end.PlayerPrefab : HudManager.InstanceExists && HudManager.Instance.IntroPrefab ? HudManager.Instance.IntroPrefab.PlayerPrefab : null;
        if (!prefab || p.Outfit == null) return;
        try
        {
            var holder = new GameObject("Crew") { layer = 5 };
            holder.transform.SetParent(root, false);
            holder.transform.localPosition = new Vector3(x, y, -1f);
            holder.transform.localScale = new Vector3(scale, scale, 1f);
            var crew = Object.Instantiate(prefab, holder.transform);
            crew.transform.localPosition = Vector3.zero;
            crew.transform.localScale = Vector3.one;
            crew.UpdateFromPlayerOutfit(p.Outfit, PlayerMaterial.MaskType.None, false, false);
            crew.ToggleName(false);
            crew.TogglePet(false);
            foreach (var sr in crew.GetComponentsInChildren<SpriteRenderer>(true)) sr.sortingOrder = 30000 + Mathf.Clamp(sr.sortingOrder, -50, 50);
        }
        catch (Exception ex) { Logger.Exception(ex, nameof(MatchCard)); }
    }

    private static (string Path, string Note) Save(byte[] rgb, int pw, int ph)
    {
        var png = PngWriter.FromBottomUpRgb(rgb, pw, ph);
        Directory.CreateDirectory(Folder);
        var path = $"{Folder}/{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.png";
        File.WriteAllBytes(path, png);
        foreach (var old in new DirectoryInfo(Folder).GetFiles("20*.png").OrderByDescending(f => f.Name).Skip(Keep)) old.Delete();
        return (path, $"{png.Length / 1024}KB");
    }

    private static byte[] Shoot(GameObject root, float h, int pw, int ph)
    {
        var cam = Widget.Node("Cam", root.transform, 5).AddComponent<Camera>();
        cam.enabled = false;
        cam.orthographic = true;
        cam.orthographicSize = h / 2f;
        cam.aspect = W / h;
        cam.transform.localPosition = new Vector3(0f, 0f, -50f);
        cam.nearClipPlane = 1f;
        cam.farClipPlane = 100f;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = Ground;
        var rt = RenderTexture.GetTemporary(pw, ph, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default, 4);
        var tex = new Texture2D(pw, ph, TextureFormat.RGB24, false);
        var before = RenderTexture.active;
        try
        {
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture.active = rt;
            tex.ReadPixels(new Rect(0, 0, pw, ph), 0, 0);
            return tex.GetRawTextureData();
        }
        finally
        {
            RenderTexture.active = before;
            cam.targetTexture = null;
            RenderTexture.ReleaseTemporary(rt);
            Object.Destroy(tex);
        }
    }

    private static Color Bright(Color c)
    {
        float l = c.r * 0.3f + c.g * 0.59f + c.b * 0.11f;
        return l < 0.45f ? Color.Lerp(c, Color.white, (0.45f - l) * 1.3f) : c;
    }

    private static string BrightTags(string s) => Regex.Replace(s ?? "", "<color=(#[0-9a-fA-F]{6})[0-9a-fA-F]{0,2}>",
        m => TownOfHostL.Platform.HtmlColor.TryParse(m.Groups[1].Value, out var c) ? $"<color=#{TownOfHostL.Platform.HtmlColor.ToRgb(Bright(c))}>" : m.Value);

    public static void OpenFolder()
    {
        Directory.CreateDirectory(Folder);
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Path.GetFullPath(Folder)) { UseShellExecute = true });
    }
}
