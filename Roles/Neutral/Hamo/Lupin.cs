using TownOfHostL.Core.Win;
using System.Linq;
using AmongUs.GameOptions;
using Hazel;
using UnityEngine;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Modules.SelfVoteManager;

namespace TownOfHostL.Roles.Neutral;

public sealed class Lupin : PortedRole, IKiller, ISelfVoter, IGavelInMeeting
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Lupin),
            player => new Lupin(player),
            CustomRoles.Lupin,
            () => RoleTypes.Shapeshifter,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.Hamo + 93200,
            SetupOptionItem,
            "lup",
            "#3b5ba5",
            isDesyncImpostor: true,
            countType: CountTypes.Crew,
            winTakeOvers: [new(WinTakeOverStage.AfterSoloWins, 240, (ref GameOverReason reason, CustomWinner team) => CheckWin(ref reason))]
        );

    internal static OptionItem OptionAwakenTime;
    static OptionItem OptionShapeCooldown;
    static OptionItem OptionShapeDuration;
    internal static OptionItem OptionArseneCooldown;
    enum OptionName { LupinAwakenTime, LupinShapeCooldown, LupinShapeDuration, LupinArseneCooldown }

    static void SetupOptionItem()
    {
        SoloWinOption.Create(RoleInfo, defo: 35);
        OptionAwakenTime = FloatOptionItem.Create(RoleInfo, OptionName.LupinAwakenTime, new(0f, 180f, 1f), 10f, false).SetValueFormat(OptionFormat.Seconds);
        OptionShapeCooldown = FloatOptionItem.Create(RoleInfo, OptionName.LupinShapeCooldown, new(0f, 255f, 1f), 15f, false).SetValueFormat(OptionFormat.Seconds);
        OptionShapeDuration = FloatOptionItem.Create(RoleInfo, OptionName.LupinShapeDuration, new(0f, 255f, 1f), 12f, false).SetValueFormat(OptionFormat.Seconds);
        OptionArseneCooldown = FloatOptionItem.Create(RoleInfo, OptionName.LupinArseneCooldown, new(0f, 180f, 1f), 20f, false).SetValueFormat(OptionFormat.Seconds);
    }

    public Lupin(PlayerControl player) : base(RoleInfo, player, () => HasTask.False)
    {
        markedTarget = byte.MaxValue;
        arseneId = byte.MaxValue;
    }

    public static Lupin Instance => CustomRoleManager.AllActiveRoles.Values.OfType<Lupin>().FirstOrDefault();

    byte markedTarget;
    byte arseneId;
    float awakenUntil = -1f;
    bool killedThisAwaken;

    public bool IsAwakened => Time.time < awakenUntil;
    public bool CanUseKillButton() => Player.IsAlive() && IsAwakened && !killedThisAwaken;
    public bool CanUseSabotageButton() => false;
    public bool CanUseImpostorVentButton() => false;
    public float CalculateKillCooldown() => 0.1f;

    public override void ApplyGameOptions(IGameOptions opt)
    {
        AURoleOptions.ShapeshifterCooldown = OptionShapeCooldown.GetFloat();
        AURoleOptions.ShapeshifterDuration = OptionShapeDuration.GetFloat();
    }

    static bool CanBecomeArsene(CustomRoles role) => role is not (CustomRoles.Jester or CustomRoles.Terrorist or CustomRoles.Lupin);

    GavelState IGavelUser.Gavel => new(arseneId == byte.MaxValue);
    public override bool CheckAnyVote(byte votedForId, PlayerControl voter)
    {
        if (!Canuseability() || voter.PlayerId != Player.PlayerId || !Player.IsAlive() || arseneId != byte.MaxValue) return true;
        if (CheckSelfVoteMode(Player, votedForId, out var status))
        {
            if (status is VoteStatus.Self) Utils.SendMessage(GetString("LupinSelectMode"), Player.PlayerId);
            if (status is VoteStatus.Skip) Utils.SendMessage(GetString("VoteSkillFin"), Player.PlayerId);
            if (status is VoteStatus.Vote)
            {
                var t = Utils.GetPlayerById(votedForId);
                if (t == null || !CanBecomeArsene(t.GetCustomRole())) Utils.SendMessage(GetString("LupinCantMark"), Player.PlayerId);
                else
                {
                    markedTarget = votedForId;
                    Utils.SendMessage(string.Format(GetString("LupinMarked"), t.Data?.PlayerName), Player.PlayerId);
                }
            }
            SetMode(Player, status is VoteStatus.Self);
            return false;
        }
        return true;
    }

    protected override void OnTick(float seconds)
    {
        if (markedTarget != byte.MaxValue && arseneId == byte.MaxValue)
        {
            var t = Utils.GetPlayerById(markedTarget);
            if (t != null && !t.IsAlive())
            {
                arseneId = markedTarget;
                markedTarget = byte.MaxValue;
                GhostAbility.Make(t, CustomRoles.Arsene);
                Utils.SendMessage(GetString("ArseneBorn"), t.PlayerId);
                Utils.SendMessage(string.Format(GetString("LupinArseneBorn"), t.Data?.PlayerName), Player.PlayerId);
            }
        }
        if (awakenUntil > 0f && !IsAwakened)
        {
            awakenUntil = -1f;
            Utils.NotifyRoles(SpecifySeer: Player);
        }
    }

    public void Awaken()
    {
        if (!Player.IsAlive()) return;
        awakenUntil = Time.time + OptionAwakenTime.GetFloat();
        killedThisAwaken = false;
        Player.SetKillCooldown(0.1f);
        Utils.NotifyRoles(SpecifySeer: Player);
    }

    public void OnMurderPlayerAsKiller(MurderInfo info)
    {
        if (!info.DoKill || !info.CanKill) return;
        killedThisAwaken = true;
    }

    public override bool OnCheckMurderAsTarget(MurderInfo info) => !IsAwakened || info.IsSuicide;

    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (isForMeeting || !IsAwakened || seen.PlayerId != Player.PlayerId) return "";
        return Utils.ColorString(RoleInfo.RoleColor, GetString("LupinAwakened"));
    }


    public static bool CheckWin(ref GameOverReason reason)
    {
        var lupin = Instance;
        if (lupin == null || !lupin.Player.IsAlive()) return false;
        if (CustomWinnerHolder.WinnerTeam != CustomWinner.Crewmate) return false;
        if (reason == GameOverReason.CrewmatesByTask) return false;
        if (!CustomWinnerHolder.ResetAndSetAndChWinner(CustomWinner.Lupin, lupin.Player.PlayerId)) return false;
        CustomWinnerHolder.NeutralWinnerIds.Add(lupin.Player.PlayerId);
        if (lupin.arseneId != byte.MaxValue)
        {
            CustomWinnerHolder.WinnerIds.Add(lupin.arseneId);
            CustomWinnerHolder.AdditionalWinnerRoles.Add(CustomRoles.Arsene);
        }
        reason = GameOverReason.ImpostorsByKill;
        return true;
    }

}

public static class Arsene
{
    public static void UseAbility(PlayerControl pc, PlayerControl target)
    {
        if (pc == null || !pc.Is(CustomRoles.Arsene)) return;
        pc.RpcResetAbilityCooldown();
        var lupin = Lupin.Instance;
        if (lupin == null || target == null || target.PlayerId != lupin.Player.PlayerId || lupin.IsAwakened) return;
        lupin.Awaken();
        Logger.Info($"アルセーヌ {pc.Data?.PlainName()} がルパンを覚醒させた", "Arsene");
    }
}
