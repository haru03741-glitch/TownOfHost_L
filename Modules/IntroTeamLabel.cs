using System;
using System.Collections.Generic;
using AmongUs.GameOptions;
using TownOfHostL.Attributes;
using TownOfHostL.Roles.Core;
using UnityEngine;

namespace TownOfHostL.Modules;

/// <summary>
/// 第三陣営のイントロの陣営の画面で、MOD なしのクライアントに「(インポスター) ではなく 第三陣営」と出す (ホストのみ)。
///
/// 第三陣営は、本人の画面だけをインポスターにしてイントロを 1 人 (か仲間だけ) で見せている。
/// その画面の題「インポスター」は変えられず、名前の文字より手前に描かれるので覆うこともできない。
/// 本人の名前は出るので、名前に題の続きの文を持たせ、題の下まで持ち上げる。
///
/// 本編は陣営の画面を作る時に 1 回だけ名前を読む。役職の画面には名前が出ないので、その間に元の名前へ戻す。
/// 名前の覚え (Main.LastNotifyNames) は元の名前のままにする。
/// </summary>
public static class IntroTeamLabel
{
    // 役職を送ってから客の陣営の画面が終わるまでが約 6 秒、役職の画面が終わるまでが約 8.5 秒
    private const float HoldSeconds = 7f;
    private const string FontName = "NotoSansJP-Regular SDF";
    // 長い言葉でも題の幅に収める (大きさ 100% の 1 字の幅を 1 とした時の、1 行の幅)
    private const float MaxLineWidth = 34f;

    private static readonly Dictionary<byte, string> labels = new();
    private static int generation;

    [GameModuleInitializer]
    public static void Init()
    {
        labels.Clear();
        generation++;
    }

    /// <summary>player の本人の画面の名前を、こちらが使っている間か</summary>
    // (GameStates.IsInGame はイントロが始まるまで false なので見ない)
    public static bool Holds(PlayerControl player, PlayerControl seer)
        => labels.Count > 0 && player.PlayerId == seer.PlayerId && labels.ContainsKey(seer.PlayerId)
            && !GameStates.IsLobby && !MeetingHud.Instance;

    public static string LabelOf(byte playerId) => labels[playerId];

    /// <summary>本人の画面をインポスターにしてイントロを見せる人に、文を出す</summary>
    public static void Begin(PlayerControl pc, RoleTypes shownRole)
    {
        if (Options.CurrentGameMode != CustomGameMode.Standard || pc.AmOwner || pc.IsModClient()) return;
        if (!RoleView.IsKillerRole(shownRole)) return;
        // ほかの役職として見せる役職は、見せている役職の陣営で決める
        var role = pc.GetRoleClass()?.DisplayedRole ?? pc.GetCustomRole();
        if (!pc.GetCustomRole().IsNeutral() || !role.IsNeutral() || role.IsImpostor()) return;

        labels[pc.PlayerId] = Compose(pc, role);
        pc.RpcSetNamePrivate(NameNow(pc), true, pc, force: true);
        EndAt(pc.PlayerId, Time.realtimeSinceStartup + HoldSeconds, generation);
    }

    /// <summary>
    /// イントロの始まりに、5 人目からの人の Data を後から全員へ送った。Data には元の名前が載っていて文が消えるので、出し直す。
    /// 全員宛ての Data と本人宛ての名前は順番が入れ替わって届くことがあるので、少し後にもう 1 回送る
    /// </summary>
    public static void OnLateDataSent()
    {
        if (labels.Count == 0) return;
        ResendAll();
        int gen = generation;
        _ = new LateTask(() =>
        {
            if (gen == generation) ResendAll();
        }, 0.3f, "IntroTeamLabel.Resend");
    }

    private static void ResendAll()
    {
        foreach (var id in new List<byte>(labels.Keys))
        {
            var pc = Utils.GetPlayerById(id);
            if (pc != null && pc.Data != null && !pc.Data.Disconnected && !IntroRolePage.HoldsNames(id))
                pc.RpcSetNamePrivate(NameNow(pc), true, pc, force: true);
        }
    }

    // LateTask はホストが重い間 (試合の始め) は時計が遅れるので、実際の時刻で待つ
    private static void EndAt(byte id, float time, int gen)
    {
        _ = new LateTask(() =>
        {
            if (gen != generation) return;
            if (Time.realtimeSinceStartup < time) EndAt(id, time, gen);
            else End(id);
        }, Mathf.Clamp(time - Time.realtimeSinceStartup, 0f, 0.1f), "");
    }

    private static void End(byte id)
    {
        if (!labels.Remove(id) || !GameStates.IsInGame) return;
        var pc = Utils.GetPlayerById(id);
        if (pc == null || pc.Data == null || pc.Data.Disconnected) return;
        // 3 枚目 (IntroRolePage) が名前を使っていれば、その終わりに元の名前へ戻る
        if (IntroRolePage.HoldsNames(id)) return;
        pc.RpcSetNamePrivate(NameNow(pc), true, pc, force: true);
    }

    private static string NameNow(PlayerControl pc)
        => Main.LastNotifyNames.TryGetValue((pc.PlayerId, pc.PlayerId), out var name) && !string.IsNullOrEmpty(name) ? name : PlainName(pc);

    private static string PlainName(PlayerControl pc)
        => Main.AllPlayerNames.TryGetValue(pc.PlayerId, out var plain) ? plain : pc.Data.PlayerName;

    // 縦の位置は 1 行目 (名前) から数えるので、1 行目は普通の大きさの名前にする。
    // voffset は size の外に置き、大きさ 100% の 1 字を単位にする
    private static string Compose(PlayerControl pc, CustomRoles role)
    {
        string color = "#" + TownOfHostL.Platform.HtmlColor.ToRgb(Utils.GetRoleColor(role));
        return PlainName(pc).RemoveHtmlTags()
            + $"<line-height=0><br><font=\"{FontName}\">"
            + Line(Translator.GetString("IntroTeamLabel.Not"), 140, 16.3f, "#fff")
            + Line(Translator.GetString("IntroTeamLabel.Neutral"), 330, 12.4f, color)
            + Line(Utils.GetRoleName(role), 110, -1.6f, color);
    }

    private static string Line(string text, int size, float raise, string color)
    {
        float width = 0f;
        foreach (char c in text.RemoveHtmlTags()) width += c < 0x250 ? 0.6f : 1f;
        if (width * size / 100f > MaxLineWidth) size = (int)(MaxLineWidth * 100f / width);
        return FormattableString.Invariant($"<voffset={raise:0.##}em><size={size}%><color={color}>{text}</color></size></voffset><br>");
    }
}
