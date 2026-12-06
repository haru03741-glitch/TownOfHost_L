using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TownOfHostL.Roles.Core;
using UnityEngine;

using static TownOfHostL.Translator;

namespace TownOfHostL.Core.Modes;

/// <summary>
/// 本編のかくれんぼの間のチャットコマンド。通常モードのチャットの処理は休んでいるので、かくれんぼの役職の説明と設定はここで答える。
/// ホストが打てば自分のチャット欄に出し、客が打てば本人宛てのチャットで返す (客は mod が無くても /h のまま打てる)。
/// ロビーと部屋の管理に使うコマンド (キック・BAN・モデレーター・二つ名・準備OK など。<see cref="TableCommands"/>) は、
/// 通常モードのコマンド表 (ChatCommandTable) の処理をそのまま呼ぶ。返事の送信待ちは VanillaHnsHostTools が流す。
/// 試合中はチャットが無いので、使うのはロビーだけ。
/// </summary>
[PatchBundle(PatchBundles.VanillaHideAndSeek)]
public static class VanillaHnsCommands
{
    // 同じ客への返事の間隔。続けて打たれても送る数を抑える
    private const float ReplyInterval = 2f;
    private static readonly Dictionary<byte, float> lastReplyAt = new();

    /// <summary>ロビーに戻った時に呼ぶ。返事の間隔は部屋や試合をまたいで持ち越さない。</summary>
    public static void Reset() => lastReplyAt.Clear();

    /// <summary>
    /// かくれんぼの間も通常モードのコマンド表から受けるコマンド (表の最初の名前)。
    /// 役職・会議・試合の勝ち負けに触れる物 (/sr・/kill・/w など) は、本編のかくれんぼには無い仕組みを動かすので入れない
    /// </summary>
    private static readonly HashSet<string> TableCommands = new(StringComparer.OrdinalIgnoreCase)
    {
        // 手元だけ
        "/v", "/dump", "/log", "/dev", "/webhook", "/yt", "/audience", "/obs",
        // 部屋の管理 (ホスト・モデレーター)
        "/id", "/start", "/kick", "/ban", "/mute", "/unmute", "/kp", "/aj", "/mod", "/cs", "/say", "/cstop",
        "/welcome", "/rn", "/mw", "/t",
        // ロビーの便利な物
        "/title", "/ready", "/bug",
    };

    private static ChatCommand FindTableCommand(ref string[] args)
    {
        ChatCommands.StripCmd(ref args);
        var command = ChatCommandTable.Find(args[0]);
        return command != null && TableCommands.Contains(command.Names[0]) ? command : null;
    }

    private static bool IsEnd(string name) => name.ToLowerInvariant() is "/end" or "/abort" or "/fe" or "/forceend";

    /// <summary>ホストが打ったコマンドを通常モードの表で動かす。動かしたら true</summary>
    private static bool RunAsHost(ChatController chat, string text)
    {
        var args = text.Trim().Split(' ');
        if (args.Length == 0 || args[0] == "") return false;
        ChatCommands.StripCmd(ref args);
        // 廃村は通常モードの勝者の仕組みを使えないので、かくれんぼの廃村にする
        if (IsEnd(args[0]))
        {
            VanillaHnsGameEnd.Abort("/end");
            return true;
        }
        var command = FindTableCommand(ref args);
        if (command == null) return false;
        Logger.Info(text.Contains("/webhook ", StringComparison.OrdinalIgnoreCase) ? "/webhook ***" : TownOfHostL.Modules.WebLink.ForLog(text), "VanillaHnsCommands");
        var ctx = new ChatCommandContext(args, PlayerControl.LocalPlayer, chat);
        Main.isChatCommand = true;
        try
        {
            command.Local?.Invoke(ctx);
            if (command.Host != null) using (Utils.OneReply()) command.Host(ctx);
        }
        catch (Exception ex) { Logger.Exception(ex, "VanillaHnsCommands.Host"); }
        finally { Main.isChatCommand = false; }
        chat.freeChatField.textArea.Clear();
        if (!string.IsNullOrEmpty(ctx.CancelText)) chat.freeChatField.textArea.SetText(ctx.CancelText);
        return command.Local != null || command.Host != null;
    }

