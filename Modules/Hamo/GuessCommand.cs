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

/// <summary>
/// 会議中のチャットの /bt (番号か色) (役職名) で役職を当てる。属性のゲッサーと、撃ち方を「コマンド」にした役職のゲッサー
/// (ナイスゲッサー・イビルゲッサー・マッドゲッサー) が使う。番号はロビーや試合中に名前の前に出る ID (PlayerIdTag・PlayerId) と同じ。
/// 自分の番号は撃てない。
/// </summary>
/// <remarks>
/// TownOfHost-hamo (rar006/TownOfHost-hamo@f7b00a9e Modules/GuessManager.cs) から移した。
/// hamo は属性のゲッサーの 1 会議の上限にも全体の回数 (CanGuessTime) を見ていたので、ここでは 1 会議の回数 (OwnCanGuessTime) を見る。
/// </remarks>
public static class GuessCommand
{
    // 属性のゲッサーが撃った回数 (試合全体・この会議)
    static readonly Dictionary<byte, int> guessed = new();
    static readonly Dictionary<byte, int> meetingGuessed = new();

    public static void Reset()
    {
        guessed.Clear();
        meetingGuessed.Clear();
    }
    /// <summary>会議が終わった時。1 会議の回数を戻す</summary>
    public static void AfterMeeting() => meetingGuessed.Clear();

    /// <summary>撃つ時の番号 (PlayerId → 番号)。ロビー・試合中に名前の前に出る ID (PlayerIdTag) と同じ数で、生きている人だけ</summary>
    public static Dictionary<byte, int> Numbers
        => Main.AllAlivePlayerControls.Where(x => x != null).ToDictionary(x => x.PlayerId, x => (int)x.PlayerId);

    /// <summary>番号から生きている人を引く (無ければ null)</summary>
    static PlayerControl ByNumber(int num)
        => num is >= 0 and <= byte.MaxValue && Numbers.ContainsKey((byte)num) ? Utils.GetPlayerById((byte)num) : null;

    /// <summary>属性のゲッサーで、まだ撃てるか (番号を見せるか)</summary>
    static bool AddonCanStillGuess(PlayerControl pc)
        => pc != null && pc.IsAlive() && HasAddon(pc)
            && Count(guessed, pc.PlayerId) < GuessLimit(pc);

    /// <summary>属性のゲッサーで、この会議でまだ撃てるか</summary>
    internal static bool AddonReady(PlayerControl pc) => AddonCanStillGuess(pc) && Count(meetingGuessed, pc.PlayerId) < MeetingLimit(pc);
    static int MeetingLimit(PlayerControl pc) => (Own(pc, AddOnValues.GuessTimesInMeeting) ?? Guesser.OwnCanGuessTime).GetInt();

    static bool HasAddon(PlayerControl pc) => Betrayer.Has(pc) || (pc.Is(CustomRoles.Guesser) && !Guesser.IsBlockedTeller(pc.GetCustomRole()));
    static Roles.AddOns.Hamo.BetrayGuesserAddOn Betrayer => Roles.AddOns.Hamo.HamoAddOns.BetrayGuesser;

    /// <summary>役職のスイッチで付いた人の値 (付いていなければ null)</summary>
    static OptionItem Own(PlayerControl pc, string name) => AddOnValues.ForRole(pc, CustomRoles.Guesser, name);
    /// <summary>1 試合で撃てる回数。「弾丸を補充する」なら、無作為に配られた分に足す</summary>
    static int GuessLimit(PlayerControl pc)
    {
        if (Betrayer.Has(pc)) return Betrayer.GuessLimit;
        if (Own(pc, AddOnValues.GuessTimes) is not { } own) return Guesser.CanGuessTime.GetInt();
        bool add = AddOnValues.IsStacked(pc.PlayerId, CustomRoles.Guesser) && Own(pc, AddOnValues.AddShots).GetBool();
        return own.GetInt() + (add ? Guesser.CanGuessTime.GetInt() : 0);
    }

    /// <summary>番号 (ID) を名前の前に付けて見せる必要がある人か。属性のゲッサー・役職のゲッサー (撃ち方を問わない)・バウンティゲッサー</summary>
    public static bool NeedsNumbers(PlayerControl seer)
    {
        if (seer == null) return false;
        // バウンティゲッサー (/bg) も同じ番号で選ぶ
        if (BountyGuesser.ShowsNumbers(seer)) return true;
        if (seer.GetRoleClass() is VoteGuesser vg && vg.ShowsNumbers) return true;
        return AddonCanStillGuess(seer);
    }

    /// <summary>会議の名前の前に付ける番号。ゲッサー用の別の番号は出さず、ロビーと同じ ID の表示 (PlayerIdTag) を出す。
    /// 設定「プレイヤーの ID を名前に付ける」が ON なら全員に出ているので、ここでは何も足さない</summary>
    public static string NumberPrefix(PlayerControl seer, PlayerControl target, bool isForMeeting)
    {
        if (PlayerIdTag.On) return "";
        if (!isForMeeting || target == null || !target.IsAlive() || !NeedsNumbers(seer)) return "";
        // 自分の名前にも付ける (ロビーと同じ。投票で撃つ時は、役職を選ぶ一覧で自分の番号も使う)
        return PlayerIdTag.Tag(target.PlayerId);
    }

    static int Count(Dictionary<byte, int> d, byte id) => d.TryGetValue(id, out var v) ? v : 0;

    static void Error(PlayerControl pc, string key, string titleKey = "GuessErrortitle")
        => Utils.SendMessage(GetString(key), pc.PlayerId, "<#e6b422>" + GetString(titleKey) + "</color>");
    static void Tell(PlayerControl pc, string text, Color color, string titleKey)
        => Utils.SendMessage(text, pc.PlayerId, Utils.ColorString(color, GetString(titleKey)));

