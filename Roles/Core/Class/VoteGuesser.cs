using System;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

using static TownOfHostL.Translator;
using TownOfHostL.Roles.Neutral;

namespace TownOfHostL.Roles.Core.Class;

public abstract class VoteGuesser : RoleBase
{
    public VoteGuesser(
        SimpleRoleInfo roleInfo,
        PlayerControl player,
        Func<HasTask> hasTasks = null,
        bool? hasAbility = null
    )
    : base(
        roleInfo,
        player,
        hasTasks,
        hasAbility)
    {
        NumOfGuess = 1;
        MultipleInMeeting = false;

        guesserInfo = null;

        selecting = false;
        voted = false;
        guessed = false;
        targetGuess = null;
        targetForRole = null;
    }

    protected int NumOfGuess = 1;
    protected bool MultipleInMeeting = false;
    // 1 会議で撃てる回数と、撃てない相手 (役職ごとの設定。持たない役職は null)
    private OptionItem[] limits;
    private int guessedInMeeting;
    private static readonly System.Collections.Generic.Dictionary<CustomRoles, OptionItem[]> LimitsOf = new();
    private static readonly string[] LimitNames = { "CanGuessVanilla", "CanGuessNakama", "CanGuessTaskDoneSnitch", "CanWhiteCrew" };
    protected static void SetupLimits(SimpleRoleInfo info)
    {
        var made = new OptionItem[LimitNames.Length + 1];
        made[0] = IntegerOptionItem.Create(info, "OwnCanGuessTime", new(0, 15, 1), 0, false).SetZeroNotation(OptionZeroNotation.Off).SetValueFormat(OptionFormat.Times);
        for (int i = 0; i < LimitNames.Length; i++) made[i + 1] = BooleanOptionItem.Create(info, LimitNames[i], true, false);
        LimitsOf[info.RoleName] = made;
    }
    protected void UseLimits(CustomRoles role) => limits = LimitsOf.GetValueOrDefault(role);
    private bool UsedUpInMeeting => limits != null && limits[0].GetInt() > 0 ? guessedInMeeting >= limits[0].GetInt() : guessed && !MultipleInMeeting;

    protected bool HideMisfire = false;
    protected bool GuessAfterVote = false;
    protected bool AlwaysSuicide = false;
    /// <summary>撃ち方 (0: 自分に投票・1: チャットの /bt・2: どちらでも)</summary>
    protected int GuessMethod = 0;
    public static readonly string[] GuessMethodSelections = { "GuessMethodVote", "GuessMethodCommand", "GuessMethodBoth" };
    public bool UsesVote => GuessMethod != 1;
    public bool UsesCommand => GuessMethod != 0;
    public bool CanCommandGuess => UsesCommand && CanGuessNow;
    private bool CanGuessNow => Player != null && Player.IsAlive() && NumOfGuess > 0 && !UsedUpInMeeting;
    // 照準で撃てるか (役職ごとの設定)。撃ち方の設定とは別に使える
    private static readonly System.Collections.Generic.Dictionary<CustomRoles, OptionItem> SightOf = new();
    protected static void SetupSight(SimpleRoleInfo info) => SightOf[info.RoleName] = BooleanOptionItem.Create(info, "GuesserSight", true, false);
    /// <summary>会議の照準 (<see cref="TownOfHostL.Modules.GuessSight"/>) で、今撃てるか</summary>
    public bool CanSightGuess => CanGuessNow && SightOf.TryGetValue(Player.GetCustomRole(), out var sight) && sight.GetBool();
    /// <summary>まだ弾が残っているか (会議の名前の前に、ロビーと同じ ID を出す。撃ち方を問わない)</summary>
    public bool ShowsNumbers => Player != null && Player.IsAlive() && NumOfGuess > 0;

    private GuesserInfo guesserInfo;

    private bool selecting = false;
    private bool guessed = false;
    private bool voted = false;
    private PlayerControl targetGuess = null;
    private PlayerControl targetForRole = null;