    /// <summary>客が送ったコマンドを通常モードの表で動かす (モデレーターはホストの処理も)。受けたら true</summary>
    private static bool RunAsRemote(PlayerControl player, string text)
    {
        var args = text.Trim().Split(' ');
        if (args.Length == 0 || args[0] == "") return false;
        ChatCommands.StripCmd(ref args);
        bool moderator = TownOfHostL.Modules.Moderators.Is(player);
        if (moderator && IsEnd(args[0]))
        {
            // ホストが /end をモデレーターに使わせないようにしている時は、通常モードと同じく断る
            if (ChatCommandTable.Find("/end")?.IsModeratorRestricted == true)
            {
                Utils.SendMessageAutoSplit(GetString("Message.CommandRestricted"), true, sendTo: player.PlayerId);
                return true;
            }
            Logger.Info($"モデレーター {player.Data?.PlayerName}: {text}", "Moderator");
            VanillaHnsGameEnd.Abort($"モデレーター {player.Data?.PlayerName}");
            return true;
        }
        var command = FindTableCommand(ref args);
        if (command == null) return false;
        if (moderator && command.ForModerator && command.Host != null)
        {
            if (command.IsModeratorRestricted)
            {
                if (command.Remote == null)
                {
                    Utils.SendMessageAutoSplit(GetString("Message.CommandRestricted"), true, sendTo: player.PlayerId);
                    return true;
                }
            }
            else
            {
                Logger.Info($"モデレーター {player.Data?.PlayerName}: {text}", "Moderator");
                try { using (Utils.OneReply()) command.Host(new ChatCommandContext(args, player, null)); }
                catch (Exception ex) { Logger.Exception(ex, "Moderator"); }
                return true;
            }
        }
        if (command.Remote == null) return false;
        if (!TakeReplySlot(player)) return true;
        if (command.IsRestricted)
        {
            Utils.SendMessageAutoSplit(GetString("Message.CommandRestricted"), true, sendTo: player.PlayerId);
            return true;
        }
        try { using (Utils.OneReply()) command.Remote(new ChatCommandContext(args, player, null)); }
        catch (Exception ex) { Logger.Exception(ex, "VanillaHnsCommands.Remote"); }
        return true;
    }

    private static bool TakeReplySlot(PlayerControl player)
    {
        float now = Time.realtimeSinceStartup;
        if (lastReplyAt.TryGetValue(player.PlayerId, out var last) && now - last < ReplyInterval) return false;
        lastReplyAt[player.PlayerId] = now;
        return true;
    }

    /// <summary>コマンドなら答えを返す。コマンドでなければ null。</summary>
    private static string Answer(string text)
    {
        var args = text.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (args.Length == 0) return null;
        // TOHL の客は /cmd を付けて送ってくる
        if (args[0].Equals("/cmd", StringComparison.OrdinalIgnoreCase))
        {
            if (args.Length < 2) return null;
            args = args.Skip(1).ToArray();
            if (!args[0].StartsWith('/')) args[0] = "/" + args[0];
        }
        switch (args[0].ToLowerInvariant())
        {
            case "/h":
            case "/help":
                // /h r <役職> (通常モードの書き方) も受ける
                var rest = args.Skip(1).ToList();
                if (rest.Count > 0 && rest[0].ToLowerInvariant() is "r" or "roles") rest.RemoveAt(0);
                return rest.Count == 0 ? Help() : Describe(string.Join(" ", rest));
            case "/r":
            case "/hr":
                // EHR 系の書き方。役職名が無ければ一覧
                return args.Length < 2 ? Help() : Describe(string.Join(" ", args.Skip(1)));
            case "/n":
            case "/now":
                // /n r <役職> (EHR 系の書き方) は役職の説明
                if (args.Length > 2 && args[1].ToLowerInvariant() is "r" or "roles") return Describe(string.Join(" ", args.Skip(2)));
                return Settings();
            default:
                return null;
        }
    }

    private static string RoleName(CustomRoles role) => GetString(role.ToString());

    private static string Help()
        => string.Format(GetString("VanillaHns.Help"), string.Join(", ", CustomRolesHelper.AllHASRoles.Select(RoleName)));

    private static string Describe(string name)
    {
        foreach (var role in CustomRolesHelper.AllHASRoles)
        {
            var key = role.ToString();
            if (!name.Equals(RoleName(role), StringComparison.OrdinalIgnoreCase)
                && !name.Equals(key, StringComparison.OrdinalIgnoreCase)
                && !name.Equals(key["HAS".Length..], StringComparison.OrdinalIgnoreCase)) continue;
            return $"{RoleName(role)}\n{GetString(key + "InfoLong")}";
        }
        return Help();
    }

