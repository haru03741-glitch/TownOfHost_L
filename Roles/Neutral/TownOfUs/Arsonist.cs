using System.Collections.Generic;
using UnityEngine;
using AmongUs.GameOptions;

using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Madmate;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Neutral;
public sealed class Arsonist : RoleBase, IKiller, IUsePhantomButton
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Arsonist),
            player => new Arsonist(player),
            CustomRoles.Arsonist,
            () => OptionFireByButton.GetBool() ? RoleTypes.Phantom : RoleTypes.Impostor,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.NeuTOH + 400,
            SetupOptionItem,
            "アーソニスト",
            "#ff6633",
            true,
            introSound: () => GetIntroSound(RoleTypes.Crewmate),
            flags: RoleFlags.DirectKill
        );
    public Arsonist(PlayerControl player)
    : base(
        RoleInfo,
        player,
        () => HasTask.False
    )
    {
        DouseTime = OptionDouseTime.GetFloat();
        DouseCooldown = OptionDouseCooldown.GetFloat();

        TargetInfo = null;
        IsDoused = new(GameData.Instance.PlayerCount);
    }
    private static OptionItem OptionDouseTime;
    private static OptionItem OptionDouseCooldown;
    private static OptionItem OptionRange, OptionCanVent, OptionSeesAlive, OptionFireByButton;

    enum OptionName
    {
        ArsonistDouseTime,
        ArsonistRange,
        ArsonistFireOnclick,
        ArsonistCanSeeAllplayer
    }
    private static float DouseTime;
    private static float DouseCooldown;

    public class TimerInfo
    {
        public byte TargetId;
        public float Timer;
        public TimerInfo(byte targetId, float timer)
        {
            TargetId = targetId;
            Timer = timer;
        }
    }
    public bool CanKill { get; private set; } = false;
    private TimerInfo TargetInfo;
    public Dictionary<byte, bool> IsDoused;

    private static void SetupOptionItem()
    {
        OptionDouseTime = FloatOptionItem.Create(RoleInfo, OptionName.ArsonistDouseTime, new(1f, 10f, 1f), 3f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionDouseCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.Cooldown, new(5f, 100f, 1f), 10f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionRange = FloatOptionItem.Create(RoleInfo, OptionName.ArsonistRange, new(1.25f, 5f, 0.25f), 1.75f, false)
            .SetValueFormat(OptionFormat.Multiplier);
        OptionSeesAlive = BooleanOptionItem.Create(RoleInfo, OptionName.ArsonistCanSeeAllplayer, true, false);
        OptionCanVent = BooleanOptionItem.Create(RoleInfo, GeneralOption.CanVent, false, false);
        OptionFireByButton = BooleanOptionItem.Create(RoleInfo, OptionName.ArsonistFireOnclick, false, false);
        OverrideKilldistance.Create(RoleInfo);
    }
    public override bool NeedsSeenNames => true;

    public override void Add()
    {
        foreach (var ar in Main.AllPlayerControls)
            IsDoused.Add(ar.PlayerId, false);
    }
    public bool CanUseKillButton() => !IsDouseDone(Player);
    public float CalculateKillCooldown() => DouseCooldown;
    public override string GetProgressText(bool comms = false)
    {
        var doused = GetDousedPlayerCount();
        return Utils.ColorString(RoleInfo.RoleColor.ShadeColor(0.25f), $"[{doused.Item1}/{(OptionSeesAlive.GetBool() || GameStates.IsMeeting ? doused.Item2.ToString() : "?")}]");
    }
    public override void ApplyGameOptions(IGameOptions opt)
    {
        opt.SetVision(false);
        AURoleOptions.PhantomCooldown = IsDouseDone(Player) ? 1f : 255f;
    }
    public void OnCheckMurderAsKiller(MurderInfo info)
    {
        var (killer, target) = info.AttemptTuple;

        if (target.GetRoleClass() is MadPsycho psycho && psycho.CanPsycho())
        {
            info.DoKill = false;
            psycho.Psycho(killer, 1);
            return;
        }
        Logger.Info("Arsonist start douse", "OnCheckMurderAsKiller");
        killer.SetKillCooldown(DouseTime);
        if (!IsDoused[target.PlayerId] && TargetInfo == null)
        {
            TargetInfo = new(target.PlayerId, 0f);
            Utils.NotifyRoles(SpecifySeer: killer);
        }
        info.DoKill = false;
    }
    public override void OnReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target)
    {
        TargetInfo = null;
    }
    public override void OnFixedUpdate(PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost) return;

        if (GameStates.IsInTask && TargetInfo != null)
        {
            if (!Player.IsAlive())
            {
                TargetInfo = null;
                Utils.NotifyRoles(SpecifySeer: Player);
            }
            else
            {
                var ar_target = Utils.GetPlayerById(TargetInfo.TargetId);
                var ar_time = TargetInfo.Timer;
                if (!ar_target.IsAlive())
                {
                    TargetInfo = null;
                }
                else if (ar_time >= DouseTime)
                {
                    Player.SetKillCooldown();
                    TargetInfo = null;
                    IsDoused[ar_target.PlayerId] = true;
                    if (OptionFireByButton.GetBool() && IsDouseDone(Player)) Player.RpcResetAbilityCooldown(sync: true);
                    Utils.NotifyRoles();
                }
                else
                {
                    float dis;
                    dis = Vector2.Distance(Player.transform.position, ar_target.transform.position);
                    if (dis <= OptionRange.GetFloat())
                    {
                        TargetInfo.Timer += Time.fixedDeltaTime;
                    }
                    else
                    {
                        TargetInfo = null;
                        Utils.NotifyRoles(SpecifySeer: Player);

                        Logger.Info($"Canceled: {Player.GetNameWithRole()}", "Arsonist");
                    }
                }
            }
        }
    }
    public override bool OnEnterVent(PlayerPhysics physics, int ventId)
    {
        if (GameStates.IsInGame && IsDouseDone(Player) && !OptionFireByButton.GetBool())
        {
            RPC.PlaySound(Player.PlayerId, Sounds.KillSound);
            CustomWinnerHolder.ResetAndSetAndChWinner(CustomWinner.Arsonist, Player.PlayerId);
            return true;
        }
        return OptionCanVent.GetBool();
    }
    bool IUsePhantomButton.UseOneclickButton => OptionFireByButton.GetBool();
    bool IUsePhantomButton.IsPhantomRole => OptionFireByButton.GetBool();
    void IUsePhantomButton.OnClick(ref bool AdjustKillCooldown, ref bool? ResetCooldown)
    {
        if (!GameStates.IsInGame || !IsDouseDone(Player)) return;
        RPC.PlaySound(Player.PlayerId, Sounds.KillSound);
        CustomWinnerHolder.ResetAndSetAndChWinner(CustomWinner.Arsonist, Player.PlayerId);
    }
    public bool OverrideKillButtonText(out string text)
    {
        text = GetString("ArsonistDouseButtonText");
        return true;
    }

    public override string GetMark(PlayerControl seer, PlayerControl seen, bool isForMeeting = false)
    {
        seen ??= seer;

        if (IsDousedPlayer(seen.PlayerId))
            return Utils.ColorString(RoleInfo.RoleColor, "▲");
        if (!isForMeeting && TargetInfo?.TargetId == seen.PlayerId)
            return Utils.ColorString(RoleInfo.RoleColor, "△");

        return "";
    }
    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        if (!Player.IsAlive()) return "";
        if (isForMeeting) return "";
        seen ??= seer;
        if (!Is(seer) || !Is(seen)) return "";

        return IsDouseDone(Player) ? Utils.ColorString(RoleInfo.RoleColor, GetString(OptionFireByButton.GetBool() ? "UseOnclick" : "EnterVentToWin")) : "";
    }
    public bool IsDousedPlayer(byte targetId) => IsDoused.TryGetValue(targetId, out bool isDoused) && isDoused;
    public static bool IsDouseDone(PlayerControl player)
    {
        if (player.GetRoleClass() is not Arsonist arsonist) return false;
        var count = arsonist.GetDousedPlayerCount();
        return count.Item1 == count.Item2;
    }
    public (int, int) GetDousedPlayerCount()
    {
        int doused = 0, all = 0;
        foreach (var pc in Main.AllAlivePlayerControls)
        {
            if (pc.PlayerId == Player.PlayerId) continue;

            all++;
            if (IsDoused.TryGetValue(pc.PlayerId, out var isDoused) && isDoused)
                doused++;
        }

        return (doused, all);
    }
}