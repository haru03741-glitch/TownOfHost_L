using System;
using System.Collections.Generic;
using System.Text;
using AmongUs.GameOptions;
using Hazel;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using TownOfHostL.Attributes;
using TownOfHostL.Roles.Core;
using UnityEngine;

namespace TownOfHostL.Modules;

/// <summary>
/// クルーのイントロの後に、MOD なしのクライアントの画面を少しの間だけ黒いままにして、本当の役職を出す (ホストのみ・設定)。
///
/// 黒い膜も文字も、本人の画面の本人の名前。名前に画面を覆う大きさの黒い四角と、その上に重なる文を入れる。
/// 四角と文のフォントが違うと別の部品になり、文が四角の下へ潜るので、同じフォントを指定する。
/// ほかの人の名前は四角の上に出ることがあるので、その間だけその客の画面で空にする。
///
/// 視界の外の影は名前より上に描かれる。影は死ぬと消え生き返ると出るので、役職を幽霊にして、生死だけ先に戻してから
/// 役職をクルーメイトへ戻す (生き返りの処理を通らないので影が消えたままになる)。終わりは死んだことにしてから役職を送り、
/// 生き返りの処理を通して影を出す。どちらも 1 つの包みで送るので、客は同じフレームで処理する。
/// タスクの欄は、その間だけその客のタスクを空にして隠す (対象の役職のタスクは偽物)。
/// </summary>
public static class IntroRolePage
{
    private const string Tag = nameof(IntroRolePage);

    // 役職を送ってからの秒数。客のイントロは約 8.5 秒で終わるので、人数が多くてもそれまでに仕込み終える
    private const float ShowAt = 5.6f;
    private const float NamesAt = 0.3f;
    // 役職を送ってから、3 枚目を終えて本当の基底を送るまで
    private const float EndAt = 11f;
    // 何人もいる時に、送りが同じ時に集まらないようにずらす秒数。
    // 仕込みは 14 人でも客のイントロが終わるまで (約 8.5 秒) に収め、後に予定の無い終わりは広めに空ける
    private const float Stagger = 0.15f;
    private const float EndStagger = 0.25f;
    // 予定が詰まった時 (ホストが固まった後など) でも、前の送りから空ける秒数
    private const float SendGap = 0.07f;
    private const float EndGap = 0.2f;
    // 着替えを待たせる長さの上限 (最初の人の役職を送ってからの秒数)
    private const float MaxOutfitHold = 25f;
    // 終わりを送れない間 (会議など) に、次に見るまでの秒数
    private const float RetryGap = 0.25f;
    // 名前が戻された時に、もう 1 回出し直すまでの秒数
    private const float ResendGap = 0.3f;

    // 四角の大きさ (%)。文を持ち上げる量 (Compose の em) は、この大きさの時に文が画面の真ん中へ来る値
    private const int CoverSize = 12000;
    private const string FontName = "NotoSansJP-Regular SDF";
    // 名前に載せてよい長さ (UTF-8)。公式サーバーで通る 1 つの包みの上限より十分短く置く
    private const int MaxNameBytes = 600;
    // 終わりの包みに載せる名前の長さ。包みが分割されると順番が崩れるので短く置く (長い名前は後から出し直す)
    private const int MaxEndNameBytes = 350;
    private const string BlankName = "<size=0>.";

    private static OptionItem Enabled;
    private static readonly HashSet<byte> planned = new();
    private static readonly HashSet<byte> showing = new();
    // 役職の画面が読む前に仕込みが届いてもよいよう、影を消した後も自分の役職のままにする人
    private static readonly HashSet<byte> keepRole = new();
    private static readonly HashSet<byte> resending = new();
    private static int plannedCount;
    private static float plannedAt;
    // 予定の時刻の順 (同じなら入れた順)。1 フレームに 1 つまで、前の送りから間を空けて送る
    private static readonly List<(float due, float gap, Action run)> jobs = new();
    private static float nextJobAt;
    private static bool holding;
    private static int generation;

    public static void SetupCustomOption()
    {
        Enabled = StringOptionItem.Create("IntroRolePage", new string[] { "ColoredOff", "IntroRolePage.Some", "IntroRolePage.Everyone" }, 2, TabGroup.ModMainSettings, false)
            .SetColor(Palette.CrewmateBlue)
            .SetGameMode(CustomGameMode.Standard);
    }

