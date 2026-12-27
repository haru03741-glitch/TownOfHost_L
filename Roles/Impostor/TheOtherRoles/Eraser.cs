using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using Hazel;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using TownOfHostL.Roles.Crewmate;
using TownOfHostL.Roles.Madmate;

namespace TownOfHostL.Roles.Impostor;

public sealed class Eraser : PortedRole, IImpostor, IUsePhantomButton
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Eraser),
            player => new Eraser(player),
            CustomRoles.Eraser,
            () => RoleTypes.Phantom,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.Hamo + 3600,
            SetupOptionItem,
            "Er"
        );
    public Eraser(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
        KillCooldown = OptionKillCoolDown.GetFloat();
        AbilityCoolDown = OptionAbilityCoolDown.GetFloat();
        MaxUseCount = OptionUseCount.GetInt();
        CanDelCrew = OptionCanDelCrewmate.GetBool();
        CanDelSheriffRole = OptionCanDelSheriffRole.GetBool();
        CanDelMad = OptionCanDelMadmate.GetBool();
        CanDelNeu = OptionCanDelNeutral.GetBool();
        CanDelAddon = OptionCanDelAddon.GetBool();
        DeltimingAfterMeeting = OptionDeltimingAfterMeeting.GetBool();

        UseCount = 0;
        EraseTargets.Clear();
        EraseMarkTargets.Clear();
        TryedEraseds.Clear();
        Erasedtargets.Clear();
    }
    static OptionItem OptionKillCoolDown; static float KillCooldown;
    static OptionItem OptionAbilityCoolDown; static float AbilityCoolDown;
    static OptionItem OptionUseCount; static int MaxUseCount;
    static OptionItem OptionCanDelCrewmate; static bool CanDelCrew;
    static OptionItem OptionCanDelSheriffRole; static bool CanDelSheriffRole;
    static OptionItem OptionCanDelMadmate; static bool CanDelMad;
    static OptionItem OptionCanDelNeutral; static bool CanDelNeu;
    static OptionItem OptionCanDelAddon; static bool CanDelAddon;

    static OptionItem OptionDeltimingAfterMeeting; static bool DeltimingAfterMeeting;

    int UseCount;//使用回数
    List<byte> EraseTargets = new();//消す用。
    List<byte> EraseMarkTargets = new();//消す予定の人のマーク
    List<byte> TryedEraseds = new();//消したと思ってる人のマーク
    public static List<byte> Erasedtargets = new();

    static List<CustomRoles> IsSheriffRole =
    [CustomRoles.Sheriff, CustomRoles.MeetingSheriff, CustomRoles.WolfBoy];

    enum OptionName
    {
        EraserDelTimingAfterMeeting,
        EraserCanDelCrewmate,
        EraserCanDelSheriffRole,
        EraserCanDelMadmate,
        EraserCanDelNeutral,
        EraserCanDelAddon
    }

    private static void SetupOptionItem()
    {
        OptionKillCoolDown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, OptionBaseCoolTime, 20f, false)
                .SetValueFormat(OptionFormat.Seconds);
        OptionAbilityCoolDown = FloatOptionItem.Create(RoleInfo, GeneralOption.Cooldown, OptionBaseCoolTime, 20f, false)
                .SetValueFormat(OptionFormat.Seconds);
        OptionUseCount = IntegerOptionItem.Create(RoleInfo, GeneralOption.OptionCount, new(1, 20, 1), 2, false).SetValueFormat(OptionFormat.Times);
        OptionCanDelAddon = BooleanOptionItem.Create(RoleInfo, OptionName.EraserCanDelAddon, false, false);
        OptionDeltimingAfterMeeting = BooleanOptionItem.Create(RoleInfo, OptionName.EraserDelTimingAfterMeeting, false, false);
        OptionCanDelCrewmate = BooleanOptionItem.Create(RoleInfo, OptionName.EraserCanDelCrewmate, true, false);
        OptionCanDelSheriffRole = BooleanOptionItem.Create(RoleInfo, OptionName.EraserCanDelSheriffRole, true, false);
        OptionCanDelMadmate = BooleanOptionItem.Create(RoleInfo, OptionName.EraserCanDelMadmate, false, false);
        OptionCanDelNeutral = BooleanOptionItem.Create(RoleInfo, OptionName.EraserCanDelNeutral, false, false);
    }
    public float CalculateKillCooldown() => KillCooldown;
    public override void ApplyGameOptions(IGameOptions opt) => AURoleOptions.PhantomCooldown = AbilityCoolDown;
    public void OnClick(ref bool AdjustKillCooldown, ref bool? ResetCooldown)
    {
        AdjustKillCooldown = true;
        ResetCooldown = false;

        var target = Player.GetKillTarget(true);
        if (!target.IsAlive()) return;
        if (EraseMarkTargets.Contains(target.PlayerId)) return;
        if (MaxUseCount <= UseCount) return;
        if (target.GetRoleClass() is MadPsycho ms)
        {
            ms.Psycho(Player, 1);
            return;
        }

        AdjustKillCooldown = false;
        ResetCooldown = true;
        UseCount++;

        EraseMarkTargets.Add(target.PlayerId);//マークつける用
        EraseTargets.Add(target.PlayerId);//消す予定の人

        After(() =>
            Player.SetKillCooldown(target: target), Main.LagTime, "EraserNoyatu");

        if (!DeltimingAfterMeeting) RpcErasePlayer();

        Utils.NotifyRoles(Player);
    }
    bool IUsePhantomButton.IsPhantomRole => MaxUseCount > UseCount;
    void ErasePlayer()
    {
        if (!Player.IsAlive()) return;
        foreach (var player in Main.AllPlayerControls.Where(x => EraseTargets.Contains(x.PlayerId)))
        {
            if (player == null) continue;
            Logger.Info($"{Player?.Data?.PlainName()} => {player?.Data?.PlainName()}を消そうとしてる！", "Eraser");

            var role = player.GetCustomRole();
            //インポスターならキャンセル
            if (player.IsTeammate(Player) && !SuddenDeath.Active) continue;
            if (player.IsAlive() is false) continue;//既に死んでたら役職を消さない。

            //消したと思ってるリスト
            TryedEraseds.Add(player.PlayerId);
            //クルーでクルー消せないなら
            if (role.IsCrewmate() && !CanDelCrew) continue;
            //シェリフ系役職で消せないなら
            if (IsSheriffRole.Contains(role) && !CanDelSheriffRole) continue;
            //マッドメイト系でマッドメイト消せないなら
            if (role.IsMadmate() && !CanDelMad) continue;
            //ニュートラルでニュートラル消せないなら
            if (role.IsNeutral() && !CanDelNeu) continue;

            Utils.AddGameLog("Eraser", string.Format(GetString("EraserMeg"), Player.ColoredName(), player.ColoredName()));
            Logger.Info($"{Player?.Data?.PlainName()} => {player?.Data?.PlainName()}をのロールをクルーに", "Eraser");

            //ホストのみ実行
            if (AmongUsClient.Instance.AmHost)
            {
                if (Walkure.TryRejectRoleChange(Player, player, Walkure.RoleChangeSource.Impostor)) break;
                Erasedtargets.Add(player.PlayerId);
                player.RpcChangeRole(SuddenDeath.Active || (Player.Is(CustomRoles.JackalWolf) && player.Is(CustomRoleTypes.Impostor)) ? CustomRoles.Impostor : CustomRoles.Crewmate);
            }
            var addons = player.GetPlayerState().SubRoles;
            if (CanDelAddon) addons.Do(x => player.GetPlayerState().RemoveSubRole(x));
        }
        EraseTargets.Clear();
    }

    public override void AfterMeetingTasks()
    {
        if (DeltimingAfterMeeting) ErasePlayer();
    }
    public override string GetProgressText(bool comms = false) => $"<color=#{(MaxUseCount <= UseCount ? "758593" : "ff1919")}>({UseCount}/{MaxUseCount})</color>";
    public override string GetMark(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;

        //消された人
        if (TryedEraseds.Contains(seen.PlayerId)) return "<color=#ff1919>□</color>";

        //死んでたら消す予定の人の処理をしない
        if (!Player.IsAlive()) return "";

        //消す予定の人
        if (EraseMarkTargets.Contains(seen.PlayerId)) return "<color=#ff1919>■</color>";
        return "";
    }
    public override string GetAbilityButtonText() => GetString("EraserAbility");
    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (seen.PlayerId != seer.PlayerId || isForMeeting || MaxUseCount <= UseCount || !Player.IsAlive()) return "";

        if (isForHud) return GetString("PhantomButtonKilltargetLowertext");
        return $"<size=50%>{GetString("PhantomButtonKilltargetLowertext")}</size>";
    }

    void RpcErasePlayer()
    {
        if (!AmongUsClient.Instance.AmHost) return;
        ErasePlayer();
    }

    enum RPC_Types
    {
        ErasePlayer,
        UseAbility,
    }
}
