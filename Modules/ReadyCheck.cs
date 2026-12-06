using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

/// <summary>
/// ロビーの準備OK。準備OKの人は名前の前に ◯ が付く (ホストが名前を送るので、MOD の無い人にも見える)。
/// 準備OKにする方法はホストの設定で選ぶ (両方 ON にもできる):
///   ・ロビーの場所 (ReadyByArea) … 部屋の決めた側 (下・上・左・右) に立っている間だけ準備OK。広さも設定で変えられる。
///     MOD を入れた人の画面には、その場所を薄い緑で出す
///   ・コマンド (ReadyByCommand) … /ready で準備OK と取り消しを切り替える (/ready off で取り消し)。試合が始まるか部屋を出るまで続く
/// 全員 (2 人以上) が準備OK になったら、ホストのチャット欄にだけ知らせる。
/// </summary>
/// <remarks>準備OK のアイデアは TownOfHost-Zero から借りた。</remarks>
public static class ReadyCheck
{
    private const string Tag = "ReadyCheck";

    public const int SideBottom = 0, SideTop = 1, SideLeft = 2, SideRight = 3;
    public static readonly string[] Sides = { "ReadyArea.Bottom", "ReadyArea.Top", "ReadyArea.Left", "ReadyArea.Right" };

    // 名前の前の印。本編の字体にある字なので MOD の無い人にも出る
    private const string Mark = "<color=#58e07a>◯</color>";
    private const string MarkWithSpace = Mark + " ";

    /// <summary>今 準備OK の人</summary>
    private static readonly HashSet<byte> ready = new();
    /// <summary>/ready で準備OK にした人</summary>
    private static readonly HashSet<byte> byCommand = new();
    /// <summary>場所で準備OK になっている人 (境目で行ったり来たりしないよう、出る時は少し余分に離れるまで待つ)</summary>
    private static readonly HashSet<byte> inArea = new();
    private static bool announcedAll;

    // ホストが TOHL で、名前を合わせる処理が当たっている間だけ (通常モードは FixedUpdatePatch、本編のかくれんぼのロビーは VanillaHnsHostTools)。
    // MOD の無いホストの部屋では印を付けられないので、場所も出さない
    private static bool Enabled => Options.ReadyCheck != null && Options.ReadyCheck.GetBool()
        && GameStates.IsModHost
        && (TownOfHostL.Core.Modes.PatchBundleSet.Live & (TownOfHostL.Core.Modes.PatchBundles.Standard | TownOfHostL.Core.Modes.PatchBundles.VanillaHideAndSeek)) != 0;
    /// <summary>今の部屋で準備OK が働いているか</summary>
    public static bool Active => Enabled;
    private static bool AreaOn => Enabled && Options.ReadyByArea.GetBool();
    private static bool CommandOn => Enabled && Options.ReadyByCommand.GetBool();

    public static bool IsReady(byte playerId) => ready.Contains(playerId);

    /// <summary>準備OK の人数と部屋の人数に入れる人。GM のホストは遊ばないので、どちらにも入れない (部屋の人数から 1 引く)</summary>
    public static bool Counts(PlayerControl p)
        => p != null && p.Data != null && !p.Data.Disconnected && !TownOfHostL.Core.CustomNetObject.Is(p)
           && !(p.AmOwner && Options.EnableGM != null && Options.EnableGM.GetBool());

    /// <summary>準備OK の人と、数える人 (GM のホストを除く)</summary>
    public static (int ready, int all) Tally()
    {
        var all = Main.AllPlayerControls.Where(Counts).ToList();
        return (all.Count(p => ready.Contains(p.PlayerId)), all.Count);
    }

    public static void OnGameJoined() => Clear();
    public static void OnPlayerLeft(byte playerId)
    {
        ready.Remove(playerId);
        byCommand.Remove(playerId);
        inArea.Remove(playerId);
    }
    private static void Clear()
    {
        ready.Clear();
        byCommand.Clear();
        inArea.Clear();
        announcedAll = false;
        readyCountdown = false;
        waitForChange = false;
    }

    // =====================================================================
    //  名前の印
    // =====================================================================
    /// <summary>準備OK の人の名前に印を付ける (DevTag.Decorate から呼ぶ)</summary>
    public static string Decorate(PlayerControl pc, string name)
        => pc != null && name != null && ready.Contains(pc.PlayerId) && GameStates.IsLobby ? MarkWithSpace + name : name;

    /// <summary>名前から印を外す (DevTag.Strip から呼ぶ)</summary>
    public static string Strip(string name)
        => name != null && name.Contains(Mark, StringComparison.Ordinal) ? name.Replace(MarkWithSpace, "").Replace(Mark, "") : name;