    public override string GetProgressText(bool comms = false) => Utils.ColorString(NumOfGuess > 0 ? Color.yellow : Color.gray, $"({NumOfGuess})");
    // 番号は役職の欄には出さず、ロビーと同じ ID を名前の前に出す (GuessCommand.NumberPrefix)
    public override bool CheckVoteAsVoter(PlayerControl votedFor)
    {
        if (Player == null) return true;
        // Ensure meeting context exists to avoid nulls when accessed later
        if (MeetingHud.Instance == null) return true;

        if (NumOfGuess <= 0) return true;
        // 能力を使えない会議 (初手強制会議・革命会議・アサシン会議) では、ほかの自投票の役職と同じく普通の投票として扱う
        if (!TownOfHostL.Modules.SelfVoteManager.Canuseability()) return true;
        if (UsedUpInMeeting) return true;
        // 撃ち方がコマンドだけの時は、自分への投票も普通の投票
        if (!UsesVote) return true;

        // Ensure helper object exists when needed
        if (guesserInfo == null) guesserInfo = new();

        string formatTag = $"<size=70%><line-height=1.96pic>";

        if (selecting)
        {
            if (votedFor == null)
            {
                selecting = false;
                targetGuess = null;
                targetForRole = null;

                Utils.SendMessageAutoSplit($"{formatTag}{GetString("Message.GuesserSelectionCancel")}", true, "", Player.PlayerId, formatTag);
                SendMessageGuide();
                return false;
            }

            if (targetGuess == null)
            {
                if (votedFor.PlayerId == Player.PlayerId)
                {
                    selecting = false;
                    targetGuess = null;
                    targetForRole = null;
                    Utils.SendMessageAutoSplit($"{formatTag}{GetString("Message.GuesserSelectionSelfSelect")}", true, "", Player.PlayerId, formatTag);
                    return DoVote();
                }
                targetGuess = votedFor;
                guesserInfo.ResetList();
                Logger.Info($"GuesserSetTarget1 guesser: {Player?.name}, target: {targetGuess?.name}", "Guesser.CheckVoteAsVoter");
            }
            else
            {
                targetForRole = votedFor;
                Logger.Info($"GuesserSetTarget2 guesser: {Player?.name}, target: {targetForRole?.name}", "Guesser.CheckVoteAsVoter");
            }

            if (targetGuess == null)
            {
                Utils.SendMessageAutoSplit($"{formatTag}{GetString("Message.GuesserSelectionTarget")}", true, "", Player.PlayerId, formatTag);
                return false;
            }
            if (targetForRole == null)
            {
                Utils.SendMessageAutoSplit($"{formatTag}{string.Format(GetString("Message.GuesserSelectionRole"), targetGuess.name, guesserInfo.PageNo, guesserInfo.GetRoleGuide())}", true, "", Player.PlayerId, formatTag);
                return false;
            }

            Logger.Info($"GuesserSelectMeetingEnd guesser: {Player?.name}, target: {targetGuess?.name}, {targetForRole?.name}", "Guesser.CheckVoteAsVoter");

            var role = guesserInfo.GetRole(targetForRole);

            if (role == CustomRoles.NotAssigned)
            {
                Logger.Info($"InvalidSelection playerId: {targetForRole?.PlayerId}", "Guesser.CheckVoteAsVoter");
                targetForRole = null;
                return false; //無効選択
            }
            if (role == CustomRoles.DummyNext)
            {
                Logger.Info($"NextPage pageNo: {guesserInfo.PageNo}", "Guesser.CheckVoteAsVoter");
                guesserInfo.NextPage();
                Utils.SendMessageAutoSplit($"{formatTag}{string.Format(GetString("Message.GuesserSelectionRole"), targetGuess.name, guesserInfo.PageNo, guesserInfo.GetRoleGuide())}", true, "", Player.PlayerId, formatTag);
                return false;
            }

            if (targetGuess == null || !targetGuess.IsAlive() || targetGuess.Data == null || targetGuess.Data.Disconnected)
            {
                selecting = false;
                targetGuess = null;
                targetForRole = null;

                Utils.SendMessageAutoSplit($"{formatTag}{GetString("Message.GuesserSelectionCancel")}", true, "", Player.PlayerId, formatTag);
                SendMessageGuide();
                return false;
            }

            UseGuesserAbility(role);

            selecting = false;
            targetGuess = null;
            targetForRole = null;
            SendMessageGuide();

            return false;
        }
        if (votedFor == null) return DoVote();
        if (Player.PlayerId == votedFor.PlayerId && NumOfGuess > 0)
        {
            Logger.Info($"GuesserSelectStart guesser: {Player?.name}", "Guesser.CheckVoteAsVoter");

            selecting = true;
            if (guesserInfo == null) guesserInfo = new();
            else guesserInfo.ResetList();
            Utils.SendMessageAutoSplit($"{formatTag}{GetString("Message.GuesserSelectionTarget")}", true, "", Player.PlayerId, formatTag);

            return false;
        }

        return DoVote();
    }
    private bool DoVote()
    {
        if (!GuessAfterVote) return true;

        var vote = !voted;
        voted = true;
        if (MeetingHud.Instance != null)
        {
            _ = After(() =>
            {
                if (MeetingHud.Instance != null)
                {
                    MeetingHud.Instance.RpcClearVote(Player.PlayerId);
                }
            }, 0.5f, "GuesserClearVote");
        }

        return vote;
    }
    private void UseGuesserAbility(CustomRoles role)
    {
        if (limits != null && GuessCommand.Blocked(Player, Player.GetCustomRole().GetCustomRoleTypes(), targetGuess, role, limits[1], limits[2], limits[3], limits[4])) return;
        // 守られている人は撃てない (撃たれないなら撃っていない扱い・跳ね返すなら撃った人が死ぬ)
        bool hit = GuessCommand.Hits(targetGuess, role) && !AlwaysSuicide;
        if (hit && targetGuess.PlayerId != Player.PlayerId)
        {
            // マジックバリア: ゲッサーで死なない。撃った人に知らせ、回数を使わせる (設定)
            if (TownOfHostL.Roles.AddOns.Common.MagicBarrier.Has(targetGuess))
            {
                TownOfHostL.Roles.AddOns.Common.MagicBarrier.TellShooter(Player);
                if (TownOfHostL.Roles.AddOns.Common.MagicBarrier.UsesCount)
                {
                    guessed = true;
                    guessedInMeeting++;
                    NumOfGuess--;
                }
                Logger.Info($"{targetGuess.GetNameWithRole().RemoveHtmlTags()} はマジックバリアでゲスが効かなかった", "Guesser");
                return;
            }

            var shield = GuessShield.Of(targetGuess, Player);
            if (shield is GuessShield.Mode.Block)
            {
                Utils.SendMessage(GetString("GuessShieldBlocked"), Player.PlayerId);
                Logger.Info($"{targetGuess.GetNameWithRole().RemoveHtmlTags()} は守られていてゲスが効かなかった", "Guesser");
                return;
            }
            if (shield is GuessShield.Mode.Reflect) hit = false;
        }
        guessed = true;
        guessedInMeeting++;
        NumOfGuess--;

        PlayerControl target;
        if (hit)
        {
            target = targetGuess;
            RpcGuesserMurderPlayer(target, CustomDeathReason.Shot);
        }
        else
        {
            target = Player;
            var reason = CustomDeathReason.Misfire;
            if (HideMisfire) reason = CustomDeathReason.Shot;
            RpcGuesserMurderPlayer(target, reason);
        }
        SendGuessedMessage(target);
    }
    public bool TryCommandGuess(PlayerControl target, CustomRoles role, out string error, bool sight = false)
    {
        error = "";
        if (!(sight ? CanSightGuess : CanCommandGuess))
        {
            error = GetString(UsesCommand ? "GuessercountError" : "GuessErrorVoteOnly");
            return false;
        }
        if (target == null || !target.IsAlive() || target.Data == null || target.Data.Disconnected)
        {
            error = GetString("GuessError2");
            return false;
        }
        if (target.PlayerId == Player.PlayerId)
        {
            error = GetString("GuessErrorSelf");
            return false;
        }
        if (role == CustomRoles.GM || target.Is(CustomRoles.GM) || role.IsAddOn() || TownOfHostL.Roles.Crewmate.King.IsGuessImmune(target))
        {
            error = GetString("GuessErrorCannotGuess");
            return false;
        }
        selecting = false;
        targetForRole = null;
        targetGuess = target;
        Logger.Info($"GuesserCommand guesser: {Player?.name}, target: {target?.name}, role: {role}", "Guesser.TryCommandGuess");
        UseGuesserAbility(role);
        targetGuess = null;
        if (Player.IsAlive()) SendMessageGuide();
        return true;
    }
    private void SendMessageGuide()
    {
        string formatTag = $"<size=70%><line-height=1.96pic>";

        if (NumOfGuess > 0 && !UsedUpInMeeting)
        {
            var key = GuessMethod switch { 1 => "Message.GuesserCommandGuide", 2 => "Message.GuesserBothGuide", _ => "Message.SelfVoteForActivate" };
            Utils.SendMessageAutoSplit($"{formatTag}{GetString(key)}", true, "", Player.PlayerId, formatTag);
        }
        else
        {
            Utils.SendMessageAutoSplit($"{formatTag}{GetString("Message.SelfVoteUsed")}", true, "", Player.PlayerId, formatTag);
        }
    }
    private void SendGuessedMessage(PlayerControl target)
    {
        string decoration = $"<color=#ffff00><size=100%>{GetString("Message.GuesserAbilityUse")}</size></color>\n";

        string targetText = $"{Palette.GetColorName(target.Data.DefaultOutfit.ColorId)} {target.GetPlainName()}";
        targetText = Utils.ColorString(Palette.PlayerColors[target.Data.DefaultOutfit.ColorId], targetText);

        targetText = $"<size=100%>{targetText}\n<color=#ffffff> {GetString("Message.GuesserDead")}</color></size>";

        string dispText = $"{decoration}\n{targetText}\n";
        string chatText = "\n\n";

        PlayerControl sender = TownOfHostL.Core.ChatSenderName.Sender();
        string name = sender.Data.PlayerName;
        ChatCommands.SendCustomChat(dispText, chatText, name, sender);
    }
    public override void OnStartMeeting()
    {
        SendMessageGuide();
    }
    public override void AfterMeetingTasks()
    {
        selecting = false;
        guessed = false;
        guessedInMeeting = 0;
        voted = false;
        targetGuess = null;
        targetForRole = null;

        guesserInfo = null;
    }
    public override string GetSuffix(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        if (!isForMeeting || !TownOfHostL.Modules.SelfVoteManager.Canuseability()) return "";
        if (seer == null || seen != seer) return "";
        if (!seer.IsAlive()) return "";
        if (NumOfGuess <= 0) return "";

        if (guesserInfo == null) guesserInfo = new();
        return $"<color=#ff8000>{GetString(UsesVote ? "Message.SelfVoteSuffix" : "Message.GuesserCommandSuffix")}</color>";
    }
    public void RpcGuesserMurderPlayer(PlayerControl target, CustomDeathReason reason)
        => GuessCommand.Kill(Player, target, reason);
    /// <summary>ゲッサーが選べる役職 (この部屋で出る役職と、そこから変わる役職)</summary>
    /// <param name="withVanilla">ただのクルー・インポスターも先頭に入れる (/bt では名前で撃てる)</param>
    public static List<CustomRoles> GuessRoles(bool withVanilla = false)
    {
        var roleList = new List<CustomRoles>();
        if (withVanilla) { roleList.Add(CustomRoles.Crewmate); roleList.Add(CustomRoles.Impostor); }
        // 設定画面と同じ順 (区分ごと) に並べる。組の役職から出る役職は、元の役職の所に並ぶ
        foreach (CustomRoles enabled in RoleOrder.Sort(CustomRolesHelper.AllStandardRoles.Where(r => r.IsEnable())))
        {
            // 別の役職の姿は元の役職として並べる (同じ名前が 2 つ並ばないように)
            var alias = enabled.AliasOf();
            var role = alias != CustomRoles.NotAssigned ? alias : enabled;
            var assign = role.GetRoleAssignInfo()?.AssignUnitRoles;
            if (assign != null)
            {
                foreach (var targetRole in assign)
                {
                    if (targetRole != CustomRoles.Crewmate && targetRole != CustomRoles.Impostor && !roleList.Contains(targetRole))
                        roleList.Add(targetRole);
                }
            }
            foreach (var targetRole in GetAdditionalRole(role))
            {
                if (targetRole != CustomRoles.Crewmate && targetRole != CustomRoles.Impostor && !roleList.Contains(targetRole))
                    roleList.Add(targetRole);
            }
        }
        return roleList;
    }
    private static CustomRoles[] GetAdditionalRole(CustomRoles role)
    {
        switch (role)
        {
            case CustomRoles.ChainShifter: return ChainShifter.AdditionalRoles;
            case CustomRoles.Jackal: return Jackal.AdditionalRoles;
            case CustomRoles.Executioner: return Executioner.AdditionalRoles;
            case CustomRoles.Lawyer: return Lawyer.AdditionalRoles;
        }
        return Array.Empty<CustomRoles>();
    }
    private class GuesserInfo
    {
        public Dictionary<byte, int> PlayerNumbers;
        private List<CustomRoles> roleList;
        private List<(PlayerControl target, int number, CustomRoles role)> dispList = new();