    [GameModuleInitializer]
    public static void Init()
    {
        planned.Clear();
        showing.Clear();
        keepRole.Clear();
        resending.Clear();
        plannedCount = 0;
        plannedAt = 0f;
        jobs.Clear();
        nextJobAt = 0f;
        holding = false;
        generation++;
    }

    /// <summary>この人の 3 枚目が予定されているか、出ている</summary>
    public static bool IsPlanned(byte playerId) => planned.Contains(playerId);

    /// <summary>まだ終わっていない 3 枚目があるか</summary>
    public static bool AnyPlanned => planned.Count > 0;

    /// <summary>この人の画面の名前を、3 枚目が使っている間か</summary>
    public static bool HoldsNames(byte seerId) => showing.Contains(seerId) && GameStates.IsInGame && !GameStates.IsMeeting;

    /// <summary>全員宛ての着替えを待たせる間か</summary>
    public static bool HoldsOutfits
        => showing.Count > 0 && GameStates.IsInGame && !GameStates.IsMeeting && Time.realtimeSinceStartup < plannedAt + MaxOutfitHold;

    /// <summary>毎フレーム呼ぶ</summary>
    public static void Tick()
    {
        if (jobs.Count == 0) return;
        float now = Time.realtimeSinceStartup;
        if (now < nextJobAt || now < jobs[0].due) return;
        var job = jobs[0];
        jobs.RemoveAt(0);
        nextJobAt = now + job.gap;
        job.run();
    }

    private static void Enqueue(float due, float gap, Action run)
    {
        int i = jobs.Count;
        while (i > 0 && jobs[i - 1].due > due) i--;
        jobs.Insert(i, (due, gap, run));
    }

    /// <summary>生死や役職を送ると、別の仕組みの送りとぶつかる間か</summary>
    private static bool IsBusy(PlayerControl pc)
        => GameStates.IsMeeting || GameStates.InMeetingWindow || GameDataSerializePatch.DontTouch
            || AntiBlackout.IsCached || AntiBlackout.IsRevertPending
            || Flashlight.IsHolding(pc.PlayerId) || GameManagerWindow.InWindow;

    /// <summary>3 枚目を出している人の画面での、target の名前</summary>
    public static string PageName(PlayerControl seer, PlayerControl target)
    {
        ResendSoon(seer.PlayerId);
        return seer.PlayerId == target.PlayerId ? Compose(seer) : BlankName;
    }

    // 名前を戻す送り (外見の送り直しなど) は全員宛てで、こちらの出し直しは本人宛て。
    // 公式サーバーでは順番が入れ替わって届くことがあるので、少し後にもう 1 回出し直す
    private static void ResendSoon(byte id)
    {
        if (!resending.Add(id)) return;
        Enqueue(Time.realtimeSinceStartup + ResendGap, SendGap, () =>
        {
            resending.Remove(id);
            Run(id, SendNames);
        });
    }

    /// <summary>全員に出す設定か</summary>
    public static bool ForEveryone => Enabled != null && Enabled.GetValue() == 2;

    /// <summary>3 枚目を予定する。出せない人 (MOD の客・エアシップなど) なら何もせず false</summary>
    /// <param name="keepsRole">本人の画面の役職を、クルーメイトにせず自分の役職のままにする</param>
    public static bool Plan(PlayerControl pc, bool keepsRole)
    {
        if (Enabled == null || Enabled.GetValue() == 0 || pc.AmOwner || pc.IsModClient()) return false;
        // エアシップはイントロの後に湧く場所を選ぶ画面が出る
        if (GameMap.IsAirship) return false;
        // 懐中電灯の点け直しの間は役職を送れない
        if (Flashlight.Has(pc)) return false;

        int index = plannedCount++;
        if (index == 0) plannedAt = Time.realtimeSinceStartup;
        byte id = pc.PlayerId;
        int gen = generation;
        planned.Add(id);
        if (keepsRole) keepRole.Add(id);
        float now = Time.realtimeSinceStartup;
        float show = now + ShowAt + index * Stagger;
        Enqueue(show, SendGap, () => Run(id, Show));
        Enqueue(show + NamesAt, SendGap, () => Run(id, SendNames));
        Enqueue(now + EndAt + index * EndStagger, EndGap, () => Finish(id, gen));
        return true;
    }

