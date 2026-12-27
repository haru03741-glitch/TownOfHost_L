// 会議の画面の部品を複製してボタンを作るやり方は https://github.com/hamodayo/TownOfHost-hamo の Modules/GuesserUi.cs
// (元は SuperNewRoles。どちらも GPL-3.0) に合わせている
using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Hazel;
using TMPro;
using TownOfHostL.Core.Modes;
using TownOfHostL.Roles.AddOns.Common;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Class;
using UnityEngine;
using static TownOfHostL.Translator;
using Object = UnityEngine.Object;

namespace TownOfHostL.Modules;

/// <summary>
/// ゲッサーの照準。TOHL を入れているゲッサーは、会議で相手のキャラクターに出る照準を押し、役職を選んで撃てる (ゲッサーの設定で ON/OFF)。
/// 撃てるか・当たりかはホストが決める (<see cref="GuessCommand.Fire"/>。/bt と同じ所) ので、回数や撃てない相手の決まりは変わらない
/// </summary>
public static class GuessSight
{
    // ---- ホスト: 今撃てる人に、照準を出してよいと知らせる ----

    private static readonly Dictionary<byte, (bool on, float at)> told = new();
    private static float nextTell;
    // 知らせは届かないことがあるので、撃てる間は間を空けて送り直す
    private const float TellAgain = 5f;

    private static bool CanUse(PlayerControl pc)
    {
        if (pc == null || pc.Data == null || pc.Data.Disconnected || !pc.IsAlive() || !SelfVoteManager.Canuseability()) return false;
        // 属性は、出現率が 0% でもほかの役職や設定から付くことがあるので、親を見ずに設定の値だけを見る
        return pc.GetRoleClass() is VoteGuesser { CanSightGuess: true } || (Guesser.Sight?.CurrentValue is > 0 && GuessCommand.AddonReady(pc));
    }

    private static void Tell()
    {
        if (Time.time < nextTell) return;
        nextTell = Time.time + 0.5f;
        foreach (var pc in Main.AllPlayerControls)
        {
            if (pc == null || (!pc.AmOwner && !Net.ModClientSync.IsPeer(pc.OwnerId))) continue;
            bool on = CanUse(pc);
            if (pc.AmOwner) { Set(on); continue; }
            bool known = told.TryGetValue(pc.PlayerId, out var last);
            if (known ? last.on == on && (!on || Time.time - last.at < TellAgain) : !on) continue;
            told[pc.PlayerId] = (on, Time.time);
            ClientEffects.TellGuessSight(pc, on);
        }
    }

    /// <summary>ホストが受ける: 客が照準で撃った</summary>
    internal static void Receive(PlayerControl pc, MessageReader reader)
    {
        try
        {
            var client = AmongUsClient.Instance;
            if (!client || !client.AmHost || !pc || !Net.ModClientSync.IsPeer(pc.OwnerId)) return;
            byte target = reader.ReadByte();
            HostShoot(pc, target, (CustomRoles)reader.ReadPackedInt32());
        }
        catch (Exception ex) { Logger.Warn($"照準の電文を読めない: {ex.Message}", "GuessSight"); }
    }

    private static void HostShoot(PlayerControl pc, byte targetId, CustomRoles role)
    {
        var target = Utils.GetPlayerById(targetId);
        if (target == null || !Enum.IsDefined(typeof(CustomRoles), role) || !CanUse(pc)) return;
        Logger.Info($"{pc.GetNameWithRole().RemoveHtmlTags()} が照準で {target.GetNameWithRole().RemoveHtmlTags()} を {role} として撃つ", "GuessSight");
        GuessCommand.Fire(pc, target, role, sight: true);
        nextTell = 0f;
    }

    // ---- 撃つ人の画面 ----

