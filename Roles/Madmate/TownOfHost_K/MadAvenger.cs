using System.Linq;
using AmongUs.GameOptions;
using System.Collections.Generic;

using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Madmate;

public sealed class MadAvenger : RoleBase, IKillFlashSeeable, IDeathReasonSeeable
{
    public override bool NeedsSeenNames => canSeeDeathReason;
    // 役職の元: TownOfHost_K (TownOfHost-hamo 経由)
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(MadAvenger),
            player => new MadAvenger(player),
            CustomRoles.MadAvenger,
            () => RoleTypes.Engineer,
            CustomRoleTypes.Madmate,
            (int)Options.offsetId.Hamo + 20000,
            SetupOptionItem,
            "mAe",
            introSound: () => GetIntroSound(RoleTypes.Impostor)
        );
    public MadAvenger(PlayerControl player)
    : base(
        RoleInfo,
        player,
        () => HasTask.ForRecompute)
    {
        canSeeKillFlash = Options.MadmateCanSeeKillFlash.GetBool();
        canSeeDeathReason = Options.MadmateCanSeeDeathReason.GetBool();
        Count = OptionCount.GetFloat();
        Cooldown = OptionCooldown.GetFloat();
        Guessd = new(GameData.Instance.PlayerCount);
        fin = false;
        can = false;
        kakumei = false;
    }
    private static bool canSeeKillFlash;
    private static bool canSeeDeathReason;
    private static Options.OverrideTasksData Tasks;
    private static OptionItem OptionCooldown;
    private static OptionItem OptionCount;
    private static OptionItem OptionVent;
    private static OptionItem OptionCanseeimpostorCount;
    // 革命会議の間。全員の自分投票の能力を止めるので、試合の始めに必ず戻す (マッドアベンジャーがいない試合にも残さない)
    public static bool Skill;
    [Attributes.GameModuleInitializer]
    public static void InitStatic() => Skill = false;
    float Cooldown;
    float Count;
    bool fin;
    bool can;
    static bool kakumei;
    enum OptionName { TaskBattleVentCooldown, MadAvengerMeetingPlayerCount, MadAvengerReserveTimeCanVent, MadAvengerCanSeeImpCount }

    public bool? CheckKillFlash(MurderInfo info) => canSeeKillFlash;
    public bool CheckSeeDeathReason(PlayerControl seen) => canSeeDeathReason;
    public override CustomRoles TellResults(PlayerControl player) => Options.MadTellOpt();

    public static void SetupOptionItem()
    {
        SoloWinOption.Create(RoleInfo);
        OptionCooldown = FloatOptionItem.Create(RoleInfo, OptionName.TaskBattleVentCooldown, new(0f, 180f, 0.5f), 45f, false).SetValueFormat(OptionFormat.Seconds);
        OptionCount = IntegerOptionItem.Create(RoleInfo, OptionName.MadAvengerMeetingPlayerCount, new(1, 15, 1), 8, false).SetValueFormat(OptionFormat.Players);
        OptionVent = BooleanOptionItem.Create(RoleInfo, OptionName.MadAvengerReserveTimeCanVent, true, false);
        OptionCanseeimpostorCount = BooleanOptionItem.Create(RoleInfo, OptionName.MadAvengerCanSeeImpCount, true, false);
        Tasks = Options.OverrideTasksData.Create(RoleInfo);
    }
    public override void ApplyGameOptions(IGameOptions opt)
    {
        AURoleOptions.EngineerCooldown = !fin ? Options.MadmateVentCooldown.GetFloat() + 1 : Cooldown;
        AURoleOptions.EngineerInVentMaxTime = !fin ? Options.MadmateVentMaxTime.GetFloat() : 1;
    }

    public override bool OnCompleteTask()
    {
        if (!AmongUsClient.Instance.AmHost) return true;
        if (IsTaskFinished)
        {
            fin = true;
            Player.MarkDirtySettings();
            _ = After(() =>
            {
                can = true;
                Player.RpcProtectedMurderPlayer();
                Player.RpcResetAbilityCooldown();
            }, 0.18f, "Reset");

        }
        return true;
    }
    public override string GetAbilityButtonText() => MyTaskState.IsTaskFinished && Utils.AllAlivePlayersCount >= Count ? GetString("MadAvengerAbility") : GetString(StringNames.VentAbility);
    public override bool OnEnterVent(PlayerPhysics physics, int ventId)
    {
        if (AmongUsClient.Instance.AmHost is false) return true;
        if (!can)
        {
            return OptionVent.GetBool();
        }
        if (Utils.AllAlivePlayersCount < Count || Main.AllAlivePlayerControls.Count(pc => pc.Is(CustomRoleTypes.Impostor)) > 0)
        {
            MyState.DeathReason = CustomDeathReason.Suicide;
            Kill.Suicide(Player);
            Logger.Info("まだ生きてるんだから駄目だよ!!", "MadAvenger");
            return false;
        }
        Skill = true;
        var user = physics.myPlayer;
        physics.RpcBootFromVent(ventId);
        user?.ReportDeadBody(null);
        // サボ中・ボタンの上限などで会議が捨てられたら、革命会議の旗を下ろす (残すと次の普通の会議が革命会議になる)。預かられた通報は後で会議になるので下ろさない
        if (!MeetingStates.MeetingCalled && !Revive.HasHeldReport)
        {
            Skill = false;
            Logger.Info("会議が開かなかったので革命会議を取りやめる", "MadAvenger");
            return true;
        }
        Logger.Info("ショータイムの時間だ。", "MadAvenger");
        return true;
    }
    public override void AfterMeetingTasks()
    {
        if (Skill)
        {
            MyState.DeathReason = CustomDeathReason.Suicide;
            // 客の追放の演出の締めより前に死を送ると、暗転対策で合わせた頭数が崩れて暗転しうる
            AntiBlackout.RunAfterRevert(() =>
            {
                if (Player != null && Player.IsAlive()) Kill.Suicide(Player);
            });
        }
        Skill = false;
    }
    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        if (!Player.IsAlive()) return "";
        //seenが省略の場合seer
        seen ??= seer;
        if (GameStates.CalledMeeting) return "";
        //seeおよびseenが自分である場合以外は関係なし
        if (!Is(seer) || !Is(seen)) return "";

        return Utils.ColorString(IsTaskFinished && Utils.AllAlivePlayersCount >= Count ? Palette.ImpostorRed : Palette.DisabledGrey, IsTaskFinished && Utils.AllAlivePlayersCount >= Count ? GetString("MadAvengerchallengeMeeting") : GetString("MadAvengerreserve"));
    }
    public override void OnReportDeadBody(PlayerControl ___, NetworkedPlayerInfo __)
    {
        if (!Skill) return;
        _ = new LateTask(() => Utils.AllPlayerKillFlash(), 1.0f, "Kakumeikaigi");
        _ = new LateTask(() => Utils.AllPlayerKillFlash(), 2.5f, "Kakumeikaigi");
        _ = new LateTask(() => Utils.AllPlayerKillFlash(), 4.0f, "Kakumeikaigi");
        _ = new LateTask(() => Utils.SendMessage(GetString("Skill.MadAvenger1")), 3.0f, "Kakumeikaigi");
        _ = new LateTask(() => Utils.SendMessage(GetString("Skill.MadAvenger2")), 6.0f, "Kakumeikaigi");
        _ = new LateTask(() => Utils.SendMessage(GetString("Skill.MadAvenger3")), 9.0f, "Kakumeikaigi");
        _ = new LateTask(() => Utils.SendMessage("<size=175%><b>＿人人人人人人＿\n＞　</b><color=#ff1919>" + GetString("Skill.MadAvenger4") + "</color><b>　＜\n￣ＹＹＹＹＹＹ￣</b>\n\n<size=75%><line-height=1.8pic>" + GetString("Skill.MadAvengerInfo"), title: " <color=#ff1919>" + GetString("MadAvengerMeeting")), 11f, "Kakumeikaigi");
    }
    public List<PlayerControl> Guessd;
    public override bool CheckAnyVote(byte votedForId, PlayerControl voter)
    {
        var meetingHud = MeetingHud.Instance;
        var hudManager = DestroyableSingleton<HudManager>.Instance.KillOverlay;
        if (Skill)
        {
            if (!Is(voter))
            {
                Utils.SendMessage(GetString("Skill.MadAvengerCantVote"), voter.PlayerId, title: " <color=#ff1919>" + GetString("MadAvengerMeeting"));
                return false;
            }
            if (Is(voter)) //革命家の投票
            {
                if (votedForId == 253 || votedForId == Player.PlayerId) //
                {
                    Utils.SendMessage(GetString("Skill.MadAvengerCantSkip"), Player.PlayerId, title: " <color=#ff1919>" + GetString("MadAvengerMeeting"));
                    return false;
                }
                else
                {
                    var pc = Utils.GetPlayerById(votedForId);
                    if (pc.IsNeutralKiller() || pc.Is(CustomRoles.GrimReaper))
                    {
                        if (Guessd.Contains(pc))
                        {
                            Utils.SendMessage(GetString("Skill.MadAvengerGuessed"), Player.PlayerId, title: " <color=#ff1919>" + GetString("MadAvengerMeeting"));
                            return false;
                        }
                        Guessd.Add(pc);
                        Player.RpcProtectedMurderPlayer();
                        Utils.SendMessage(GetString("Skill.MadAvengersuccess"), Player.PlayerId, title: " <color=#ff1919>" + GetString("MadAvengerMeeting"));

                        foreach (var go in Main.AllPlayerControls.Where(pc => pc != null && !pc.IsAlive()))
                        {
                            Utils.SendMessage(string.Format(GetString("MadAvengerCo"), pc.ColoredName()), go.PlayerId, GetString("RMSKillTitle"));
                        }
                        foreach (var Guessdpc in Guessd)
                        {

                            var pc1 = Main.AllAlivePlayerControls.Count(pc1 => pc1.IsNeutralKiller() || pc1.Is(CustomRoles.GrimReaper));
                            if (Guessd.Count == pc1)
                            {
                                kakumei = true;

                                //革命成功
                                // 役職が外れた後は Player が null になるので、本人の番号と名前を先に取っておく
                                var selfId = Player.PlayerId;
                                var selfName = Player.name;
                                _ = new LateTask(() => Utils.SendMessage(GetString("Skill.MadAvenger5"), title: $"<color=#ff1919>{GetString("MadAvenger")}　{Utils.ColorString(Main.PlayerColors[selfId], $"{selfName}</b>")}"), 0.5f, "Kakumeiseikou"); // 革命の成功の知らせ。役職が外れても走らせる
                                _ = new LateTask(() => Utils.SendMessage(GetString("Skill.MadAvenger6"), title: $"<color=#ff1919>{GetString("MadAvenger")}　{Utils.ColorString(Main.PlayerColors[selfId], $"{selfName}</b>")}"), 3.5f, "Kakumeiseikou"); // 革命の成功の知らせ。役職が外れても走らせる
                                _ = new LateTask(() => Utils.SendMessage(GetString("Skill.MadAvenger7"), title: $"<color=#ff1919>{GetString("MadAvenger")}　{Utils.ColorString(Main.PlayerColors[selfId], $"{selfName}</b>")}"), 6.5f, "Kakumeiseikou"); // 革命の成功の知らせ。役職が外れても走らせる
                                _ = new LateTask(() => Utils.SendMessage(GetString("Skill.MadAvenger8"), title: $"<color=#ff1919>{GetString("MadAvenger")}　{Utils.ColorString(Main.PlayerColors[selfId], $"{selfName}</b>")}"), 9.5f, "Kakumeiseikou"); // 革命の成功の知らせ。役職が外れても走らせる
                                // 革命の成功は決まった結果なので役職が外れても走らせる
                                _ = new LateTask(() =>//殺害処理
                                {
                                    CustomWinnerHolder.ResetAndSetAndChWinner(CustomWinner.Impostor, selfId, hantrole: CustomRoles.MadAvenger);
                                }, 15f, "Kakumeiseikou");
                                return true;
                            }
                        }
                        return false;
                    }
                    else
                    {
                        if (AmongUsClient.Instance.AmHost)
                        {
                            Player.RpcExileV3(CustomDeathReason.Misfire);
                            Utils.SendMessage(Player.ColoredName() + GetString("Meetingkill"), title: GetString("MSKillTitle"));
                            MeetingVoteManager.Instance.ClearAndExile(Player.PlayerId, 253);
                            hudManager.ShowKillAnimation(Player.Data, Player.Data);
                            SoundManager.Instance.PlaySound(Player.KillSfx, false, 0.8f);
                            foreach (var go in Main.AllPlayerControls.Where(pc => pc != null && !pc.IsAlive()))
                            {
                                Utils.SendMessage(string.Format(GetString("MadAvengerDie"), pc.ColoredName()), go.PlayerId, GetString("RMSKillTitle"));
                            }
                            return true;
                        }
                    }
                    return true;
                }
            }
            else return true;
        }
        else return true;
    }

    public override string GetProgressText(bool comms = false) => OptionCanseeimpostorCount.GetBool() ? $"({Main.AllAlivePlayerControls.Count(pc => pc.Is(CustomRoleTypes.Impostor))})" : "";

    public override void CheckWinner(GameOverReason reason)
    {
        if (kakumei is false || CustomWinnerHolder.WinnerTeam is not CustomWinner.Impostor) return;

        var killcount = 0;
        foreach (var pc in Main.AllAlivePlayerControls)
        {
            if (pc.PlayerId != Player.PlayerId)
            {
                if (pc.Is(CustomRoles.Terrorist)) continue;
                pc.SetRealKiller(Player);
                var state = PlayerState.GetByPlayerId(pc.PlayerId);
                state.DeathReason = CustomDeathReason.Bombed;
                Kill.Suicide(pc);
                state.SetDead(CustomDeathReason.Bombed);
                killcount++;
            }
            else
                RPC.PlaySound(pc.PlayerId, Sounds.KillSound);
        }
    }

}