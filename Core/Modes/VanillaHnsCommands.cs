using System;
using System.Linq;
using TownOfHostL.Roles.Core;

using static TownOfHostL.Translator;

namespace TownOfHostL.Core.Modes;

/// <summary>
/// 本編のかくれんぼの間だけのチャットコマンド。かくれんぼの役職の説明と設定 (/h・/r・/n) に答え、/end はかくれんぼの廃村にする。
/// 通常のコマンドの表より先に、モード (<see cref="GameMode.TryRunCommand"/>) から呼ばれる。
/// ホストが打てば自分のチャット欄に出し、客が打てば本人宛てのチャットで返す (客は mod が無くても /h のまま打てる)。
/// ロビーと部屋の管理に使うコマンドは、通常のコマンドの表のうち <see cref="ChatCommand.AnyMode"/> の物がそのまま動く。
/// 試合中はチャットが無いので、使うのはロビーだけ。
/// </summary>
public static class VanillaHnsCommands
{
    private static bool IsEnd(string name) => name.ToLowerInvariant() is "/end" or "/abort" or "/fe" or "/forceend";

    /// <summary>かくれんぼのコマンドなら動かして true。<paramref name="args"/> は /cmd を外した物</summary>
    public static bool TryRun(PlayerControl player, string[] args)
    {
        args = args.Where(a => a != "").ToArray();
        if (args.Length == 0 || player == null) return false;
        bool host = player.AmOwner;
        if (IsEnd(args[0]))
        {
            // 廃村は通常モードの勝者の仕組みを使えないので、かくれんぼの廃村にする
            if (host)
            {
                VanillaHnsGameEnd.Abort("/end");
                return true;
            }
            if (!TownOfHostL.Modules.Moderators.Is(player)) return false;
            // ホストが /end をモデレーターに使わせないようにしている時は、通常モードと同じく断る
            if (ChatCommandTable.Find("/end")?.IsModeratorRestricted == true)
            {
                Utils.SendMessageAutoSplit(GetString("Message.CommandRestricted"), true, sendTo: player.PlayerId);
                return true;
            }
            Logger.Info($"モデレーター {player.Data?.PlayerName}: {string.Join(" ", args)}", "Moderator");
            VanillaHnsGameEnd.Abort($"モデレーター {player.Data?.PlayerName}");
            return true;
        }
        var answer = Answer(args);
        if (answer == null) return false;
        if (host) TownOfHostL.Modules.HostNote.Post(answer);
        else if (ChatCommands.TryTakeReplySlot(player)) VanillaHideAndSeekRoles.SendChatTo(player.OwnerId, answer);
        return true;
    }

    /// <summary>コマンドなら答えを返す。コマンドでなければ null。</summary>
    private static string Answer(string[] args)
    {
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
}