    private const int Columns = 5, PerPage = 40;
    private static readonly CustomRoleTypes[] Teams = { CustomRoleTypes.Crewmate, CustomRoleTypes.Impostor, CustomRoleTypes.Madmate, CustomRoleTypes.Neutral };
    private static readonly Dictionary<byte, GameObject> sights = new();
    private static bool enabled;
    private static float nextCheck;
    private static GameObject panel;
    private static Sprite icon;

    internal static void Set(bool on)
    {
        if (enabled == on) return;
        enabled = on;
        nextCheck = 0f;
        if (!on) Clear();
        Logger.Info(on ? "照準を出す" : "照準を消す", "GuessSight");
    }

    private static void Clear()
    {
        Close();
        foreach (var go in sights.Values) if (go) Object.Destroy(go);
        sights.Clear();
    }

    internal static void Reset()
    {
        enabled = false;
        told.Clear();
        nextTell = nextMark = 0f;
        deadSince.Clear();
        Clear();
    }

    private static bool Usable(MeetingHud hud)
        => PlayerControl.LocalPlayer && PlayerControl.LocalPlayer.Data is { IsDead: false }
            && hud.state is MeetingHud.MeetingStates.Discussion or MeetingHud.MeetingStates.NotVoted or MeetingHud.MeetingStates.Voted;

    internal static void Update(MeetingHud hud)
    {
        if (AmongUsClient.Instance.AmHost) Tell();
        else if (Net.ModClientSync.IsLinked) MarkDead(hud);
        if (!enabled) return;
        bool usable = Usable(hud);
        if (panel && (!usable || Input.GetKeyDown(KeyCode.Escape))) Close();
        if (Time.time < nextCheck) return;
        nextCheck = Time.time + 0.2f;
        foreach (var pva in hud.playerStates)
        {
            if (pva == null || pva.PlayerId == PlayerControl.LocalPlayer.PlayerId) continue;
            sights.TryGetValue(pva.PlayerId, out var go);
            // 本編の客は会議中の死で投票欄が変わらないので、その人の生死も見る
            bool show = usable && !pva.AmDead && GameData.Instance.GetPlayerById(pva.PlayerId) is { IsDead: false, Disconnected: false };
            if (!go) { if (show) sights[pva.PlayerId] = MakeSight(hud, pva); }
            else if (go.activeSelf != show) go.SetActive(show);
        }
    }

    // 本編の客は、会議中に死んだ人の投票欄を変えない (生死は会議の始まりに決まる)。TOHL を入れた客の画面には × を付ける。
    // 会議の締めの暗転対策でいっとき死亡扱いが届くことがあるので、投票の間に続けて死亡だった時だけ
    private static readonly Dictionary<byte, float> deadSince = new();
    private static float nextMark;

    private static void MarkDead(MeetingHud hud)
    {
        if (Time.time < nextMark) return;
        nextMark = Time.time + 0.25f;
        if (hud.state is not (MeetingHud.MeetingStates.Discussion or MeetingHud.MeetingStates.NotVoted or MeetingHud.MeetingStates.Voted)) { deadSince.Clear(); return; }
        foreach (var pva in hud.playerStates)
        {
            if (pva == null || pva.AmDead) continue;
            if (GameData.Instance.GetPlayerById(pva.PlayerId) is not { IsDead: true }) { deadSince.Remove(pva.PlayerId); continue; }
            if (!deadSince.TryGetValue(pva.PlayerId, out var since)) { deadSince[pva.PlayerId] = Time.time; continue; }
            if (Time.time - since < 0.6f) continue;
            deadSince.Remove(pva.PlayerId);
            pva.AmDead = true;
            pva.Overlay.gameObject.SetActive(true);
            pva.Overlay.color = Color.white;
            pva.XMark.gameObject.SetActive(true);
            pva.XMark.transform.localScale = Vector3.one;
        }
    }