    // =====================================================================
    //  部屋の場所
    // =====================================================================
    /// <summary>ロビーの部屋の広さ (壁の当たり判定を合わせた四角)</summary>
    private static Rect? roomRect;
    private static IntPtr roomOf;

    private static Rect? RoomRect()
    {
        var lobby = LobbyBehaviour.Instance;
        if (lobby == null) return null;
        if (roomRect.HasValue && roomOf == lobby.Pointer) return roomRect;
        Bounds? b = null;
        foreach (var col in lobby.GetComponentsInChildren<Collider2D>(true))
        {
            if (col == null || col.isTrigger) continue;
            if (b == null) b = col.bounds;
            else { var x = b.Value; x.Encapsulate(col.bounds); b = x; }
        }
        if (b == null) return null;
        var v = b.Value;
        // 壁の当たり判定は部屋より少し外まであるので、内側へ少し寄せる
        const float inset = 0.3f;
        roomRect = Rect.MinMaxRect(v.min.x + inset, v.min.y + inset, v.max.x - inset, v.max.y - inset);
        roomOf = lobby.Pointer;
        Logger.Info($"ロビーの広さ: {roomRect}", Tag);
        return roomRect;
    }

    /// <summary>準備OK の場所 (部屋の決めた側の帯)</summary>
    public static Rect? AreaRect()
    {
        var r = RoomRect();
        if (r == null) return null;
        var room = r.Value;
        float f = Mathf.Clamp(Options.ReadyAreaSize.GetFloat(), 10f, 60f) / 100f;
        return Options.ReadyAreaSide.GetValue() switch
        {
            SideTop => Rect.MinMaxRect(room.xMin, room.yMax - room.height * f, room.xMax, room.yMax),
            SideLeft => Rect.MinMaxRect(room.xMin, room.yMin, room.xMin + room.width * f, room.yMax),
            SideRight => Rect.MinMaxRect(room.xMax - room.width * f, room.yMin, room.xMax, room.yMax),
            _ => Rect.MinMaxRect(room.xMin, room.yMin, room.xMax, room.yMin + room.height * f),
        };
    }

    /// <summary>当たりを見る四角。壁際に立っても外れないよう、部屋の壁の側 (内側の境目以外の 3 辺) を外へ広げる</summary>
    private static Rect HitRect(Rect a)
    {
        const float o = 1f;
        return Options.ReadyAreaSide.GetValue() switch
        {
            SideTop => Rect.MinMaxRect(a.xMin - o, a.yMin, a.xMax + o, a.yMax + o),
            SideLeft => Rect.MinMaxRect(a.xMin - o, a.yMin - o, a.xMax, a.yMax + o),
            SideRight => Rect.MinMaxRect(a.xMin, a.yMin - o, a.xMax + o, a.yMax + o),
            _ => Rect.MinMaxRect(a.xMin - o, a.yMin - o, a.xMax + o, a.yMax),
        };
    }

    /// <summary>場所の四角の内側へどれだけ入っているか (正なら中・負なら外までの距離)</summary>
    private static float Depth(Rect area, Vector2 p)
        => Mathf.Min(Mathf.Min(p.x - area.xMin, area.xMax - p.x), Mathf.Min(p.y - area.yMin, area.yMax - p.y));

    // =====================================================================
    //  ホスト: 0.5 秒ごとに数え直す (名前を送る DevTag.UpdateGuests の前に呼ぶ)
    // =====================================================================
    public static void Update()
    {
        if (!AmongUsClient.Instance || !AmongUsClient.Instance.AmHost) return;
        if (!GameStates.IsLobby || AmongUsClient.Instance.IsGameStarted || !Enabled)
        {
            if (ready.Count > 0 || byCommand.Count > 0 || inArea.Count > 0) Clear();
            return;
        }
        if (!CommandOn) byCommand.Clear();
        inArea.RemoveWhere(id => Utils.GetPlayerById(id) == null);
        var area = AreaOn ? AreaRect() : null;
        if (area == null) inArea.Clear();
        else
        {
            foreach (var pc in Main.AllPlayerControls)
            {
                if (pc == null || pc.Data == null || pc.Data.Disconnected) continue;
                float d = Depth(HitRect(area.Value), pc.GetTruePosition());
                if (d > 0.1f) inArea.Add(pc.PlayerId);
                else if (d < -0.25f) inArea.Remove(pc.PlayerId);
            }
        }

        ready.Clear();
        ready.UnionWith(inArea);
        ready.UnionWith(byCommand);
        ready.RemoveWhere(id => Utils.GetPlayerById(id) == null);

        // 全員が準備OK になったら、ホストにだけ知らせる (誰かが外れたら、また知らせられるようにする)
        // GM のホストは遊ばないので、準備OK の数にも人数にも入れない
        var all = Main.AllPlayerControls.Where(Counts).ToList();
        bool everyone = all.Count >= 2 && all.All(p => ready.Contains(p.PlayerId));
        if (everyone && !announcedAll) HostNote.Post(string.Format(GetString("Ready.AllReady"), all.Count));
        announcedAll = everyone;
#if DEBUG
        // 1 人で試すための差し替え (DevBridge の readyauto)
        if (DebugEveryone.HasValue) { UpdateAutoStart(DebugEveryone.Value, DebugCount); return; }
#endif
        UpdateAutoStart(everyone, all.Count);
    }
#if DEBUG
    public static bool? DebugEveryone;
    public static int DebugCount;
#endif

