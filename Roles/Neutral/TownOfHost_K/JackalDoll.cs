using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using UnityEngine;

using TownOfHostL.Roles.Core;
using Hazel;

namespace TownOfHostL.Roles.Neutral;

public sealed class JackalDoll : PortedRole
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(JackalDoll),
            player => new JackalDoll(player),
            CustomRoles.Jackaldoll,
            () => CanVent.GetBool() ? RoleTypes.Engineer : RoleTypes.Crewmate,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.Hamo + 52200,
            SetupOptionItem,
            "jacd",
            "#00b4eb",
                assignInfo: new RoleAssignInfo(CustomRoles.Jackaldoll, CustomRoleTypes.Neutral)
                {
                    AssignCountRule = new(0, 15, 1),
                    // 通常配役は，ジャッカルが存在する場合のみ排出する
                    IsInitiallyAssignableCallBack = () =>
                    {
                        var restrict = OptionOnlyWithJackal?.GetBool() ?? false;
                        if (!restrict) return true;
                        return CustomRoles.Jackal.IsPresent()
                            || CustomRoles.JackalAlien.IsPresent()
                            || CustomRoles.JackalMafia.IsPresent()
                            || CustomRoles.JackalWolf.IsPresent()
                            || CustomRoles.JackalHadouHo.IsPresent();
                    }
                }
        );
    public JackalDoll(PlayerControl player)
    : base(
        RoleInfo,
        player,
        () => HasTask.False
    )
    {
        Holdings.Subscribe(CustomRoleManager.OnPlayerDeadOthers, OnPlayerDeadOthers);
        ApplyJackalKillerCount();
    }
    [Attributes.GameModuleInitializer]
    public static void Init()
    {
        NowSideKickCount = 0;
        BossAndSidekicks.Clear();
        ExiledPlayerInfo = null;
    }
    // 昇格は次のフレームなので、その間に試合の終わりが決まらないよう、親が死んだ時すぐに数え方だけ替える
    void OnPlayerDeadOthers(byte playerId, CustomDeathReason reason)
    {
        if (Player.IsAlive() && BossAndSidekicks.TryGetValue(Player.PlayerId, out var data) && data.Owner == playerId) MyState.SetCountType(CountTypes.Jackal);
    }
    static OptionItem OptionJackaldieMode;
    static OptionItem OptionCountAsJackalKiller;
    static OptionItem OptionCountAsKillerOnlyWhenPromotionEnabled;
    static OptionItem OptionChangeRole;
    static OptionItem OptionSideKickMaxmim;
    static OptionItem OptionOnlyWithJackal;
    static OptionItem CanVent;
    static OptionItem VentCool;
    static OptionItem VentIntime;
    static OptionItem CanVentMove;
    static NetworkedPlayerInfo ExiledPlayerInfo;
    enum Option
    {
        JackaldolldieMode, JackaldollCountAsJackalKiller,
        JackaldollCountAsKillerOnlyWhenPromotionEnabled,
        JackaldollRoleChe, SideKickJackaldollMacCount
    }
    enum Diemode
    {
        NoProcessing,
        FollowingSuicide,
        ChangeRole,
    };
    public static int NowSideKickCount;
    /// <summary>
    /// key→Sidekick
    /// Va→Owner
    /// </summary>
    /// <returns></returns>
    public static Dictionary<byte, (byte Owner, CustomRoles Ownerrole)> BossAndSidekicks = new();
    public static readonly CustomRoles[] ChangeRoles =
    {
        CustomRoles.Crewmate, CustomRoles.Madmate , CustomRoles.Jester, CustomRoles.Opportunist,CustomRoles.Monochromer
    };
    public static int GetSideKickCount()
    {
        if ((CustomRoles.Jackal.IsEnable() && Jackal.OptionCanCreateSidekick.GetBool())
        || (CustomRoles.JackalAlien.IsEnable() && JackalAlien.OptionCanMakeSidekick.GetBool())
        || (CustomRoles.JackalMafia.IsEnable() && JackalMafia.OptionCanMakeSidekick.GetBool())
        || (CustomRoles.JackalWolf.IsEnable() && JackalWolf.OptionHaveRole.GetRole().CanMakeMadmate()))
        {
            // 0%以上なら確認する。
            if (Options.GetRoleChance(CustomRoles.Jackaldoll) > 0)
            {
                return OptionSideKickMaxmim.GetInt();
            }
            // 0%でサイドキックあり得るなら1は返してあげる。
            return 1;
        }
        else return 0;
    }
    private static void SetupOptionItem()
    {
        var cRolesString = ChangeRoles.Select(x => x.ToString()).ToArray();
        OptionSideKickMaxmim = IntegerOptionItem.Create(RoleInfo, Option.SideKickJackaldollMacCount, new(0, 15, 1), 1, false);
        OptionJackaldieMode = StringOptionItem.Create(RoleInfo, Option.JackaldolldieMode, EnumHelper.GetAllNames<Diemode>(), 0, false);
        OptionCountAsJackalKiller = BooleanOptionItem.Create(RoleInfo, Option.JackaldollCountAsJackalKiller, false, false);
        OptionCountAsKillerOnlyWhenPromotionEnabled = BooleanOptionItem.Create(
            RoleInfo, Option.JackaldollCountAsKillerOnlyWhenPromotionEnabled,
            false, false, OptionCountAsJackalKiller);
        OptionChangeRole = StringOptionItem.Create(RoleInfo, Option.JackaldollRoleChe, cRolesString, 3, false)
        .SetEnabled(() => OptionJackaldieMode.GetValue() is 2);
        CanVent = BooleanOptionItem.Create(RoleInfo, GeneralOption.CanVent, false, false);
        VentCool = FloatOptionItem.Create(RoleInfo, GeneralOption.Cooldown, new(0f, 180f, 0.5f), 0f, false, CanVent).SetValueFormat(OptionFormat.Seconds);
        VentIntime = FloatOptionItem.Create(RoleInfo, GeneralOption.EngineerInVentCooldown, new(0f, 180f, 0.5f), 0f, false, CanVent).SetZeroNotation(OptionZeroNotation.Infinity).SetValueFormat(OptionFormat.Seconds);
        CanVentMove = BooleanOptionItem.Create(RoleInfo, "MadmateCanMovedByVent", false, false, CanVent);
        OptionOnlyWithJackal = BooleanOptionItem.Create(RoleInfo, "JackaldollOnlyWithJackal", false, false);
        RoleAddAddons.Create(RoleInfo, MadMate: true);
    }
    public static bool CountAsJackalKiller => OptionCountAsJackalKiller?.GetBool() == true;
    private static bool CountAsKillerOnlyWhenPromotionEnabled
        => OptionCountAsKillerOnlyWhenPromotionEnabled?.GetBool() == true;

    private static bool IsPromotionEnabled(CustomRoles ownerRole) => ownerRole switch
    {
        CustomRoles.Jackal => HamoJackal.OptionSidekickPromotion.GetBool(),
        CustomRoles.JackalMafia => JackalMafia.OptionSidekickPromotion.GetBool(),
        CustomRoles.JackalAlien => JackalAlien.OptionSidekickPromotion.GetBool(),
        _ => false,
    };

    private static bool ShouldCountAsJackalKillerForOwner(CustomRoles? ownerRole)
        => CountAsJackalKiller
        && (!CountAsKillerOnlyWhenPromotionEnabled
            || (ownerRole.HasValue && IsPromotionEnabled(ownerRole.Value)));

    private bool ShouldCountAsJackalKiller()
        => ShouldCountAsJackalKillerForOwner(
            BossAndSidekicks.TryGetValue(Player.PlayerId, out var data) ? data.Ownerrole : null);

    private void ApplyJackalKillerCount()
    {
        MyState.SetCountType(ShouldCountAsJackalKiller() ? CountTypes.Jackal : CountTypes.Crew);
    }
    public override bool CanVentMoving(PlayerPhysics physics, int ventId) => CanVentMove.GetBool();
    public override void ApplyGameOptions(IGameOptions opt)
    {
        AURoleOptions.EngineerCooldown = VentCool.GetFloat();
        AURoleOptions.EngineerInVentMaxTime = VentIntime.GetFloat();
    }
    public static void Sidekick(PlayerControl doll, PlayerControl owner)
    {
        NowSideKickCount++;
        if (BossAndSidekicks.ContainsKey(doll.PlayerId))
        {
            BossAndSidekicks.Remove(doll.PlayerId);
        }

        var state = PlayerState.GetByPlayerId(doll.PlayerId);
        state.SetCountType(ShouldCountAsJackalKillerForOwner(owner.GetCustomRole()) ? CountTypes.Jackal : CountTypes.Crew);

        if (owner.Is(CustomRoles.Jackal))
        {
            if (HamoJackal.OptionSidekickPromotion.GetBool())
            {
                Main.AllPlayerKillCooldown[doll.PlayerId] = Jackal.OptionKillCooldown.GetFloat();
                BossAndSidekicks.Add(doll.PlayerId, (owner.PlayerId, CustomRoles.Jackal));

            }
            if (HamoJackal.OptionSidekickCanSeeOldImpostorTeammates.GetBool())
            {
                foreach (var imp in PlayerState.AllPlayerStates.Where(x => x.Value.MainRoleList.Count > 0 && x.Value.MainRoleList[0].IsImpostor()))
                {
                    if (state.TargetColorData.ContainsKey(imp.Key)) NameColorManager.Remove(doll.PlayerId, imp.Key);
                    NameColorManager.Add(doll.PlayerId, imp.Key, "ffffff");
                }
            }
            if (HamoJackal.OptionImpostorCanSeeNameColor.GetBool())
            {
                foreach (var imp in PlayerState.AllPlayerStates.Where(x => x.Value.MainRoleList.Count > 0 && x.Value.MainRoleList[0].IsImpostor()))
                {
                    var impostorstate = PlayerState.GetByPlayerId(imp.Key);
                    if (impostorstate.TargetColorData.ContainsKey(doll.PlayerId)) NameColorManager.Remove(imp.Key, doll.PlayerId);
                    NameColorManager.Add(imp.Key, doll.PlayerId, "ffffff");
                }
            }
        }
        if (owner.Is(CustomRoles.JackalMafia))
        {
            if (JackalMafia.OptionSidekickPromotion.GetBool())
            {
                Main.AllPlayerKillCooldown[doll.PlayerId] = JackalMafia.OptionKillCooldown.GetFloat();
                BossAndSidekicks.Add(doll.PlayerId, (owner.PlayerId, CustomRoles.JackalMafia));
            }
            if (JackalMafia.OptionSidekickCanSeeOldImpostorTeammates.GetBool())
            {
                foreach (var imp in PlayerState.AllPlayerStates.Where(x => x.Value.MainRoleList.Count > 0 && x.Value.MainRoleList[0].IsImpostor()))
                {
                    if (state.TargetColorData.ContainsKey(imp.Key)) NameColorManager.Remove(doll.PlayerId, imp.Key);
                    NameColorManager.Add(doll.PlayerId, imp.Key, "ffffff");
                }
            }
            if (JackalMafia.OptionImpostorCanSeeNameColor.GetBool())
            {
                foreach (var imp in PlayerState.AllPlayerStates.Where(x => x.Value.MainRoleList.Count > 0 && x.Value.MainRoleList[0].IsImpostor()))
                {
                    var impostorstate = PlayerState.GetByPlayerId(imp.Key);
                    if (impostorstate.TargetColorData.ContainsKey(doll.PlayerId)) NameColorManager.Remove(imp.Key, doll.PlayerId);
                    NameColorManager.Add(imp.Key, doll.PlayerId, "ffffff");
                }
            }
        }
        if (owner.Is(CustomRoles.JackalAlien))
        {
            if (JackalAlien.OptionSidekickPromotion.GetBool())
            {
                Main.AllPlayerKillCooldown[doll.PlayerId] = JackalAlien.OptionKillCooldown.GetFloat();
                BossAndSidekicks.Add(doll.PlayerId, (owner.PlayerId, CustomRoles.JackalAlien));
            }
            if (JackalAlien.OptionSidekickCanSeeOldImpostorTeammates.GetBool())
            {
                foreach (var imp in PlayerState.AllPlayerStates.Where(x => x.Value.MainRoleList.Count > 0 && x.Value.MainRoleList[0].IsImpostor()))
                {
                    if (state.TargetColorData.ContainsKey(imp.Key)) NameColorManager.Remove(doll.PlayerId, imp.Key);
                    NameColorManager.Add(doll.PlayerId, imp.Key, "ffffff");
                }
            }
            if (JackalAlien.OptionImpostorCanSeeNameColor.GetBool())
            {
                foreach (var imp in PlayerState.AllPlayerStates.Where(x => x.Value.MainRoleList.Count > 0 && x.Value.MainRoleList[0].IsImpostor()))
                {
                    var impostorstate = PlayerState.GetByPlayerId(imp.Key);
                    if (impostorstate.TargetColorData.ContainsKey(doll.PlayerId)) NameColorManager.Remove(imp.Key, doll.PlayerId);
                    NameColorManager.Add(imp.Key, doll.PlayerId, "ffffff");
                }
            }
        }

        doll.RpcSetRole(CanVent.GetBool() ? RoleTypes.Engineer : RoleTypes.Crewmate, true);

        foreach (var jackals in Main.AllPlayerControls)
        {
            if (jackals.Is(CountTypes.Jackal))
            {
                NameColorManager.Add(jackals.PlayerId, doll.PlayerId, Utils.GetRoleColorCode(CustomRoles.Jackaldoll));
                NameColorManager.Add(doll.PlayerId, jackals.PlayerId, Utils.GetRoleColorCode(CustomRoles.Jackaldoll));
            }
        }
        //どっちにしろ更新を
        Utils.NotifyRoles();
    }
    public override bool VotingResults(ref NetworkedPlayerInfo Exiled, ref bool IsTie, Dictionary<byte, int> vote, byte[] mostVotedPlayers, bool ClearAndExile)
    {
        ExiledPlayerInfo = Exiled;
        return false;
    }
    public override bool OnCheckMurderAsTarget(MurderInfo info)
    {
        var (killer, target) = info.AppearanceTuple;
        if (BossAndSidekicks.TryGetValue(target.PlayerId, out var data))
        {//サイドキックされて親分に殺されそうとか言う事になるとキルガード
            if (data.Owner == killer.PlayerId)
            {
                info.CanKill = false;
                killer.RpcProtectedMurderPlayer(target);
                return false;
            }
        }
        return true;
    }
    public override void AfterMeetingTasks()
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (BossAndSidekicks.ContainsKey(Player.PlayerId)) return;

        var id = ExiledPlayerInfo?.PlayerId ?? byte.MaxValue;

        if (Main.AllAlivePlayerControls.Any(x => (x.Is(CustomRoles.Jackal) || x.Is(CustomRoles.JackalMafia) || x.Is(CustomRoles.JackalAlien) || x.Is(CustomRoles.JackalWolf) || BossAndSidekicks.ContainsKey(x.PlayerId)) && x.PlayerId != id)) return;

        foreach (var Jd in Main.AllAlivePlayerControls.Where(x => x.Is(CustomRoles.Jackaldoll) && !BossAndSidekicks.ContainsKey(x.PlayerId)))
        {
            switch ((Diemode)OptionJackaldieMode.GetValue())
            {
                case Diemode.FollowingSuicide:
                    //ガードなどは無視
                    _ = new LateTask(() =>
                    {
                        PlayerState.GetByPlayerId(Jd.PlayerId).DeathReason = CustomDeathReason.FollowingSuicide;
                        Jd.RpcExileV3(CustomDeathReason.etc, keepExisting: true);
                        PlayerState.GetByPlayerId(Jd.PlayerId).SetDead(CustomDeathReason.etc, keepExisting: true);
                    }, 3, "JackalDoolFollowSuicide", true);
                    break;
                case Diemode.ChangeRole:
                    Utils.AddGameLog($"JackalDool", Jd.ColoredName() + ":  " + string.Format(GetString("Executioner.ch"), Utils.ColorString(Utils.GetRoleColor(CustomRoles.Jackal), GetString("Jackal")), Translator.GetRoleString($"{ChangeRoles[OptionChangeRole.GetValue()]}").Color(Utils.GetRoleColor(ChangeRoles[OptionChangeRole.GetValue()]))));
                    SendRoleInfoNextMeeting(Player.PlayerId);
                    Jd.RpcChangeRole(ChangeRoles[OptionChangeRole.GetValue()]);
                    Utils.NotifyRoles();
                    break;
            }
        }
    }
    public override void OnFixedUpdate(PlayerControl player)
    {
        ApplyJackalKillerCount();
        if (!player.IsAlive()) return;
        if (!AmongUsClient.Instance.AmHost) return;
        if (GameStates.ExiledAnimate || AntiBlackout.IsCached) return;

        if (BossAndSidekicks.TryGetValue(player.PlayerId, out var data))
        {
            var oya = Utils.GetPlayerById(data.Owner);
            if ((!oya.IsAlive() || oya.GetCustomRole() != data.Ownerrole) )
            {
                MyState.SetCountType(CountTypes.Jackal);
                SendRoleInfoNextMeeting(Player.PlayerId);
                player.RpcChangeRole(data.Ownerrole);

            }
        }
    }
    public override void OverrideShowMainRoleText(ref Color roleColor, ref string roleText)
    {
        if (BossAndSidekicks.ContainsKey(Player.PlayerId))
        {
            roleText = $"☆" + GetString("Jackaldoll");
        }
    }
    public override string GetProgressText(bool comms = false)
    {

        if (BossAndSidekicks.TryGetValue(Player.PlayerId, out var data))
        {
            return Utils.ColorString(Main.PlayerColors[data.Owner], "◎");
        }
        return "";
    }
    protected override void RoleNameAsSeer(PlayerControl seen, ref bool enabled, ref Color roleColor, ref string roleText, ref bool addon)
    {
        addon = false;
        if (seen.Is(CountTypes.Jackal))
            enabled = true;
    }
    protected override void RoleNameAsSeen(PlayerControl seen, ref bool enabled, ref Color roleColor, ref string roleText, ref bool addon)
    {
        addon = false;
        if (seen.Is(CountTypes.Jackal))
            enabled = true;
    }

}
