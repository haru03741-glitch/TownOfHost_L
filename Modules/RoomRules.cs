using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using InnerNet;
using TownOfHostL.Core.Modes;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

/// <summary>
/// 部屋のルールを、入ってきた人に 1 回だけ見せる (ホストの設定 RoomRulesOnJoin で ON/OFF)。
/// 文は /rule の物 (ホストが /s rule 文 で決め、TOHL_Rule.txt に残る)。文が無ければ出さない。
/// RoomRulesNeedAgree が ON なら「読んだら /agree」と添え、同意した人をホストに知らせる。
/// 開始のカウントダウンが始まった時に、まだ同意していない人をホストにだけ知らせる (止めはしない)。
/// </summary>
public static class RoomRules
{
    const string Tag = "RoomRules";
    // この部屋で見せた人・同意した人 (フレンドコード。無ければ名前)
    static readonly HashSet<string> shown = new();
    static readonly HashSet<string> agreed = new();

    static bool On => Options.RoomRulesOnJoin?.GetBool() == true;
    static bool NeedAgree => On && Options.RoomRulesNeedAgree?.GetBool() == true;

    static string KeyOf(PlayerControl pc)
    {
        var fc = TitleSystem.NormalizeFriendCode(BugReport.FriendCodeOf(pc));
        return fc.Length > 0 ? fc : "name:" + (pc.GetPlainName() ?? pc.PlayerId.ToString());
    }

    /// <summary>部屋に入った (作った) 時</summary>
    public static void OnGameJoined()
    {
        shown.Clear();
        agreed.Clear();
    }

    /// <summary>人が入ってきた時 (ホスト)。ウェルカムメッセージの少し後に送る</summary>
    public static void OnPlayerJoined(ClientData client)
    {
        if (client == null || AmongUsClient.Instance == null || !AmongUsClient.Instance.AmHost || !On) return;
        float delay = Math.Max(0.5f, Options.WelcomeMessageDelay?.GetFloat() ?? 3f) + 2f;
        _ = new LateTask(() =>
        {
            try
            {
                var pc = client.Character;
                if (pc == null || pc.AmOwner || !GameStates.IsLobby || !On) return;
                var text = HamoCommands.CurrentRuleText;
                if (string.IsNullOrWhiteSpace(text)) return;
                if (!shown.Add(KeyOf(pc))) return;
                Send(pc, text);
            }
            catch (Exception e) { Logger.Exception(e, Tag); }
        }, delay, "RoomRules");
    }

    static void Send(PlayerControl pc, string text)
    {
        var body = $"<size=90%>{text}</size>";
        if (NeedAgree && !agreed.Contains(KeyOf(pc))) body += "\n\n" + GetString("RoomRules.AgreeHint");
        Utils.SendMessageAutoSplit(body, true, GetString("RoomRules.Header"), sendTo: pc.PlayerId);
        Logger.Info($"部屋のルールを見せた: {pc.GetPlainName()}", Tag);
    }

    /// <summary>/agree (/同意): ルールに同意する</summary>
    public static void Agree(ChatCommandContext c)
    {
        var pc = c.Player ?? PlayerControl.LocalPlayer;
        if (pc == null) return;
        void Reply(string text)
        {
            if (pc.AmOwner) HostNote.Post(text);
            else Utils.SendMessageAutoSplit(text, true, sendTo: pc.PlayerId);
        }
        if (!NeedAgree) { Reply(GetString("RoomRules.NotNeeded")); return; }
        if (!agreed.Add(KeyOf(pc))) { Reply(GetString("RoomRules.Agreed")); return; }
        Reply(GetString("RoomRules.Agreed"));
        if (!pc.AmOwner) HostNote.Post(string.Format(GetString("RoomRules.AgreedHost"), pc.GetPlainName()));
    }

    /// <summary>まだ同意していない人 (ホストと GM・抜けた人は数えない)</summary>
    static List<string> NotAgreed()
        => Main.AllPlayerControls
            .Where(pc => pc != null && !pc.AmOwner && pc.Data != null && !pc.Data.Disconnected && !agreed.Contains(KeyOf(pc)))
            .Select(pc => pc.GetPlainName() ?? "?").ToList();

    // 開始のカウントダウンが始まったら、同意していない人をホストに知らせる (止めはしない)
    // (開始ボタンの処理は、色やキルクールの検査で開始を断った時にも後置が呼ばれるので、秒読みに入る処理の方で受ける)
    [PatchBundle(PatchBundles.Core)]
    [HarmonyPatch(typeof(GameStartManager), nameof(GameStartManager.ReallyBegin))]
    static class BeginGamePatch
    {
        public static void Postfix()
        {
            try
            {
                if (AmongUsClient.Instance == null || !AmongUsClient.Instance.AmHost || !NeedAgree) return;
                var list = NotAgreed();
                if (list.Count > 0) HostNote.Post(string.Format(GetString("RoomRules.NotAgreed"), string.Join(", ", list)));
            }
            catch (Exception e) { Logger.Exception(e, Tag); }
        }
    }
}
