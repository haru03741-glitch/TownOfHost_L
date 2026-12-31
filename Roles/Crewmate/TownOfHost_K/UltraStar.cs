using TownOfHostL.Roles.Neutral;
using AmongUs.GameOptions;

using UnityEngine;



using TownOfHostL.Roles.Core;

using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Translator;



namespace TownOfHostL.Roles.Crewmate;



public sealed class UltraStar : RoleBase, IKiller, ISchrodingerCatOwner, IUsePetButton

{

    // 役職の元: TownOfHost_K (TownOfHost-hamo 経由)
    public static readonly SimpleRoleInfo RoleInfo =

        SimpleRoleInfo.Create(
            typeof(UltraStar),
            player => new UltraStar(player),
            CustomRoles.UltraStar,
            () => OptionCanseeKillcooltime.GetBool() ? RoleTypes.Engineer : RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.Hamo + 36300,
            SetupOptionItem,
            "us",
            "#ffff8e"
        );

    public UltraStar(PlayerControl player)

    : base(

        RoleInfo,

        player

    )

    {
        Holdings.Subscribe(CustomRoleManager.EveryoneNeedsSeenNamesOthers, () => CanseeAllplayer);

        Speed = OptionSpeed.GetFloat();

        cankill = Optioncankill.GetBool();

        KillCool = Optionkillcool.GetFloat();

        PlayerColor = player.Data.DefaultOutfit.ColorId;

        CanseeAllplayer = OptionCanseeAllplayer.GetBool();

    }

    public void OnInitialKillCooldown(float seconds) => KillCool = seconds;
    private static OptionItem OptionSpeed;

    private static OptionItem Optioncankill;

    private static OptionItem Optionkillcool;

    public static OptionItem OptionCheckKill;

    static OptionItem OptionCanseeKillcooltime;

    static OptionItem OptionCanseeAllplayer;

    static OptionItem OptionKillWithPet;

    static bool KillsWithPet => Optioncankill.GetBool() && OptionKillWithPet.GetBool();

    enum OptionName

    {

        AddSpeed,

        UltraStarCankill,

        UltraStarcheckkill,

        UltraStarVentCanseekillcool,

        UltraStarCanseeallplayer,

        UltraStarKillWithPet

    }

    float colorchange;
    private static readonly int[] RainbowColors = { 8, 1, 10, 2, 11, 14, 5, 4, 17, 0, 3, 13, 7, 15, 6, 12, 9, 16 };
    private int lastSentColor = -1;

    int PlayerColor;

    static bool CanseeAllplayer;

    private static float Speed;

    private static bool cankill;

    float KillCool;



    private static void SetupOptionItem()

    {

        OptionSpeed = FloatOptionItem.Create(RoleInfo, OptionName.AddSpeed, new(0f, 5f, 0.25f), 2.0f, false)

            .SetValueFormat(OptionFormat.Multiplier);

        OptionCanseeAllplayer = BooleanOptionItem.Create(RoleInfo, OptionName.UltraStarCanseeallplayer, false, false);

        Optioncankill = BooleanOptionItem.Create(RoleInfo, OptionName.UltraStarCankill, false, false);

        Optionkillcool = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, new(0f, 180f, 0.5f), 30f, false, Optioncankill)

            .SetValueFormat(OptionFormat.Seconds);

        OptionCheckKill = BooleanOptionItem.Create(RoleInfo, OptionName.UltraStarcheckkill, false, false, Optioncankill);

        OptionCanseeKillcooltime = BooleanOptionItem.Create(RoleInfo, OptionName.UltraStarVentCanseekillcool, false, false, Optioncankill);