    private static GameObject MakeSight(MeetingHud hud, PlayerVoteArea pva)
    {
        var go = new GameObject("Tohl_GuessSight") { layer = pva.gameObject.layer };
        go.transform.SetParent(pva.transform, false);
        go.transform.localPosition = new Vector3(-0.95f, 0.03f, -1.3f);
        var sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = Icon;
        if (pva.Background is { } back)
        {
            sr.sortingLayerID = back.sortingLayerID;
            sr.sortingOrder = back.sortingOrder + 50;
            sr.maskInteraction = back.maskInteraction;
        }
        go.AddComponent<BoxCollider2D>().size = new Vector2(0.62f, 0.62f);
        byte id = pva.PlayerId;
        var button = go.AddComponent<PassiveButton>();
        button.OnClick = new();
        button.OnMouseOver = new();
        button.OnMouseOut = new();
        button.OnClick.AddListener((Action)(() => Open(hud, id)));
        button.OnMouseOver.AddListener((Action)(() => sr.color = new Color(1f, 0.75f, 0.75f)));
        button.OnMouseOut.AddListener((Action)(() => sr.color = Color.white));
        return go;
    }

    // 照準の絵。まん中が抜けた赤い丸と十字に、白いふち (塗りつぶしだけ)
    private static Sprite Icon
    {
        get
        {
            if (icon) return icon;
            const int n = 96;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float u = (x + .5f) / n * 2f - 1f, v = (y + .5f) / n * 2f - 1f, d = Mathf.Sqrt(u * u + v * v), line = Mathf.Min(Mathf.Abs(u), Mathf.Abs(v)), far = Mathf.Max(Mathf.Abs(u), Mathf.Abs(v));
                    // 形までの距離 (マイナスが内側): 丸・十字・まん中の点
                    float e = Mathf.Min(Mathf.Abs(d - .62f) - .07f, Mathf.Min(Mathf.Max(line - .055f, Mathf.Max(.28f - far, far - .90f)), d - .08f));
                    float red = Mathf.Clamp01(.5f - e * n / 2f), all = Mathf.Clamp01(.5f - (e - .07f) * n / 2f);
                    px[y * n + x] = new Color32((byte)Mathf.Lerp(255, 226, red), (byte)Mathf.Lerp(255, 24, red), (byte)Mathf.Lerp(255, 30, red), (byte)(all * 255f));
                }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            icon = Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(.5f, .5f), n / 0.62f);
            icon.hideFlags |= HideFlags.HideAndDontSave;
            return icon;
        }
    }

    private static void ShowCards(bool on)
    {
        if (!MeetingHud.Instance) return;
        foreach (var pva in MeetingHud.Instance.playerStates)
            if (pva != null && pva.gameObject.activeSelf != on) pva.gameObject.SetActive(on);
    }

    private static void Close()
    {
        if (!panel) { panel = null; return; }
        Object.Destroy(panel);
        panel = null;
        ShowCards(true);
    }

    private sealed class Card
    {
        public GameObject Root;
        public SpriteRenderer Back;
        public TextMeshPro Label;
        public Vector3 LabelScale;
        public PassiveButton Button;

        public void Text(string text)
        {
            Label.text = text;
            // 長い名前は、札に収まるまで小さくする
            Label.transform.localScale = LabelScale * (1.6f * Mathf.Min(1f, 7f / Mathf.Max(7, text.RemoveHtmlTags().Length)));
        }
    }

    // 投票の札の背景を複製して、小さなボタンにする
    private static Card MakeCard(Transform parent, PlayerVoteArea sample, Vector3 pos, Vector2 scale, string text, Action click)
    {
        var holder = new GameObject("Tohl_GuessCard").transform;
        holder.SetParent(parent, false);
        holder.localPosition = pos;
        holder.localScale = new Vector3(scale.x, scale.y, 1f);
        var body = Object.Instantiate(sample.transform.Find("votePlayerBase"), holder);
        body.Find("ControllerHighlight")?.gameObject.SetActive(false);
        if (sample.transform.Find("MaskArea") is { } mask) Object.Instantiate(mask, holder);
        var label = Object.Instantiate(sample.NameText, body);
        label.alignment = TextAlignmentOptions.Center;
        label.enableWordWrapping = false;
        label.color = Color.white;
        label.transform.localPosition = new Vector3(0f, 0f, label.transform.localPosition.z);
        var button = body.GetComponent<PassiveButton>();
        button.OnClick = new();
        button.ClickSound = null;
        button.OnClick.AddListener(click);
        var card = new Card { Root = holder.gameObject, Back = body.GetComponent<SpriteRenderer>(), Label = label, LabelScale = label.transform.localScale, Button = button };
        card.Text(text);
        return card;
    }

    private static Color TeamColor(CustomRoleTypes team) => team switch
    {
        CustomRoleTypes.Impostor => Palette.ImpostorRed,
        CustomRoleTypes.Madmate => new Color(1f, 0.36f, 0f),
        CustomRoleTypes.Neutral => new Color(0.95f, 0.85f, 0.35f),
        _ => new Color(0.55f, 0.85f, 1f),
    };

    private static void Open(MeetingHud hud, byte targetId)
    {
        if (!enabled || panel || !hud || !Usable(hud) || hud.playerStates.Length == 0) return;
        var target = Utils.GetPlayerById(targetId);
        if (target == null || target.Data == null || target.Data.IsDead) return;
        var phone = hud.transform.Find("MeetingContents/PhoneUI");
        if (phone == null) { Logger.Warn("会議の画面の枠が見つからない", "GuessSight"); return; }

        var byTeam = Teams.ToDictionary(t => t, _ => new List<CustomRoles>());
        foreach (var role in VoteGuesser.GuessRoles(withVanilla: true))
            byTeam[Array.IndexOf(Teams, role.GetCustomRoleTypes()) >= 0 ? role.GetCustomRoleTypes() : CustomRoleTypes.Neutral].Add(role);

        var sample = hud.playerStates[0];
        var box = Object.Instantiate(phone, hud.transform);
        box.localPosition = new Vector3(0f, 0f, -200f);
        panel = box.gameObject;
        ShowCards(false);

        var team = CustomRoleTypes.Crewmate;
        int page = 0;
        var picked = CustomRoles.NotAssigned;
        var name = Utils.ColorString(Palette.PlayerColors[target.Data.DefaultOutfit.ColorId], target.GetRealName(isMeeting: true).RemoveHtmlTags());

        var title = Object.Instantiate(sample.NameText, box);
        title.alignment = TextAlignmentOptions.Center;
        title.enableWordWrapping = false;
        title.color = Color.white;
        title.transform.localPosition = new Vector3(-0.6f, -2.2f, -200f);

        void Shoot()
        {
            if (picked == CustomRoles.NotAssigned) return;
            var role = picked;
            Close();
            Send(targetId, role);
        }

        Card[] tabs = null, cards = null;
        Card prev = null, next = null, shoot = null;
        var exit = MakeCard(box, sample, new Vector3(3.2f, 2.225f, -200f), new Vector2(0.25f, 0.9f), "", Close);
        var cross = sample.Buttons ? sample.Buttons.transform.Find("CancelButton")?.GetComponent<SpriteRenderer>() : null;
        if (cross) exit.Back.sprite = cross.sprite; else exit.Text("×");
        tabs = Teams.Select((t, i) => MakeCard(box, sample, new Vector3(-3.2f + i * 1.55f, 2.225f, -200f), new Vector2(0.5f, 0.55f),
            Utils.ColorString(TeamColor(t), GetString("GuessSight.Team" + t)), () => { team = t; page = 0; Refresh(); })).ToArray();
        prev = MakeCard(box, sample, new Vector3(-3.47f, -2.2f, -200f), new Vector2(0.55f, 0.55f), GetString("GuessSight.Prev"), () => { page--; Refresh(); });
        next = MakeCard(box, sample, new Vector3(3.53f, -2.2f, -200f), new Vector2(0.55f, 0.55f), GetString("GuessSight.Next"), () => { page++; Refresh(); });
        shoot = MakeCard(box, sample, new Vector3(1.78f, -2.2f, -200f), new Vector2(0.55f, 0.55f), Utils.ColorString(new Color(1f, 0.25f, 0.25f), GetString("GuessSight.Shoot")), Shoot);
        // 役職の札は 1 ページ分だけ作って使い回す (全部の役職を ON にした部屋でも重くならないように)
        cards = new Card[Math.Min(PerPage, byTeam.Values.Max(l => l.Count))];
        for (int i = 0; i < cards.Length; i++)
        {
            int slot = i;
            cards[i] = MakeCard(box, sample, new Vector3(-3.47f + 1.75f * (i % Columns), 1.5f - 0.45f * (i / Columns), -200f), new Vector2(0.55f, 0.55f), "", () =>
            {
                int at = page * PerPage + slot;
                if (at >= byTeam[team].Count) return;
                // 選んである役職をもう 1 度押しても撃てる
                if (picked == byTeam[team][at]) { Shoot(); return; }
                picked = byTeam[team][at];
                Refresh();
            });
        }

        void Refresh()
        {
            var list = byTeam[team];
            page = Mathf.Clamp(page, 0, Mathf.Max(0, (list.Count - 1) / PerPage));
            for (int i = 0; i < cards.Length; i++)
            {
                int at = page * PerPage + i;
                bool show = at < list.Count;
                cards[i].Root.SetActive(show);
                if (!show) continue;
                cards[i].Text(Utils.ColorString(Utils.GetRoleColor(list[at]).ToReadableColor(), Utils.GetRoleName(list[at])));
                cards[i].Back.color = list[at] == picked ? new Color(1f, 0.35f, 0.35f) : Color.white;
            }
            for (int i = 0; i < tabs.Length; i++) tabs[i].Back.color = Teams[i] == team ? Color.white : new Color(1f, 1f, 1f, byTeam[Teams[i]].Count == 0 ? 0.15f : 0.4f);
            prev.Root.SetActive(page > 0);
            next.Root.SetActive((page + 1) * PerPage < list.Count);
            shoot.Root.SetActive(picked != CustomRoles.NotAssigned);
            title.text = string.Format(GetString("GuessSight.Target"), name) + (picked != CustomRoles.NotAssigned ? "  " + Utils.ColorString(Utils.GetRoleColor(picked).ToReadableColor(), Utils.GetRoleName(picked)) : "");
        }

        box.localScale *= 0.75f;
        Refresh();
    }

    private static void Send(byte targetId, CustomRoles role)
    {
        var client = AmongUsClient.Instance;
        var me = PlayerControl.LocalPlayer;
        if (client.AmHost) { HostShoot(me, targetId, role); return; }
        if (!Net.ModClientSync.IsLinked) return;
        var w = client.StartRpcImmediately(me.NetId, (byte)CustomRPC.GuessSightShot, SendOption.Reliable, client.HostId);
        w.Write(targetId);
        w.WritePacked((int)role);
        client.FinishRpcImmediately(w);
    }

    [HarmonyPatch(typeof(MeetingHud), nameof(MeetingHud.Start)), PatchBundle(PatchBundles.Core)]
    private static class StartPatch { private static void Postfix() => Reset(); }

    [HarmonyPatch(typeof(MeetingHud), nameof(MeetingHud.OnDestroy)), PatchBundle(PatchBundles.Core)]
    private static class DestroyPatch { private static void Postfix() => Reset(); }

    [HarmonyPatch(typeof(MeetingHud), nameof(MeetingHud.Update)), PatchBundle(PatchBundles.Core)]
    private static class UpdatePatch
    {
        private static void Postfix(MeetingHud __instance)
        {
            try { Update(__instance); }
            catch (Exception ex) { Logger.Exception(ex, "GuessSight"); Reset(); }
        }
    }
}
