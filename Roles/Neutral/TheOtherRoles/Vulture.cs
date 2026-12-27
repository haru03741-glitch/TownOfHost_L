using System.Linq;

using System.Collections.Generic;

using AmongUs.GameOptions;

using HarmonyLib;

using UnityEngine;



using TownOfHostL.Roles.Core;

using TownOfHostL.Roles.Core.Interfaces;


using TownOfHostL.Roles.Vanilla;



using System;
using static TownOfHostL.Translator;
namespace TownOfHostL.Roles.Neutral;



public sealed class Vulture : RoleBase, IKillFlashSeeable, IAdditionalWinner

{

    // 役職の元: TheOtherRoles (TownOfHost-hamo 経由)
    public static readonly SimpleRoleInfo RoleInfo =

        SimpleRoleInfo.Create(
            typeof(Vulture),
            player => new Vulture(player),
            CustomRoles.Vulture,
            () => OptionCanUseVent.GetBool() ? RoleTypes.Engineer : RoleTypes.Crewmate,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.Hamo + 55300,
            SetupOptionItem,
            "Vu",
            "#6f4204",
            isDesyncImpostor: false
        );

    public Vulture(PlayerControl player)

    : base(

        RoleInfo,

        player,

        () => HasTask.ForRecompute

    )

    {

        EatCount = 0;

        turneat = 0;

        Viperkilledplayers = new();



        OptAddWinEatcount = OptionAddWinEatCount.GetInt();

        OptWinEatcount = OptionWinEatCount.GetInt();

        OptEatShape = OptionEatShape.GetBool();

        OptKillflashTaskcount = OptionKillflashtaskcount.GetInt();

        OptOnikuArrowtaskcount = OptionOnikuArrowtskcount.GetInt();

        OptVentInTime = OptionVentIntime.GetFloat();

        OptVentCooldown = OptionVentCooldown.GetFloat();



        Holdings.Subscribe(CustomRoleManager.MarkOthers, GetMarkOthers);




    }

    static OptionItem OptionAddWinEatCount; static int OptAddWinEatcount;

    static OptionItem OptionWinEatCount; static int OptWinEatcount;

    static OptionItem OptionEatShape; static bool OptEatShape;

    static OptionItem OptionKillflashtaskcount; static int OptKillflashTaskcount;

    static OptionItem OptionOnikuArrowtskcount; static int OptOnikuArrowtaskcount;

    static OptionItem OptionCanUseVent;

    static OptionItem OptionVentCooldown; static float OptVentCooldown;

    static OptionItem OptionVentIntime; static float OptVentInTime;



    int EatCount;

    Dictionary<byte, Vector2> DiePlayerPos = new();

    Dictionary<byte, float> Viperkilledplayers = new();

    static List<byte> staticEatedPlayers = new();

    [Attributes.GameModuleInitializer]

    public static void Init() => staticEatedPlayers.Clear();

    int turneat;

    enum OptionName

    {

        VultrueCanSeeKillFlushTaskCount,

        VultrueCanSeeOnikuArrowTaskCount,

        VultrueWinEatcount,

        VultrueAddWinEatcount,

        VultrueEatShape

    }



    private static void SetupOptionItem()

    {

        SoloWinOption.Create(RoleInfo, defo: 1);

        OptionAddWinEatCount = IntegerOptionItem.Create(RoleInfo, OptionName.VultrueAddWinEatcount, new(0, 14, 1), 2, false).SetZeroNotation(OptionZeroNotation.Off);

        OptionWinEatCount = IntegerOptionItem.Create(RoleInfo, OptionName.VultrueWinEatcount, new(1, 14, 1), 3, false);

        OptionEatShape = BooleanOptionItem.Create(RoleInfo, OptionName.VultrueEatShape, true, false);

        OptionCanUseVent = BooleanOptionItem.Create(RoleInfo, GeneralOption.CanVent, true, false);

        OptionVentCooldown = FloatOptionItem.Create(RoleInfo, StringNames.EngineerCooldown, new(0, 180, 0.5f), 15, false, OptionCanUseVent).SetValueFormat(OptionFormat.Seconds);

        OptionVentIntime = FloatOptionItem.Create(RoleInfo, StringNames.EngineerInVentCooldown, new(0, 180, 0.5f), 5, false, OptionCanUseVent).SetZeroNotation(OptionZeroNotation.Infinity).SetValueFormat(OptionFormat.Seconds);

        OptionKillflashtaskcount = IntegerOptionItem.Create(RoleInfo, OptionName.VultrueCanSeeKillFlushTaskCount, new(0, 255, 1), 3, false);

        OptionOnikuArrowtskcount = IntegerOptionItem.Create(RoleInfo, OptionName.VultrueCanSeeOnikuArrowTaskCount, new(0, 255, 1), 5, false);



        Options.OverrideTasksData.Create(RoleInfo);

    }

    public override void ApplyGameOptions(IGameOptions opt)

    {

        AURoleOptions.EngineerCooldown = OptVentCooldown;

        AURoleOptions.EngineerInVentMaxTime = OptVentInTime;

    }