    private static void Finish(byte id, int gen)
    {
        var pc = Utils.GetPlayerById(id);
        // 送れない間は待つ。会議が明けてからでも、本当の基底は必ず送る
        if (pc != null && GameStates.IsInGame && pc.IsAlive() && IsBusy(pc))
        {
            Enqueue(Time.realtimeSinceStartup + RetryGap, 0f, () => Finish(id, gen));
            return;
        }
        IntroSelfRole.ReleaseOne(id);
    }

    // LateTask はホストが重い間 (試合の始め) は時計が遅れ、客のイントロに間に合わなくなるので、実際の時刻で待つ
    private static void At(float time, int gen, Action action)
    {
        _ = new LateTask(() =>
        {
            if (gen != generation) return;
            if (Time.realtimeSinceStartup < time) At(time, gen, action);
            else action();
        }, Mathf.Clamp(time - Time.realtimeSinceStartup, 0f, 0.1f), "");
    }

    private static void Run(byte id, Action<PlayerControl> action)
    {
        var pc = Utils.GetPlayerById(id);
        if (!planned.Contains(id) || !IntroSelfRole.IsPending(pc) || !Usable(pc)) return;
        try { action(pc); }
        catch (Exception ex) { Logger.Exception(ex, Tag); }
    }

    private static bool Usable(PlayerControl pc)
        => pc.Data != null && !pc.Data.Disconnected && pc.IsAlive() && pc.GetClientId() >= 0
            && GameStates.IsInGame && !GameEndChecker.BlocksRoleSend && !IsBusy(pc);

    // 影を消し、歩けなくする
    private static void Show(PlayerControl pc)
    {
        showing.Add(pc.PlayerId);
        var role = keepRole.Contains(pc.PlayerId) ? RoleView.SelfRole(pc) : RoleTypes.Crewmate;
        Send(pc, w =>
        {
            WriteRole(w, pc, RoleTypes.CrewmateGhost);
            WriteLife(w, pc, dead: false);
            WriteRole(w, pc, role);
        }, "影を消す");
        RoleView.Note(pc, pc, role, transient: true);
        PlayerGameOptionsSender.SetDirty(pc.PlayerId);
        HoldReports();
    }

    private static void SendNames(PlayerControl pc)
    {
        if (!showing.Contains(pc.PlayerId)) return;
        Send(pc, w =>
        {
            WriteTasks(w, pc, new Il2CppStructArray<byte>((long)0));
            WriteName(w, pc, Compose(pc));
            foreach (var other in Main.AllPlayerControls)
                if (other != null && other.Data != null && other.PlayerId != pc.PlayerId) WriteName(w, other, BlankName);
        }, "役職の画面");
    }

    /// <summary>
    /// 試合の始めのタスクを配った。ホストが重いと仕込みより後になることがあり、そのままだとタスクの欄が膜の上に出るので、出している人へ出し直す
    /// (全員宛てのタスクと本人宛ての出し直しは順番が入れ替わることがあるので、少し後に送る)
    /// </summary>
    public static void OnTasksSent()
    {
        float due = Time.realtimeSinceStartup + ResendGap;
        foreach (var id in showing)
            Enqueue(due, SendGap, () => Run(id, SendNames));
    }

    /// <summary>3 枚目を終え、本当の基底を送る。3 枚目を出していない人なら何も送らず false</summary>
    public static bool End(PlayerControl pc, RoleTypes role)
    {
        planned.Remove(pc.PlayerId);
        if (!showing.Remove(pc.PlayerId)) return false;
        Send(pc, w =>
        {
            // 先に膜を外す (役職を送った後だと、膜の上に HUD だけが出る)。
            // 膜から空の名前を挟んで本当の名前へ替えると、客の手元で名前が出ないままになるので、直に替える
            string name = NameNow(pc, pc);
            WriteName(w, pc, Encoding.UTF8.GetByteCount(name) <= MaxEndNameBytes ? name : pc.Data.PlayerName.RemoveHtmlTags());
            WriteRealTasks(w, pc);
            WriteLife(w, pc, dead: true);
            WriteRole(w, pc, role);
            WriteLife(w, pc, dead: false);
            // 2 回目で初回のキルクールが入る (IntroSelfRole.Release と同じ)
            WriteRole(w, pc, role);
        }, "終わり");
        RoleView.Note(pc, pc, role, transient: false);
        Restore(pc);
        Revive.BeginSettling();
        return true;
    }