    // =====================================================================
    //  全員が準備OK で開始 (ReadyAutoStart)
    // =====================================================================
    /// <summary>準備OK で始めた秒読みの最中か</summary>
    private static bool readyCountdown;
    /// <summary>ホストが秒読みを取り消した。誰かが準備OK を外すまで、また始めない</summary>
    private static bool waitForChange;

    private static void UpdateAutoStart(bool everyone, int count)
    {
        if (!everyone) waitForChange = false;
        if (Options.ReadyAutoStart == null || !Options.ReadyAutoStart.GetBool() || !GameStartManager.InstanceExists)
        {
            readyCountdown = false;
            return;
        }
        var gsm = GameStartManager.Instance;
        bool counting = gsm.startState == GameStartManager.StartingStates.Countdown;

        if (readyCountdown)
        {
            if (!counting)
            {
                // 秒読みが本編か ホストの取り消しで止まった。全員そろったままなら、外れる人が出るまで待つ
                readyCountdown = false;
                if (everyone) waitForChange = true;
                return;
            }
            if (!everyone)
            {
                readyCountdown = false;
                gsm.ResetStartState();
                Utils.SendMessage(GetString("Ready.AutoStartCanceled"), byte.MaxValue, Utils.ColorString(new Color32(88, 224, 122, 255), GetString("ReadyCheck")));
            }
            return;
        }

        if (!everyone || waitForChange || counting || count < Options.ReadyAutoStartMinPlayers.GetInt()) return;
        if (gsm.startState != GameStartManager.StartingStates.NotStarting) return;

        int delay = Options.ReadyAutoStartDelay.GetInt();
        // 秒読みへ直接入るので、開始ボタンと同じ準備 (止める検査・ランダムマップ・マップ投票・試合の設定) をここで通す。
        // 止める検査に当たったら、誰かが準備OK を外すまで試し直さない (知らせを 0.5 秒ごとに繰り返さない)
        // 本編のかくれんぼは通常モードの準備 (役職の数・キルクールの検査・試合の設定の写し) を通さず、本編のまま始める
        if (!TownOfHostL.Core.VanillaHideAndSeek.IsSuspended && !GameStartManagerPatch.GameStartManagerBeginGamePatch.PrepareStart()) { waitForChange = true; return; }
        Logger.Info($"全員 ({count} 人) が準備OK なので {delay} 秒後に始める", Tag);
        gsm.countDownTimer = delay;
        gsm.startState = GameStartManager.StartingStates.Countdown;
        readyCountdown = true;
        Utils.SendMessage(string.Format(GetString("Ready.AutoStart"), count, delay), byte.MaxValue, Utils.ColorString(new Color32(88, 224, 122, 255), GetString("ReadyCheck")));
    }

    // =====================================================================
    //  /ready
    // =====================================================================
    public static void Command(ChatCommandContext c)
    {
        var pc = c.Player;
        if (pc == null) return;
        void Reply(string text)
        {
            if (pc.AmOwner) HostNote.Post(text);
            else Utils.SendMessage(text, pc.PlayerId, GetString("Ready.Header"));
        }
        if (!GameStates.IsLobby) { Reply(GetString("Ready.LobbyOnly")); return; }
        if (!Enabled) { Reply(GetString("Ready.Disabled")); return; }
        if (!CommandOn)
        {
            Reply(AreaOn ? string.Format(GetString("Ready.CommandOffUseArea"), GetString(Sides[Math.Clamp(Options.ReadyAreaSide.GetValue(), 0, 3)])) : GetString("Ready.Disabled"));
            return;
        }
        var arg = c.Arg(1).ToLowerInvariant();
        bool want = arg is "off" or "no" or "x" or "取り消し" ? false : arg is "on" or "ok" ? true : !byCommand.Contains(pc.PlayerId);
        if (want) byCommand.Add(pc.PlayerId); else byCommand.Remove(pc.PlayerId);
        Update();
        Reply(GetString(want ? "Ready.On" : (inArea.Contains(pc.PlayerId) ? "Ready.OffButInArea" : "Ready.Off")));
    }

    // =====================================================================
    //  場所を見せる (MOD を入れた人の画面だけ)
    // =====================================================================
    private const string AreaObjectName = "TOHL_ReadyArea";
    private static Sprite square;