        private int indexDisplayed = -1;
        public int PageNo = 0;

        public GuesserInfo()
        {
            SetPlayerNumbers();
            SetRoleList();
            SetDispList();
        }
        public void ResetList()
        {
            indexDisplayed = -1;
            PageNo = 0;
            SetDispList();
        }
        public void NextPage()
        {
            SetDispList();
        }
        private void SetPlayerNumbers()
        {
            // /bt の番号と同じ物 (ロビーと同じ ID)
            PlayerNumbers = new(GuessCommand.Numbers);
        }
        private void SetRoleList() => roleList = GuessRoles();
        private void SetDispList()
        {
            CustomRoles role;
            int index;
            int indexRole;

            dispList = new();

            var allAlive = Main.AllAlivePlayerControls;
            if (allAlive == null) return;
            var targetList = allAlive.Where(x => x != null && x.Data != null && !x.Data.Disconnected).OrderBy(x => x.PlayerId).ToList();

            if (roleList == null) roleList = new();

            if (indexDisplayed >= roleList.Count - 1)
            {
                indexDisplayed = -1;
                PageNo = 0;
            }
            PageNo++;
            index = 0;
            indexRole = indexDisplayed + index + 1;
            foreach (var target in targetList)
            {
                if (!PlayerNumbers.TryGetValue(target.PlayerId, out int number)) continue;

                if (index >= targetList.Count - 1 && (PageNo > 1 || indexRole < roleList.Count - 1))
                {
                    role = CustomRoles.DummyNext;
                }
                else if (indexRole >= roleList.Count)
                {
                    role = CustomRoles.NotAssigned;
                }
                else
                {
                    role = roleList[indexRole];
                    indexDisplayed = indexRole;
                }
                dispList.Add((target, number, role));

                index++;
                indexRole++;
            }
        }
        public string GetRoleGuide()
        {
            if (dispList == null || dispList.Count == 0) return string.Empty;
            string text;

            StringBuilder sb = new();
            foreach (var info in dispList)
            {
                if (info.role == CustomRoles.NotAssigned) continue;

                if (info.role == CustomRoles.DummyNext)
                {
                    text = $"\n{info.number} {GetString("Message.NextPage")}";
                }
                else
                {
                    text = $"\n{info.number} {Utils.GetRoleName(info.role)}";
                }
                sb.Append(text);
                Logger.Info($"dispRole {text}", "Guesser.RoleText");
            }
            return sb.ToString();
        }
        public CustomRoles GetRole(PlayerControl target)
        {
            if (dispList == null) return CustomRoles.NotAssigned;
            var info = dispList.FirstOrDefault(x => x.target == target);
            if (info.target == null) return CustomRoles.NotAssigned;
            return info.role;
        }
    }
}