    /// <summary>3 枚目の途中で死んだ・抜けた・試合が終わる時に、役職を送らずにやめる</summary>
    public static void Cancel(byte playerId)
    {
        planned.Remove(playerId);
        if (!showing.Remove(playerId)) return;
        var pc = Utils.GetPlayerById(playerId);
        if (pc == null || pc.Data == null || pc.Data.Disconnected || pc.GetClientId() < 0 || !GameStates.IsInGame) return;
        try
        {
            Send(pc, w => WriteRealTasks(w, pc), "やめる");
            Restore(pc);
        }
        catch (Exception ex) { Logger.Exception(ex, Tag); }
    }

    /// <summary>死んだ人の 3 枚目は、すぐにやめる</summary>
    public static void OnDied(PlayerControl pc)
    {
        if (showing.Contains(pc.PlayerId) || planned.Contains(pc.PlayerId)) Cancel(pc.PlayerId);
    }

    private static void Restore(PlayerControl pc)
    {
        PlayerGameOptionsSender.SetDirty(pc.PlayerId);
        // 出している間の名前は送らずに覚えだけ新しくしてあるので、今の物を全部出し直す
        foreach (var target in Main.AllPlayerControls)
        {
            if (target == null || target.Data == null) continue;
            target.RpcSetNamePrivate(NameNow(pc, target), true, pc, force: true);
        }
    }

    // seer の画面の target の今の名前 (出している間も、覚えは新しくしてある)
    private static string NameNow(PlayerControl seer, PlayerControl target)
        => Main.LastNotifyNames.TryGetValue((target.PlayerId, seer.PlayerId), out var name) && !string.IsNullOrEmpty(name) ? name
            : Main.AllPlayerNames.TryGetValue(target.PlayerId, out var plain) ? plain
            : target.Data.PlayerName;

    // 出ている間に会議が開くと、生死と役職の戻しが会議に重なる。通報は預かって、終わって落ち着いてから通す
    private static void HoldReports()
    {
        Revive.BeginSettling();
        if (holding) return;
        holding = true;
        At(Time.realtimeSinceStartup + 1f, generation, () =>
        {
            holding = false;
            if (showing.Count > 0 && GameStates.IsInGame) HoldReports();
        });
    }

    /// <summary>3 枚目を出している間の設定 (PlayerGameOptionsSender から呼ぶ)</summary>
    public static void ApplyGameOptions(byte playerId, IGameOptions opt)
    {
        if (!showing.Contains(playerId) || !GameStates.IsInGame || GameStates.IsMeeting) return;
        opt.SetFloat(FloatOptionNames.PlayerSpeedMod, 0f);
        opt.SetInt(Int32OptionNames.TaskBarMode, (int)TaskBarMode.Invisible);
    }

    // 直前に出ている本編の役職の画面と同じ位置・大きさ・色で出し、役職名がその場で書き換わったように見せる。
    // 説明だけは、画面の下に部屋の名前と PING が出ているので本編より上へ置く。
    // 縦の値は画面の高さを 180 とした時の、上からの文の下端
    private static string Compose(PlayerControl pc)
    {
        var role = pc.GetRoleClass()?.DisplayedRole ?? pc.GetCustomRole();
        string head = $"<font=\"{FontName}\"><line-height=0><size={CoverSize}%><color=#000>█</color></size><br><color={Readable(Utils.GetRoleColor(role))}>"
            + Line(Translator.GetString("IntroRolePage.Title"), 357, 40.3f)
            + Line(Utils.GetRoleName(role), 640, 70.5f);
        string info = Translator.GetString($"{role}Info").RemoveHtmlTags();
        if (string.IsNullOrWhiteSpace(info) || info.Contains("INVALID")) return head;
        string text = head + Line(info, 218, 146f);
        return Encoding.UTF8.GetByteCount(text) > MaxNameBytes ? head : text;
    }