    private static string Settings()
    {
        var lines = CustomRolesHelper.AllHASRoles
            .Where(role => role.IsEnable())
            .Select(role => $"{RoleName(role)}: {role.GetChance()}% ×{role.GetCount()}")
            .ToList();
        // 本編のかくれんぼの決まりは、既定から変えた物だけを並べる
        foreach (var opt in new[] { Options.VanillaHnsSeekers, Options.VanillaHnsTimeOnKill, Options.VanillaHnsSeekerRole, Options.VanillaHnsGhostGuard, Options.VanillaHnsCatch, Options.VanillaHnsRise, Options.VanillaHnsFury, Options.VanillaHnsDash, Options.VanillaHnsLastSpeed })
            if (opt.CurrentValue != opt.DefaultValue) lines.Add($"{opt.GetName(disableColor: true)}: {opt.GetString().RemoveHtmlTags()}");
        return lines.Count == 0 ? GetString("VanillaHns.NoRoles") : string.Join("\n", lines);
    }

    // ホストが打った時。/mode は常駐の側が先に拾う
    [HarmonyPatch(typeof(ChatController), nameof(ChatController.SendChat))]
    private static class HostPatch
    {
        public static bool Prefix(ChatController __instance)
        {
            var field = __instance.freeChatField;
            if (!field || !field.textArea || !AmongUsClient.Instance.AmHost) return true;
            var text = field.textArea.text ?? "";
            var answer = Answer(text);
            if (answer == null)
            {
                if (!text.StartsWith('/')) return true;
                TownOfHostL.Modules.ChatInput.Remember(text);
                return !RunAsHost(__instance, text);
            }
            field.textArea.Clear();
            TownOfHostL.Modules.HostNote.Post(answer);
            return false;
        }
    }

    // 客の発言はホストの画面に AddChat で出る。そこで拾って本人にだけ返す
    [HarmonyPatch(typeof(ChatController), nameof(ChatController.AddChat))]
    private static class RemotePatch
    {
        // 客が打ったコマンドは、ホストの画面のチャット欄に出さない (/cmd 付きも無しも。通常モードの AddChatPatch と同じ)。
        // 前置きで止めても後置き (コマンドの処理) は走る
        public static bool Prefix([HarmonyArgument(0)] PlayerControl sourcePlayer, [HarmonyArgument(1)] string chatText)
        {
            try
            {
                if (!AmongUsClient.Instance.AmHost || !sourcePlayer || sourcePlayer.AmOwner || CustomNetObject.Is(sourcePlayer)) return true;
                return string.IsNullOrEmpty(chatText) || !chatText.TrimStart().StartsWith('/');
            }
            catch { return true; }
        }

        public static void Postfix([HarmonyArgument(0)] PlayerControl sourcePlayer, [HarmonyArgument(1)] string chatText)
        {
            if (!AmongUsClient.Instance.AmHost || !sourcePlayer || sourcePlayer.AmOwner || CustomNetObject.Is(sourcePlayer)) return;
            if (string.IsNullOrEmpty(chatText)) return;
            try
            {
                // 部屋の守り (禁止語・開始の催促の注意と自動キック) とミュートは、通常モードと同じに数える
                var guard = TownOfHostL.Modules.ChatGuard.OnChat(sourcePlayer, chatText);
                if (guard == TownOfHostL.Modules.ChatGuard.Result.Kicked) return;
                if (TownOfHostL.Modules.ChatMute.OnChat(sourcePlayer)) return;
                // ロビーのコマンド隠しの間は、客同士の書き込みはホストにしか届かないので、コマンドでない物を送り直す (通常モードと同じ)
                if (TownOfHostL.Modules.Net.ChatShield.Active && guard == TownOfHostL.Modules.ChatGuard.Result.None
                    && !chatText.TrimStart().StartsWith("/cmd", StringComparison.OrdinalIgnoreCase)
                    && TownOfHostL.Modules.Net.ChatShield.ShouldRelay(chatText))
                    TownOfHostL.Modules.Net.ChatShield.Relay(sourcePlayer, (byte)RpcCalls.SendChat, w => w.Write(chatText));
                if (!chatText.StartsWith('/')) return;
                var answer = Answer(chatText);
                if (answer == null)
                {
                    RunAsRemote(sourcePlayer, chatText);
                    return;
                }
                if (!TakeReplySlot(sourcePlayer)) return;
                VanillaHideAndSeekRoles.SendChatTo(sourcePlayer.OwnerId, answer);
            }
            catch (Exception ex) { Logger.Exception(ex, "VanillaHnsCommands"); }
        }
    }
}