    /// <summary>/bt の処理 (ホストの側)</summary>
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

    // 今、当てられる場面か。だめな時は本人に理由を送って false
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
        // 能力を使えない会議 (初手強制会議・革命会議・アサシン会議) では撃てない
        if (!TownOfHostL.Modules.SelfVoteManager.Canuseability())
        {
            Error(pc, "MeetingTime.CannotUse");
            return false;
        }
        return true;
    }

    /// <summary>相手と役職が決まった後の、撃つ処理 (/bt と会議の照準)</summary>
    /// <param name="sight">会議の照準 (<see cref="Modules.GuessSight"/>) から撃った</param>
    internal static void Fire(PlayerControl pc, PlayerControl target, CustomRoles role, bool sight = false)
    {
        if (sight && !Ready(pc)) return;
        var roleClass = pc.GetRoleClass() as VoteGuesser;
        bool addon = HasAddon(pc);
        // 自分には撃てない (撃たずに知らせるだけ。回数も使わない)
        if (target.PlayerId == pc.PlayerId)
        {
            Error(pc, "GuessErrorSelf");
            return;
        }

        // 役職のゲッサーで、撃ち方にコマンドが入っていて、まだ撃てる時は役職のほうで撃つ
        if (roleClass != null && (sight ? roleClass.CanSightGuess : roleClass.CanCommandGuess))
        {
            if (!roleClass.TryCommandGuess(target, role, out var error, sight))
                Utils.SendMessage(error, pc.PlayerId, "<#e6b422>" + GetString("GuessErrortitle") + "</color>");
            return;
        }
        if (!addon)
        {
            // 役職のゲッサーだけで、コマンドでは撃てない (撃ち方が投票だけ・もう撃てない)
            Error(pc, roleClass.UsesCommand ? "GuessercountError" : "GuessErrorVoteOnly");
            return;
        }
        AddonGuess(pc, target, role);
    }

    /// <summary>属性のゲッサーの撃ち方 (hamo と同じ決まり)</summary>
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

        // 当たっていても、守られている人は撃てない (撃った人に跳ね返す)
        if (!suicide)
        {
            // マジックバリア: ゲッサーで死なない。撃った人に知らせ、回数を使わせる (設定)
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
        Logger.Info($"{pc.GetNameWithRole().RemoveHtmlTags()} が {target.GetNameWithRole().RemoveHtmlTags()} を {role} でゲス → {dead.GetNameWithRole().RemoveHtmlTags()} が死ぬ", "Guesser");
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

    /// <summary>陣営ごとの「撃てない物」。止めた時は理由を送って true</summary>
    /// <remarks>役職のゲッサーは、役職ごとの設定を渡す</remarks>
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

    /// <summary>当たりか。別の役職の姿 (殺した後の猫など) は元の役職でも当たり</summary>
    public static bool Hits(PlayerControl target, CustomRoles role)
    {
        var actual = target.GetCustomRole();
        return target.Is(role) || actual.AliasOf() == role || VanillaBase(actual) == VanillaBase(role) || Roles.Crewmate.MagicalGirl.IsMatchedGuess(target, role);
    }

    /// <summary>
    /// 本編の役職と、その Normal 版 (インポスター と 通常インポスター など) は同じ役職として当てる。
    /// 名前が違う組 (Impostor と NormalImpostor) は AliasOf でつながらず、本編のインポスターを「通常インポスター」で撃つと外れていた (2026-12-16 の報告)
    /// </summary>
    static CustomRoles VanillaBase(CustomRoles role)
    {
        var name = role.ToString();
        if (name.StartsWith("Normal") && Enum.TryParse<CustomRoles>(name[6..], out var vanilla) && vanilla.IsVanilla()) return vanilla;
        return role;
    }

    /// <summary>本編の役職の名前そのもの (「インポスター」など) を、その役職として読む。役職の一覧には本編の役職が無く、似た名前の役職が何個も当たって撃てなかった</summary>
    static bool TryVanillaName(string input, out CustomRoles role)
    {
        role = CustomRoles.NotAssigned;
        var name = input.Trim();
        foreach (CustomRoles r in Enum.GetValues(typeof(CustomRoles)))
        {
            if (!r.IsVanilla()) continue;
            var key = r.ToString();
            if (name.Equals(key, StringComparison.OrdinalIgnoreCase)
                || name == GetString(key)
                || name == GetString(key, SupportedLangs.Japanese)
                || name.Equals(GetString(key, SupportedLangs.English), StringComparison.OrdinalIgnoreCase))
            {
                // Normal 版があればそちらで読む (設定の「本編の役職を撃てる」の扱いを、一覧から選んだ時と同じにする。当たりは VanillaBase で同じになる)
                role = Enum.TryParse<CustomRoles>("Normal" + key, out var normal) ? normal : r;
                return true;
            }
        }
        return false;
    }

    /// <summary>会議中に撃って死なせる (役職のゲッサーと同じやり方)</summary>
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

    // 色の名前 (ColorId の順)。日本語・英語・hamo の呼び方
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

    /// <summary>「番号か色」で生きている人を 1 人引く (/bg)。見つからなければ null</summary>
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
        // 長い呼び方から見る (「黄緑」を「黄」や「緑」と取り違えない)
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

    /// <summary>「番号か色」と「役職名か #役職の番号」を読む</summary>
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
        if (roleName.StartsWith("#") && int.TryParse(roleName[1..], out var roleNumber) && Enum.IsDefined(typeof(CustomRoles), roleNumber))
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