    // 黒地で読めない暗い色は、読める明るさまで白へ寄せる
    private static string Readable(Color color)
    {
        const float min = 0.5f;
        float light = color.r * 0.3f + color.g * 0.59f + color.b * 0.11f;
        if (light < min && color.maxColorComponent < 0.9f) color = Color.Lerp(color, Color.white, (min - light) / (1f - light));
        return "#" + TownOfHostL.Platform.HtmlColor.ToRgb(color);
    }

    // 文字の大きさ 100% の 1 字の幅 (画面の高さを 180 とした時)
    private const float EmAt100 = 5.04f;
    // 持ち上げない文の下端
    private const float BaseLine = 416f;
    // 1 行の幅の上限 (4:3 の画面でも収まる幅)
    private const float MaxLineWidth = 230f;

    private static string Line(string text, int size, float bottom)
    {
        float width = 0f;
        foreach (char c in text.RemoveHtmlTags()) width += c < 0x250 ? 0.6f : 1f;
        if (width * size * EmAt100 / 100f > MaxLineWidth) size = (int)(MaxLineWidth * 100f / (width * EmAt100));
        float raise = (BaseLine - bottom) * 100f / (size * EmAt100);
        return FormattableString.Invariant($"<size={size}%><voffset={raise:0.##}em>{text}</voffset></size><br>");
    }

    // ---- 書き出し ----

    private static void Send(PlayerControl pc, Action<MessageWriter> body, string what)
    {
        var writer = MessageWriter.Get(SendOption.Reliable);
        // 生死を書き出す間は、ホストの手元の名前 (役職入り) でなく本当の名前で書き出す
        GameDataSerializePatch.SerializeMessageCount++;
        try
        {
            writer.StartMessage(6);
            writer.Write(AmongUsClient.Instance.GameId);
            writer.WritePacked(pc.GetClientId());
            body(writer);
            writer.EndMessage();
            AmongUsClient.Instance.SendOrDisconnect(writer);
            Logger.Info($"{pc.PlayerId} へ {what} ({writer.Length} バイト)", Tag);
        }
        finally
        {
            GameDataSerializePatch.SerializeMessageCount--;
            writer.Recycle();
        }
    }

    private static void StartRpc(MessageWriter w, uint netId, RpcCalls call)
    {
        w.StartMessage(2);
        w.WritePacked(netId);
        w.Write((byte)call);
    }

    private static void WriteRole(MessageWriter w, PlayerControl pc, RoleTypes role)
    {
        StartRpc(w, pc.NetId, RpcCalls.SetRole); // 画面の表は送った後で覚える (Show・End)
        w.Write((ushort)role);
        w.Write(true);
        w.EndMessage();
    }

    private static void WriteLife(MessageWriter w, PlayerControl pc, bool dead)
    {
        bool now = pc.Data.IsDead;
        pc.Data.IsDead = dead;
        try
        {
            w.StartMessage(1);
            w.WritePacked(pc.Data.NetId);
            pc.Data.Serialize(w, true);
            w.EndMessage();
        }
        finally { pc.Data.IsDead = now; }
    }

    private static void WriteRealTasks(MessageWriter w, PlayerControl pc)
        => WriteTasks(w, pc, RpcSetTasksPatch.taskIds.TryGetValue(pc.PlayerId, out var tasks) ? tasks : new Il2CppStructArray<byte>((long)0));

    private static void WriteTasks(MessageWriter w, PlayerControl pc, Il2CppStructArray<byte> tasks)
    {
        StartRpc(w, pc.Data.NetId, RpcCalls.SetTasks);
        w.WriteBytesAndSize(tasks);
        w.EndMessage();
    }

    private static void WriteName(MessageWriter w, PlayerControl pc, string name)
    {
        StartRpc(w, pc.NetId, RpcCalls.SetName);
        w.Write(pc.Data.NetId);
        w.Write(name);
        w.EndMessage();
    }
}
