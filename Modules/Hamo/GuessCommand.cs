using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Class;
using TownOfHostL.Roles.AddOns;
using TownOfHostL.Roles.AddOns.Common;
using static TownOfHostL.Translator;

namespace TownOfHostL;

/// <remarks>
/// TownOfHost-hamo (rar006/TownOfHost-hamo@f7b00a9e Modules/GuessManager.cs) から移した。
/// hamo は属性のゲッサーの 1 会議の上限にも全体の回数 (CanGuessTime) を見ていたので、ここでは 1 会議の回数 (OwnCanGuessTime) を見る。
/// </remarks>
public static class GuessCommand
{
    static readonly Dictionary<byte, int> guessed = new();
    static readonly Dictionary<byte, int> meetingGuessed = new();

    public static void Reset()
    {
        guessed.Clear();
        meetingGuessed.Clear();
    }
    public static void AfterMeeting() => meetingGuessed.Clear();

    public static Dictionary<byte, int> Numbers
        => Main.AllAlivePlayerControls.Where(x => x != null).ToDictionary(x => x.PlayerId, x => (int)x.PlayerId);

    static PlayerControl ByNumber(int num)
        => num is >= 0 and <= byte.MaxValue && Numbers.ContainsKey((byte)num) ? Utils.GetPlayerById((byte)num) : null;

    static bool AddonCanStillGuess(PlayerControl pc)
        => pc != null && pc.IsAlive() && HasAddon(pc)
            && Count(guessed, pc.PlayerId) < GuessLimit(pc);

    internal static bool AddonReady(PlayerControl pc) => AddonCanStillGuess(pc) && Count(meetingGuessed, pc.PlayerId) < MeetingLimit(pc);
    static int MeetingLimit(PlayerControl pc) => (Own(pc, AddOnValues.GuessTimesInMeeting) ?? Guesser.OwnCanGuessTime).GetInt();

    static bool HasAddon(PlayerControl pc) => Betrayer.Has(pc) || (pc.Is(CustomRoles.Guesser) && !Guesser.IsBlockedTeller(pc.GetCustomRole()));
    static Roles.AddOns.Hamo.BetrayGuesserAddOn Betrayer => Roles.AddOns.Hamo.HamoAddOns.BetrayGuesser;

    static OptionItem Own(PlayerControl pc, string name) => AddOnValues.ForRole(pc, CustomRoles.Guesser, name);
    static int GuessLimit(PlayerControl pc)
    {
        if (Betrayer.Has(pc)) return Betrayer.GuessLimit;
        if (Own(pc, AddOnValues.GuessTimes) is not { } own) return Guesser.CanGuessTime.GetInt();
        bool add = AddOnValues.IsStacked(pc.PlayerId, CustomRoles.Guesser) && Own(pc, AddOnValues.AddShots).GetBool();
        return own.GetInt() + (add ? Guesser.CanGuessTime.GetInt() : 0);
    }

    public static bool NeedsNumbers(PlayerControl seer)
    {
        if (seer == null) return false;
        if (BountyGuesser.ShowsNumbers(seer)) return true;
        if (seer.GetRoleClass() is VoteGuesser vg && vg.ShowsNumbers) return true;
        return AddonCanStillGuess(seer);
    }

    public static string NumberPrefix(PlayerControl seer, PlayerControl target, bool isForMeeting)
    {
        if (PlayerIdTag.On) return "";
        if (!isForMeeting || target == null || !target.IsAlive() || !NeedsNumbers(seer)) return "";
        return PlayerIdTag.Tag(target.PlayerId);
    }

    static int Count(Dictionary<byte, int> d, byte id) => d.TryGetValue(id, out var v) ? v : 0;

    static void Error(PlayerControl pc, string key, string titleKey = "GuessErrortitle")
        => Utils.SendMessage(GetString(key), pc.PlayerId, "<#e6b422>" + GetString(titleKey) + "</color>");
    static void Tell(PlayerControl pc, string text, Color color, string titleKey)
        => Utils.SendMessage(text, pc.PlayerId, Utils.ColorString(color, GetString(titleKey)));