        OptionKillWithPet = BooleanOptionItem.Create(RoleInfo, OptionName.UltraStarKillWithPet, false, false, Optioncankill);

    }



    public override void OnFixedUpdate(PlayerControl player)

    {

        if (!AmongUsClient.Instance.AmHost || GameStates.Intro || !GameStates.IsInTask || !player.IsAlive() || GameStates.CalledMeeting || GameStates.ExiledAnimate || !MyState.HasSpawned) return;

        {//参考→https://github.com/Yumenopai/TownOfHost_Y/releases/tag/v514.20.3
            colorchange %= RainbowColors.Length;
            // 色が変わった時だけ送る (毎フレーム送ると同種 Reliable の連射で公式鯖に切断される)
            int color = RainbowColors[(int)colorchange];
            if (color != lastSentColor)
            {
                lastSentColor = color;
                player.RpcSetColor((byte)color);
            }
            colorchange += Time.fixedDeltaTime * 1.5f;
        }

        if (cankill)

        {

            KillCool -= Time.fixedDeltaTime;

            if (KillsWithPet)
            {
                int now = Seconds;
                if (now == shownSeconds) return;
                shownSeconds = now;
                if (!player.AmOwner) Utils.NotifyRoles(SpecifySeer: player);
                return;
            }

            Vector2 GSpos = player.transform.position;



            PlayerControl target = null;

            var KillRange = 0.4;



            foreach (var pc in Main.AllAlivePlayerControls)

            {

                if (pc.PlayerId != player.PlayerId)

                {

                    float targetDistance = Vector2.Distance(GSpos, pc.transform.position);

                    if (targetDistance <= KillRange && player.BodyCanMove() && pc.BodyCanMove())

                    {

                        target = pc;

                        break;

                    }

                }

            }

            if (target != null && cankill && KillCool <= 0)

            {

                KillTarget(target);

            }

        }

    }

    void KillTarget(PlayerControl target)
    {
        KillCool = Mathf.Max(Optionkillcool.GetFloat(), 0.5f);
        autoKilling = true;
        try { CustomRoleManager.OnCheckMurder(Player, target, Player, target, force: false, Killpower: OptionCheckKill.GetBool() ? 1 : 2); }
        finally { autoKilling = false; }

        Utils.MarkEveryoneDirtySettings();

        Player.RpcResetAbilityCooldown(sync: true);
    }

    int shownSeconds = -1;
    int Seconds => Mathf.CeilToInt(Mathf.Max(KillCool, 0f));
    bool IUsePetButton.UsesPet => KillsWithPet;
    string IUsePetButton.PetButtonText => GetString("KillButtonText");
    void IUsePetButton.OnPet()
    {
        if (!KillsWithPet || !Player.IsAlive() || KillCool > 0f) return;
        if (PetKill.FindTarget(Player) is { } target) KillTarget(target);
    }
    public override string GetProgressText(bool comms = false)
        => KillsWithPet && Player.IsAlive() && !GameStates.IsMeeting ? $"<color=#ffffff>({Seconds})</color>" : "";

    public override void OnMurderPlayerAsTarget(MurderInfo info)

    {


    }

    public override bool CanClickUseVentButton => false;

    public override bool OnEnterVent(PlayerPhysics physics, int ventId) => false;

    public override void ApplyGameOptions(IGameOptions opt)

    {

        AURoleOptions.EngineerCooldown = KillCool;

    }

    public override void OnSpawn(bool initialState = false)

    {

        if (cankill)

        {

            KillCool = Optionkillcool.GetFloat() + 1.5f;

            Player.RpcResetAbilityCooldown(sync: true);

        }

    }

    public override void OnReportDeadBody(PlayerControl _, NetworkedPlayerInfo __)
    {
        if (Player != null) Player.RpcSetColor((byte)PlayerColor);
    }

    public override bool ShowsRoleTo(PlayerControl seer, bool isMeeting) => CanseeAllplayer;

    public override void OnIntroEnd() => Holdings.AddSpeed(Player.PlayerId, nameof(UltraStar), Speed);



    public override void OnAddedMidGame() => Holdings.AddSpeed(Player.PlayerId, nameof(UltraStar), Speed);
    public override void OnDestroy()
    {
        Holdings.RemoveSpeed(Player.PlayerId, nameof(UltraStar));
        if (AmongUsClient.Instance.AmHost && AmongUsClient.Instance.AmConnected && GameStates.IsInTask && !GameEndChecker.EndingStarted && !Camouflage.IsCamouflage && Player.Data != null && !Player.Data.Disconnected)
            Player.RpcSetColor((byte)PlayerColor);
    }



    public override string GetAbilityButtonText() => GetString(StringNames.KillLabel);



    public bool CanUseSabotageButton() => false;

    bool IKiller.CanUseImpostorVentButton() => false;

    bool IKiller.CanKill => false;

    bool IKiller.IsKiller => true;
    bool autoKilling;
    bool IKiller.CanUseKillButton() => autoKilling;

    public SchrodingerCat.TeamType SchrodingerCatChangeTo => SchrodingerCat.TeamType.Crew;

    public override void CheckWinner(GameOverReason reason)

    {


    }


}