    public override bool CancelReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target, ref DontReportReason reason)

    {

        if (reporter.PlayerId == Player.PlayerId && target != null && !staticEatedPlayers.Contains(target?.PlayerId ?? 250))

        {

            Utils.AddGameLog("Vultrue", $"{Player.ColoredName()}: {target.ColoredName()}をつまみぐい！");

            Logger.Info($"{EatCount + 1}個目のお食事", "Vulture");

            reason = DontReportReason.Eat;

            EatCount++;

            turneat++;

            Utils.NotifyRoles(SpecifySeer: Player);

            staticEatedPlayers.Add(target.PlayerId);

            DiePlayerPos.Where(poss => poss.Key == target.PlayerId).Do(poss => GetArrow.Remove(Player.PlayerId, poss.Value));

            EraseEatenBody(target.PlayerId);




            if (OptWinEatcount <= EatCount)

            {

                Logger.Info($"ごちそうさまでした！", "Vulture");

                if (CustomWinnerHolder.ResetAndSetAndChWinner(CustomWinner.Vulture, Player.PlayerId, true))

                {

                    CustomWinnerHolder.NeutralWinnerIds.Add(Player.PlayerId);

                }

            }



            if (OptEatShape)

            {

                var dummyshapetarget = Main.AllPlayerControls.Where(pc => pc.PlayerId != Player.PlayerId).OrderBy(x => Guid.NewGuid()).FirstOrDefault(PlayerControl.LocalPlayer);
                Player.RpcShapeshift(dummyshapetarget, true);

                void Revert()
                {
                    if (Player == null || !Player.IsAlive()) return;
                    if (GameStates.InMeetingWindow)
                    {
                        _ = new LateTask(Revert, 1f, "VultureShapeEnd");
                        return;
                    }
                    Player.RpcShapeshift(Player, false);
                }
                _ = new LateTask(Revert, 1.5f + Main.LagTime, "VultureShapeEnd");
            }

            if (turneat > 2)

            {


            }



            return true;

        }

        if (reporter?.PlayerId != target?.PlayerId && target != null && staticEatedPlayers.Contains(target?.PlayerId ?? 250))

        {

            reason = DontReportReason.Eat;

            Logger.Info($"{target?.PlayerName ?? "???"}は食事済みだからキャンセル", "Vulture");

            return true;

        }



        return false;

    }

    public override void OnReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target)

    {

        DiePlayerPos.Do(oniku => GetArrow.Remove(Player.PlayerId, oniku.Value));

        DiePlayerPos.Clear();




    }



    public bool CheckKillFlash(MurderInfo info)

    {

        var pos = info.AppearanceTarget.GetTruePosition();

        if (DiePlayerPos.TryGetValue(info.AppearanceTarget.PlayerId, out var oldPos)) GetArrow.Remove(Player.PlayerId, oldPos);
        DiePlayerPos[info.AppearanceTarget.PlayerId] = pos;

        GetArrow.Add(Player.PlayerId, pos);

        if (info.AppearanceKiller.Is(RoleTypes.Viper)) Viperkilledplayers[info.AppearanceTarget.PlayerId] = TownOfHostL.Modules.DissolveKill.ViperSeconds + TownOfHostL.Modules.DissolveKill.KillSettle;
        else Viperkilledplayers.Remove(info.AppearanceTarget.PlayerId);




        return MyTaskState.HasCompletedEnoughCountOfTasks(OptKillflashTaskcount);

    }

    public override string GetProgressText(bool comms = false) => $" <color={RoleInfo.RoleColorCode}>({EatCount}/{OptWinEatcount})</color>";

    public override string GetMark(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)

    {

        seen ??= seer;

        if (!Player.IsAlive() || seer.PlayerId != seen.PlayerId) return "";



        var text = "";

        if (MyTaskState.HasCompletedEnoughCountOfTasks(OptOnikuArrowtaskcount) && !isForMeeting)

        {

            var str = $" <color={RoleInfo.RoleColorCode}>";



            foreach (var arrow in DiePlayerPos)

            {

                str += GetArrow.GetArrows(seer, arrow.Value);

            }

            text = $"{str}</color>";

        }

        if (OptAddWinEatcount > 0)

        {

            if (OptAddWinEatcount <= EatCount)

                text += "<#349121>★</color>";

        }

        return text;

    }

    public static string GetMarkOthers(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)

    {

        seen ??= seer;

        if (isForMeeting)

        {

            if (staticEatedPlayers.Contains(seen.PlayerId)) return $"<color={RoleInfo.RoleColorCode}>×</color>";

        }

        return "";

    }

    public override void AfterMeetingTasks()

    {

        Viperkilledplayers.Clear();

        staticEatedPlayers.Clear();

    }

    public bool CheckWin(ref CustomRoles winnerRole)

    {

        if (OptAddWinEatcount is 0) return false;

        if (CustomWinnerHolder.WinnerTeam is CustomWinner.Vulture && CustomWinnerHolder.WinnerIds.Contains(Player.PlayerId)) return false;



        return OptAddWinEatcount <= EatCount && Player.IsAlive();

    }

    public override void OnFixedUpdate(PlayerControl player)

    {

        if (AmongUsClient.Instance.AmHost is false || Viperkilledplayers.Count is 0) return;



        foreach (byte i in Viperkilledplayers.Keys.ToArray())

        {

            if (Viperkilledplayers.TryGetValue(i, out var timer))

            {

                timer -= Time.fixedDeltaTime;

                Viperkilledplayers[i] = timer;



                if (timer <= 0)

                {

                    Viperkilledplayers.Remove(i);

                    DiePlayerPos.Where(poss => poss.Key == i).Do(poss => GetArrow.Remove(Player.PlayerId, poss.Value));

                    if (PlayerState.GetByPlayerId(i)?.IsDead != true) continue;
                    EraseEatenBody(i);

                }

            }

        }

    }



    public void EraseEatenBody(byte targetId)

    {

        if (!AmongUsClient.Instance.AmHost) return;

        Modules.DeadBodyEraser.Erase(targetId);
    }
}

