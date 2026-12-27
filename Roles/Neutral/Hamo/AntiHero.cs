using System.Collections.Generic;

using AmongUs.GameOptions;



using TownOfHostL.Modules;

using TownOfHostL.Roles.Core;

using TownOfHostL.Roles.Core.Interfaces;



namespace TownOfHostL.Roles.Neutral;



public sealed class AntiHero : RoleBase, IAdditionalWinner, IKiller

{

    // 役職の元: TownOfHost-hamo
    public static readonly SimpleRoleInfo RoleInfo =

        SimpleRoleInfo.Create(
            typeof(AntiHero),
            player => new AntiHero(player),
            CustomRoles.AntiHero,
            () => RoleTypes.Impostor,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.Hamo + 85500,
            SetupOptionItem,
            "ah",
            "#c23616",
            isDesyncImpostor: true
        );



    public AntiHero(PlayerControl player) : base(RoleInfo, player)

    {

        remainingKillCount = OptionKillUseCount.GetInt();

        lastKilledWinner = null;

        turnsSinceLastKill = int.MaxValue;

        hasKilledEver = false;

    }



    private static readonly Dictionary<byte, byte> MarkedTargetOwners = new();



    [Attributes.GameModuleInitializer]

    public static void Init()

    {

        MarkedTargetOwners.Clear();

        // 試合の始めに 1 度だけ登録する共有の処理 (役職が外れても残す)
        CustomRoleManager.MarkOthers.Add(GetMarkOthers); // 役職が外れても残す
        CustomRoleManager.EveryoneNeedsSeenNamesOthers.Add(() => OptionMarkVisible.GetBool() && MarkedTargetOwners.Count > 0); // 役職が外れても残す

    }



    static OptionItem OptionKillCooldown;

    static OptionItem OptionKillUseCount;

    static OptionItem OptionMarkVisible;

    static OptionItem OptionMarkClearOnDeath;
    static OptionItem OptionNoKillCrewWin;



    enum OptionName

    {

        AntiHeroKillCooldown,

        AntiHeroKillUseCount,

        AntiHeroMarkVisible,

        AntiHeroMarkClearOnDeath,
        AntiHeroNoKillCrewWin,
    }



    static void SetupOptionItem()

    {

        OptionKillCooldown = FloatOptionItem.Create(RoleInfo, OptionName.AntiHeroKillCooldown,

            new(0f, 180f, 1f), 40f, false)

            .SetValueFormat(OptionFormat.Seconds);

        OptionKillUseCount = IntegerOptionItem.Create(RoleInfo, OptionName.AntiHeroKillUseCount,

            new(0, 99, 1), 3, false)

            .SetValueFormat(OptionFormat.Times);

        SoloWinOption.Create(RoleInfo, defo: 35);

        OptionMarkVisible = BooleanOptionItem.Create(RoleInfo, OptionName.AntiHeroMarkVisible, true, false);

        OptionMarkClearOnDeath = BooleanOptionItem.Create(RoleInfo, OptionName.AntiHeroMarkClearOnDeath, true, false);
        OptionNoKillCrewWin = BooleanOptionItem.Create(RoleInfo, OptionName.AntiHeroNoKillCrewWin, true, false);

    }



    private int remainingKillCount;

    private CustomWinner? lastKilledWinner;

    private int turnsSinceLastKill = int.MaxValue;
    private int countedDay = -1;

    private bool hasKilledEver;



    bool IKiller.CanKill => remainingKillCount > 0;

    public bool CanUseKillButton() => Player.IsAlive() && remainingKillCount > 0;

    public bool CanUseImpostorVentButton() => true;

    public bool CanUseSabotageButton() => false;

    public float CalculateKillCooldown() => OptionKillCooldown.GetFloat();



    public void OnCheckMurderAsKiller(MurderInfo info)

    {

        if (info.AttemptTarget == null) return;

        if (!AmongUsClient.Instance.AmHost) return;



    }

    public void OnMurderPlayerAsKiller(MurderInfo info)
    {
        if (info.AttemptTarget == null) return;
        if (!AmongUsClient.Instance.AmHost) return;
        remainingKillCount--;
        if (info.IsSuicide) return;
        var targetRole = info.AttemptTarget.GetCustomRole();




        hasKilledEver = true;

        turnsSinceLastKill = 0;



        lastKilledWinner = ResolveWinnerFor(targetRole);



        MarkedTargetOwners[info.AttemptTarget.PlayerId] = Player.PlayerId;



        Utils.AddGameLog("AntiHero",

            $"{Player.ColoredName()}が{(info.AttemptTarget).ColoredName()}をキルした(乗っ取り対象を更新)");

    }



    private static CustomWinner? ResolveWinnerFor(CustomRoles role)

    {

        if (System.Enum.TryParse<CustomWinner>(role.ToString(), out var exact))

            return exact;



        if (role.IsImpostor() || role.IsMadmate()) return CustomWinner.Impostor;

        if (role.IsCrewmate()) return CustomWinner.Crewmate;



        return null;

    }



    public override void AfterMeetingTasks()

    {

        if (!AmongUsClient.Instance.AmHost) return;

        if (turnsSinceLastKill != int.MaxValue && MeetingStates.OncePerDay(ref countedDay))

            turnsSinceLastKill++;

    }



    public bool CheckWin(ref CustomRoles winnerRole)

    {

        if (!Player.IsAlive()) return false;



        if (!hasKilledEver)
        {
            if (OptionNoKillCrewWin?.GetBool() != false && CustomWinnerHolder.winners.Contains(CustomWinner.Crewmate))

            {

                winnerRole = CustomRoles.Crewmate;

                return true;

            }

            return false;

        }



        if (turnsSinceLastKill < 1) return false;



        if (lastKilledWinner is not { } winner) return false;

        if (!CustomWinnerHolder.winners.Contains(winner)) return false;



        if (CustomWinnerHolder.ResetAndSetAndChWinner(CustomWinner.AntiHero, Player.PlayerId, hantrole: CustomRoles.AntiHero))

        {

            CustomWinnerHolder.NeutralWinnerIds.Add(Player.PlayerId);

        }

        return false;

    }



    public static string GetMarkOthers(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)

    {

        seen ??= seer;

        if (!OptionMarkVisible.GetBool()) return "";

        if (!MarkedTargetOwners.TryGetValue(seen.PlayerId, out var ownerId)) return "";



        if (OptionMarkClearOnDeath.GetBool())

        {

            var owner = Utils.GetPlayerById(ownerId);

            if (owner == null || !owner.IsAlive()) return "";

        }



        return Utils.ColorString(RoleInfo.RoleColor, "†");

    }

}



[HarmonyLib.HarmonyPatch(typeof(DoorConsole), nameof(DoorConsole.Use))]

[TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
public static class AntiHeroBlockDoorConsolePatch

{

    public static bool Prefix()

    {

        var local = PlayerControl.LocalPlayer;

        if (local != null && local.Is(CustomRoles.AntiHero)) return false;

        return true;

    }

}