    private static Sprite Square()
    {
        if (square != null) return square;
        var tex = new Texture2D(4, 4) { filterMode = FilterMode.Point };
        var px = new Color[16];
        for (int i = 0; i < px.Length; i++) px[i] = Color.white;
        tex.SetPixels(px);
        tex.Apply();
        square = Sprite.Create(tex, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f), 4f);
        square.hideFlags |= HideFlags.HideAndDontSave;
        tex.hideFlags |= HideFlags.HideAndDontSave;
        return square;
    }

    private const string LabelObjectName = "TOHL_ReadyAreaLabel";

    /// <summary>場所の真ん中に出す字 (Mod の人の画面だけ)</summary>
    public static string AreaLabel => $"<b><color=#7dffa0>{GetString("ReadyArea.Label")}</color></b>";

    private static void DrawLabel(LobbyBehaviour lobby, Rect? area)
    {
        var tr = lobby.transform.Find(LabelObjectName);
        if (area == null)
        {
            if (tr != null && tr.gameObject.activeSelf) tr.gameObject.SetActive(false);
            return;
        }
        TMPro.TextMeshPro tmp;
        if (tr == null)
        {
            var src = PlayerControl.LocalPlayer ? PlayerControl.LocalPlayer.cosmetics?.nameText : null;
            if (src == null) return;
            tmp = UnityEngine.Object.Instantiate(src, lobby.transform);
            for (int i = tmp.transform.childCount - 1; i >= 0; i--)
                UnityEngine.Object.Destroy(tmp.transform.GetChild(i).gameObject);
            tmp.gameObject.name = LabelObjectName;
            tmp.transform.localScale = Vector3.one;
            tr = tmp.transform;
        }
        else tmp = tr.GetComponent<TMPro.TextMeshPro>();
        if (tmp == null) return;
        if (!tr.gameObject.activeSelf) tr.gameObject.SetActive(true);
        var a = area.Value;
        tr.position = new Vector3(a.center.x, a.center.y, 0.45f);
        var text = AreaLabel;
        if (tmp.text != text) tmp.text = text;
    }

    private static void DrawArea(LobbyBehaviour lobby)
    {
        var tr = lobby.transform.Find(AreaObjectName);
        var area = AreaOn ? AreaRect() : null;
        DrawLabel(lobby, area);
        if (area == null)
        {
            if (tr != null && tr.gameObject.activeSelf) tr.gameObject.SetActive(false);
            return;
        }
        SpriteRenderer fill, edge;
        if (tr == null)
        {
            var go = new GameObject(AreaObjectName);
            go.transform.SetParent(lobby.transform, false);
            fill = go.AddComponent<SpriteRenderer>();
            fill.sprite = Square();
            fill.color = new Color(0.35f, 0.88f, 0.48f, 0.16f);
            var e = new GameObject("Edge");
            e.transform.SetParent(go.transform, false);
            edge = e.AddComponent<SpriteRenderer>();
            edge.sprite = Square();
            edge.color = new Color(0.35f, 0.88f, 0.48f, 0.55f);
            tr = go.transform;
        }
        else
        {
            fill = tr.GetComponent<SpriteRenderer>();
            edge = tr.Find("Edge")?.GetComponent<SpriteRenderer>();
        }
        if (!tr.gameObject.activeSelf) tr.gameObject.SetActive(true);
        var a = area.Value;
        // 床より手前・人より奥 (人の z は y/1000 ぐらい)
        tr.position = new Vector3(a.center.x, a.center.y, 0.5f);
        tr.localScale = new Vector3(a.width, a.height, 1f);
        if (edge != null)
        {
            // 部屋の内側の境目に細い線を引く
            const float t = 0.05f;
            var side = Options.ReadyAreaSide.GetValue();
            bool horizontal = side is SideBottom or SideTop;
            float sign = side is SideBottom or SideLeft ? 0.5f : -0.5f;
            edge.transform.localPosition = horizontal ? new Vector3(0f, sign, -0.01f) : new Vector3(sign, 0f, -0.01f);
            edge.transform.localScale = horizontal ? new Vector3(1f, t / Mathf.Max(a.height, 0.01f), 1f) : new Vector3(t / Mathf.Max(a.width, 0.01f), 1f, 1f);
        }
        _ = fill;
    }

    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
    [HarmonyPatch(typeof(LobbyBehaviour), nameof(LobbyBehaviour.Update))]
    static class LobbyUpdatePatch
    {
        static float next;
        public static void Postfix(LobbyBehaviour __instance)
        {
            if (Time.time < next) return;
            next = Time.time + 0.25f;
            try { DrawArea(__instance); }
            catch (Exception e) { Logger.Exception(e, Tag); }
        }
    }
}
