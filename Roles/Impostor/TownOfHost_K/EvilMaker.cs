using AmongUs.GameOptions;
using Hazel;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using TownOfHostL.Roles.Crewmate;

namespace TownOfHostL.Roles.Impostor;

public sealed class EvilMaker : PortedRole, IImpostor, IUsePhantomButton
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(EvilMaker),
            player => new EvilMaker(player),
            CustomRoles.EvilMaker,
            () => RoleTypes.Phantom,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.Hamo + 4200,
            SetupOptionItem,
            "Em"
        );
    public EvilMaker(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
        KillCooldown = OptionKillCoolDown.GetFloat();
        AbilityCooldown = OptionAbilityCoolDown.GetFloat();

        Used = false;
    }
    static OptionItem OptionKillCoolDown; static float KillCooldown;
    static OptionItem OptionAbilityCoolDown; static float AbilityCooldown;
    bool Used;
    private static void SetupOptionItem()
    {
        OptionKillCoolDown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, OptionBaseCoolTime, 20f, false)
                .SetValueFormat(OptionFormat.Seconds);
        OptionAbilityCoolDown = FloatOptionItem.Create(RoleInfo, GeneralOption.Cooldown, OptionBaseCoolTime, 20f, false)
                .SetValueFormat(OptionFormat.Seconds);
    }
    public float CalculateKillCooldown() => KillCooldown;
    bool IUsePhantomButton.IsPhantomRole => !Used;
    bool IUsePhantomButton.IsresetAfterKill => false;
    public override void ApplyGameOptions(IGameOptions opt) => AURoleOptions.PhantomCooldown = AbilityCooldown;
    public void OnClick(ref bool AdjustKillCooldown, ref bool? ResetCooldown)
    {
        ResetCooldown = true;

        if (Used) return;

        var target = Player.GetKillTarget(true);
        if (target == null) return;
        if (Player.Is(CustomRoles.JackalWolf) && Neutral.Jackal.RefusesMate(Neutral.JackalWolf.OptionNoOthersMate, target)) return;
        if ((target.GetCustomRole() is CustomRoles.SKMadmate or CustomRoles.MadProxy or CustomRoles.King or CustomRoles.Merlin or CustomRoles.AlienHijack || target.IsTeammate(Player)) && !SuddenDeath.Active) return;

        Used = true;
        AdjustKillCooldown = false;
        if (SuddenDeath.TeamMode)
        {
            SuddenDeath.JoinTeam(target, Player);
        }

        After(() => Player.SetKillCooldown(target: target), Main.LagTime, "");
        target.RpcProtectedMurderPlayer(Player);
        target.RpcProtectedMurderPlayer(target);
        Utils.AddGameLog($"SideKick", string.Format(GetString("log.Sidekick"), target.ColoredName() + $"({RoleText.GetRoleNameText(target.PlayerId)})", Player.ColoredName()));
        target.RpcChangeRole(Player.Is(CustomRoles.JackalWolf) ? CustomRoles.Jackaldoll : CustomRoles.SKMadmate);
        if (Player.Is(CustomRoles.JackalWolf))
        {
            SendRoleInfoNextMeeting(target.PlayerId);
            Neutral.JackalDoll.Sidekick(target, Player);
            Utils.MarkEveryoneDirtySettings();
            AdjustKillCooldown = true;
            return;
        }
        NameColorManager.Add(Player.PlayerId, target.PlayerId, "#ff1919");
        NameColorManager.Add(target.PlayerId, Player.PlayerId, "#ff1919");
        SendRoleInfoNextMeeting(target.PlayerId);

        target.RpcSetRole(CustomRoles.SKMadmate.GetRoleInfo()?.BaseRoleType() ?? RoleTypes.Crewmate, true);
        Main.SKMadmateNowCount++;
        target.MarkDirtySettings();
        Utils.NotifyRoles();
        AdjustKillCooldown = true;
    }
    public override string GetAbilityButtonText() => GetString("Sidekick");
    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (seen.PlayerId != seer.PlayerId || isForMeeting || !Used || Options.CanMakeMadmateCount.GetInt() <= Main.SKMadmateNowCount || !Player.IsAlive()) return "";

        if (isForHud) return GetString("PhantomButtonSideKick");
        return $"<size=50%>{GetString("PhantomButtonSideKick")}</size>";
    }

}