    public static void Run(ChatCommandContext c)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        var pc = c.Player;
        if (pc == null || !GameStates.IsInGame) return;
        if (!pc.IsAlive()) return;
        if (!Ready(pc)) return;
        if (!TryParse(c.Arg(1), c.Arg(2), out var target, out var role, out var parseError))
        {
            Utils.SendMessage(parseError, pc.PlayerId, "<#e6b422>" + GetString("GuessErrortitle") + "</color>");
            return;
        }
        Fire(pc, target, role);
    }

    static bool Ready(PlayerControl pc)
    {
        var roleClass = pc.GetRoleClass() as VoteGuesser;
        if (roleClass == null && !HasAddon(pc))
        {
            Utils.SendMessage(GetString("NotGuesserError"), pc.PlayerId, Utils.ColorString(Palette.AcceptedGreen, GetString("NotGuesserErrortitle")));
            return false;
        }
        if (!GameStates.IsMeeting || MeetingHud.Instance == null)
        {
            Error(pc, "GuessErrorNotMeeting");
            return false;
        }
        if (GameStates.ExiledAnimate
            || MeetingHud.Instance.state is MeetingHud.MeetingStates.Results or MeetingHud.MeetingStates.Proceeding)
        {
            Utils.SendMessage(GetString("GuessErrorTuiho"), pc.PlayerId, $"<#ab80c2>{GetString("GuessErrorTuihoTitle")}</color>");
            return false;
        }
        if (!TownOfHostL.Modules.SelfVoteManager.Canuseability())
        {
            Error(pc, "MeetingTime.CannotUse");
            return false;
        }
        return true;
    }

    internal static void Fire(PlayerControl pc, PlayerControl target, CustomRoles role, bool sight = false)
    {
        if (sight && !Ready(pc)) return;
        var roleClass = pc.GetRoleClass() as VoteGuesser;
        bool addon = HasAddon(pc);
        if (target.PlayerId == pc.PlayerId)
        {
            Error(pc, "GuessErrorSelf");
            return;
        }
        // 役職の一覧を開いている間に、相手がほかの人に撃たれていることがある
        if (!target.IsAlive() || target.Data == null || target.Data.Disconnected)
        {
            Error(pc, "GuessError2");
            return;
        }

        if (roleClass != null && (sight ? roleClass.CanSightGuess : roleClass.CanCommandGuess))
        {
            if (!roleClass.TryCommandGuess(target, role, out var error, sight))
                Utils.SendMessage(error, pc.PlayerId, "<#e6b422>" + GetString("GuessErrortitle") + "</color>");
            return;
        }
        if (!addon)
        {
            Error(pc, roleClass.UsesCommand ? "GuessercountError" : "GuessErrorVoteOnly");
            return;
        }
        AddonGuess(pc, target, role);
    }

    static void AddonGuess(PlayerControl pc, PlayerControl target, CustomRoles role)
    {
        if (Count(guessed, pc.PlayerId) >= GuessLimit(pc))
        {
            Tell(pc, GetString("GuessercountError"), Palette.AcceptedGreen, "GuessercountErrorT");
            return;
        }
        if (Count(meetingGuessed, pc.PlayerId) >= MeetingLimit(pc))
        {
            Tell(pc, GetString("GuesserMTGcountError"), Palette.AcceptedGreen, "GuesserMTGcountErrorT");
            return;
        }
        var team = pc.GetCustomRole().GetCustomRoleTypes();
        if (team == CustomRoleTypes.Impostor && role == CustomRoles.Egoist) return;
        if (Blocked(pc, team, target, role)) return;

        if (role == CustomRoles.GM || target.Is(CustomRoles.GM) || (role.IsAddOn() && role != CustomRoles.Lovers) || TownOfHostL.Roles.Crewmate.King.IsGuessImmune(target))
        {
            Error(pc, "GuessErrorCannotGuess");
            return;
        }
        if (target.Is(CustomRoles.Stand))
        {
            var owner = (target.GetRoleClass() as TownOfHostL.Roles.Neutral.Stand)?.GetOwner();
            if (owner != null && owner.Player.IsAlive())
            {
                Utils.SendMessage("<color=#8B4513>" + GetString("MeetingSheriffStandImmune") + "</color>", pc.PlayerId);
                return;
            }
        }
        if (pc.Is(CustomRoles.Egoist) && target.Is(CustomRoleTypes.Impostor) && (Own(pc, AddOnValues.GuessNakama) ?? Guesser.ICanGuessNakama).GetBool()) return;

        if (pc.PlayerId == target.PlayerId) return;
        bool suicide;
        if (role == CustomRoles.Lovers) suicide = !target.Is(CustomRoles.Lovers);
        else suicide = !Hits(target, role);

        if (!suicide)
        {
            if (TownOfHostL.Roles.AddOns.Common.MagicBarrier.Has(target))
            {
                TownOfHostL.Roles.AddOns.Common.MagicBarrier.TellShooter(pc);
                if (TownOfHostL.Roles.AddOns.Common.MagicBarrier.UsesCount)
                {
                    guessed[pc.PlayerId] = Count(guessed, pc.PlayerId) + 1;
                    meetingGuessed[pc.PlayerId] = Count(meetingGuessed, pc.PlayerId) + 1;
                }
                Logger.Info($"{target.GetNameWithRole().RemoveHtmlTags()} はマジックバリアでゲスが効かなかった", "Guesser");
                return;
            }
            var shield = GuessShield.Of(target, pc);
            if (shield is GuessShield.Mode.Block)
            {
                Utils.SendMessage(GetString("GuessShieldBlocked"), pc.PlayerId);
                Logger.Info($"{target.GetNameWithRole().RemoveHtmlTags()} は守られていてゲスが効かなかった", "Guesser");
                return;
            }
            if (shield is GuessShield.Mode.Reflect)
            {
                suicide = true;
                Logger.Info($"{target.GetNameWithRole().RemoveHtmlTags()} は守られていてゲスが跳ね返った", "Guesser");
            }
        }

        guessed[pc.PlayerId] = Count(guessed, pc.PlayerId) + 1;
        meetingGuessed[pc.PlayerId] = Count(meetingGuessed, pc.PlayerId) + 1;

        if (!suicide) Betrayer.OnGuessed(pc);
        var dead = suicide ? pc : target;
        Logger.Info($"{pc.GetNameWithRole().RemoveHtmlTags()} が {target.GetNameWithRole().RemoveHtmlTags()} を {role.Key()} でゲス → {dead.GetNameWithRole().RemoveHtmlTags()} が死ぬ", "Guesser");
        var roleText = Utils.ColorString(Utils.GetRoleColor(role), Utils.GetRoleName(role));
        if (suicide)
            Utils.AddGameLog("Guess", string.Format(GetString("guessfall"), pc.ColoredName(), target.ColoredName(), roleText));
        else
            Utils.AddGameLog("Guess", string.Format(GetString("guesssuccess"), pc.ColoredName(), target.ColoredName()));

        Kill(pc, dead, suicide ? CustomDeathReason.Misfire : CustomDeathReason.Guess);
        Utils.SendMessage(dead.ColoredName() + GetString("Meetingkill"), title: GetString("MSKillTitle"));
        var ghostText = suicide
            ? string.Format(GetString("Rgobaku"), pc.ColoredName(), target.ColoredName(), roleText)
            : string.Format(GetString("RMeetingKill"), pc.ColoredName(), dead.ColoredName());
        _ = new LateTask(() =>
        {
            foreach (var ghost in Main.AllPlayerControls.Where(p => p != null && !p.IsAlive()))
                Utils.SendMessage(ghostText, ghost.PlayerId, GetString("RMSKillTitle"));
        }, 2f, "Guess Msg To Ghosts");
    }

    public static bool Blocked(PlayerControl pc, CustomRoleTypes team, PlayerControl target, CustomRoles role,
        OptionItem ownVanilla = null, OptionItem ownNakama = null, OptionItem ownSnitch = null, OptionItem ownWhite = null)
    {
        bool snitch = target.GetPlayerTaskState()?.IsTaskFinished == true && role == CustomRoles.Snitch;
        bool white = role == CustomRoles.UltraStar;
        bool vanilla = role.IsVanilla();
        OptionItem optSnitch = null, optNakama = null, optWhite = null, optVanilla = null;
        bool nakama = false;
        string teamKey = "";
        Color teamColor = Color.white;
        switch (team)
        {
            case CustomRoleTypes.Crewmate:
                optNakama = Guesser.CCanGuessNakama; optWhite = Guesser.CCanWhiteCrew; optVanilla = Guesser.CCanGuessVanilla;
                nakama = role.IsCrewmate();
                teamKey = "Crewmate"; teamColor = Palette.CrewmateBlue;
                break;
            case CustomRoleTypes.Impostor:
                optSnitch = Guesser.ICanGuessTaskDoneSnitch; optNakama = Guesser.ICanGuessNakama; optWhite = Guesser.ICanWhiteCrew; optVanilla = Guesser.ICanGuessVanilla;
                nakama = role.IsImpostor() && target.Is(CustomRoleTypes.Impostor);
                teamKey = "Impostor"; teamColor = Palette.ImpostorRed;
                break;
            case CustomRoleTypes.Madmate:
                optSnitch = Guesser.MCanGuessTaskDoneSnitch; optNakama = Guesser.MCanGuessNakama; optWhite = Guesser.MCanWhiteCrew; optVanilla = Guesser.MCanGuessVanilla;
                nakama = role.IsImpostorTeam();
                teamKey = "Madmate"; teamColor = new Color32(255, 128, 0, 255);
                break;
            case CustomRoleTypes.Neutral:
                optSnitch = Guesser.NCanGuessTaskDoneSnitch; optWhite = Guesser.NCanWhiteCrew; optVanilla = Guesser.NCanGuessVanilla;
                teamKey = "Neutral"; teamColor = Palette.DisabledGrey;
                break;
        }
        if (ownVanilla != null) (optVanilla, optNakama, optSnitch, optWhite) = (ownVanilla, optNakama == null ? null : ownNakama, optSnitch == null ? null : ownSnitch, ownWhite);
        else if (Own(pc, AddOnValues.GuessNakama) is { } own)
        {
            if (optNakama != null) optNakama = own;
            if (optSnitch != null) optSnitch = Own(pc, AddOnValues.GuessSnitch);
            optWhite = Own(pc, AddOnValues.GuessWhite);
            optVanilla = Own(pc, AddOnValues.GuessVanilla);
        }
        if (snitch && optSnitch != null && !optSnitch.GetBool())
        {
            Tell(pc, string.Format(GetString("GuessSnitch"), GetString(teamKey)), teamColor, "GuessSnitchTitle");
            return true;
        }
        if (nakama && optNakama != null && !optNakama.GetBool())
        {
            Tell(pc, GetString("GuessTeamMate"), teamColor, "GuessTeamMateTitle");
            return true;
        }
        if (white && optWhite != null && !optWhite.GetBool())
        {
            Tell(pc, string.Format(GetString("GuessWhiteRole"), GetString(teamKey)), Utils.GetRoleColor(CustomRoles.UltraStar), "GuessWhiteRoleTitle");
            return true;
        }
        if (vanilla && optVanilla != null && !optVanilla.GetBool())
        {
            Utils.SendMessage(GetString("GuessVanillaRoleTitle"), pc.PlayerId, Utils.ColorString(Utils.GetRoleColor(role), GetString("GuessVanillaRole")));
            return true;
        }
        return false;
    }

    public static bool Hits(PlayerControl target, CustomRoles role)
    {
        var actual = target.GetCustomRole();
        return target.Is(role) || actual.AliasOf() == role || VanillaBase(actual) == VanillaBase(role) || Roles.Crewmate.MagicalGirl.IsMatchedGuess(target, role);
    }

    static CustomRoles VanillaBase(CustomRoles role)
    {
        var name = role.Key();
        if (name.StartsWith("Normal") && RoleIds.TryParse(name[6..], out var vanilla) && vanilla.IsVanilla()) return vanilla;
        return role;
    }

    static bool TryVanillaName(string input, out CustomRoles role)
    {
        role = CustomRoles.NotAssigned;
        var name = input.Trim();
        foreach (CustomRoles r in RoleIds.All)
        {
            if (!r.IsVanilla()) continue;
            var key = r.Key();
            if (name.Equals(key, StringComparison.OrdinalIgnoreCase)
                || name == GetString(key)
                || name == GetString(key, SupportedLangs.Japanese)
                || name.Equals(GetString(key, SupportedLangs.English), StringComparison.OrdinalIgnoreCase))
            {
                role = RoleIds.TryParse("Normal" + key, out var normal) ? normal : r;
                return true;
            }
        }
        return false;
    }

    public static void Kill(PlayerControl killer, PlayerControl target, CustomDeathReason reason)
    {
        target.SetRealKiller(killer, true);
        target.Data.IsDead = true;
        target.RpcExileV3(reason);
        CustomRoleManager.CheckMurderInfos[target.PlayerId] = new MurderInfo(killer, target, target, target);
        CustomRoleManager.OnMurderPlayer(target, target);

        Main.AllPlayerControls.Do(pc => pc.KillFlash());

        if (MeetingHud.Instance != null)
        {
            foreach (var va in MeetingHud.Instance.playerStates)
            {
                if (va.VotedForId != target.PlayerId) continue;
                var voter = Utils.GetPlayerById(va.PlayerId);
                if (voter == null) continue;
                MeetingHud.Instance.RpcClearVote(voter.PlayerId);
            }
        }
        TownOfHostL.Modules.MeetingVoteManager.OnMeetingKill(target.PlayerId);
    }

    static readonly string[][] ColorWords =
    {
        new[] { "レッド", "赤", "red" },
        new[] { "ブルー", "青", "blue" },
        new[] { "グリーン", "緑", "green" },
        new[] { "ピンク", "桃", "pink" },
        new[] { "オレンジ", "橙", "orange" },
        new[] { "イエロー", "黄", "yellow" },
        new[] { "ブラック", "黒", "black" },
        new[] { "ホワイト", "白", "white" },
        new[] { "パープル", "紫", "purple" },
        new[] { "ブラウン", "茶", "brown" },
        new[] { "シアン", "水", "cyan" },
        new[] { "ライム", "黄緑", "lime" },
        new[] { "マルーン", "小豆", "maroon" },
        new[] { "ローズ", "薄桃", "rose" },
        new[] { "バナナ", "ばなーぬ", "banana" },
        new[] { "グレー", "灰", "gray", "grey" },
        new[] { "タン", "tan" },
        new[] { "コーラル", "珊瑚", "coral" },
    };

    public static PlayerControl FindTarget(string who)
    {
        if (string.IsNullOrWhiteSpace(who)) return null;
        if (int.TryParse(who, out var num)) return ByNumber(num);
        return FindByColor(who);
    }

    static PlayerControl FindByColor(string word)
    {
        var w = word.Trim().ToLowerInvariant();
        if (w.Length == 0) return null;
        int best = -1, bestLen = 0;
        for (int id = 0; id < ColorWords.Length; id++)
        {
            var names = ColorWords[id].Append(Palette.GetColorName(id)).Where(x => !string.IsNullOrEmpty(x)).Select(x => x.ToLowerInvariant());
            foreach (var name in names)
            {
                if (w == name || (w.Contains(name) && name.Length > bestLen))
                {
                    if (w == name) return Main.AllAlivePlayerControls.FirstOrDefault(p => p.Data.DefaultOutfit.ColorId == id);
                    best = id; bestLen = name.Length;
                }
            }
        }
        return best < 0 ? null : Main.AllAlivePlayerControls.FirstOrDefault(p => p.Data.DefaultOutfit.ColorId == best);
    }

    public static bool TryParse(string who, string roleName, out PlayerControl target, out CustomRoles role, out string error)
    {
        target = null;
        role = CustomRoles.NotAssigned;
        error = GetString("GuessError1");
        if (string.IsNullOrWhiteSpace(who) || string.IsNullOrWhiteSpace(roleName)) return false;

        target = int.TryParse(who, out var num) ? ByNumber(num) : FindByColor(who);

        if (target == null || !target.IsAlive() || target.Data.Disconnected)
        {
            error = GetString("GuessError2");
            return false;
        }
        if (roleName.StartsWith("#") && int.TryParse(roleName[1..], out var roleNumber) && RoleIds.Exists((CustomRoles)roleNumber))
            role = (CustomRoles)roleNumber;
        else if (!TryVanillaName(roleName, out role) && !ChatCommands.TryGetRoleByName(roleName, out role))
        {
            error = GetString("GuessError1");
            return false;
        }
        error = "";
        return true;
    }
}
