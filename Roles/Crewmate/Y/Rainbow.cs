using AmongUs.GameOptions;
using TownOfHostL.Roles.Core;
using UnityEngine;

namespace TownOfHostL.Roles.Crewmate;
public sealed class Rainbow : RoleBase
{
    public static readonly SimpleRoleInfo RoleInfo =
         SimpleRoleInfo.Create(
            typeof(Rainbow),
            player => new Rainbow(player),
            CustomRoles.Rainbow,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.CrewY + 600,
            SetupOptionItem,
            "にじいろスター",
            "#ffff00"
        );
    public Rainbow(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
        Holdings.Subscribe(CustomRoleManager.EveryoneNeedsSeenNamesOthers, () => true);
        DontSeeTaskTurn = OptionDontSeeTaskTurn.GetBool();
    }

    private static OptionItem OptionDontSeeTaskTurn;
    enum OptionName
    {
        RainbowDontSeeTaskTurn,
    }

    private static bool DontSeeTaskTurn;

    float colorchange;

    private static void SetupOptionItem()
    {
        OptionDontSeeTaskTurn = BooleanOptionItem.Create(RoleInfo, OptionName.RainbowDontSeeTaskTurn, false, false);
    }

    public override void Add()
    {
        int chance = IRandom.Instance.Next(0, RainbowColors.Length);
        colorchange = chance;
        Player.SetNamePlate("nameplate_flagRainbow");
        CustomRpcSender.Create(name: $"RpcSetNamePlate({Player.Data.PlayerName})").AutoStartRpc(Player.NetId, (byte)RpcCalls.SetNamePlateStr)
            .Write("nameplate_flagRainbow")
            .Write(Player.GetNextRpcSequenceId(RpcCalls.SetNamePlateStr))
            .EndRpc()
            .SendMessage();
        // 名前を色にする設定では、色が変わり続けるので色の名前でなく「レインボー」にする (役職の色とネームプレートで元から全員に分かる)
        if (AmongUsClient.Instance.AmHost && Options.GetNameChangeModes() == NameChange.Color) SetColorModeName(Translator.GetString("RainbowColor"));
    }
    private static readonly int[] RainbowColors = { 8, 1, 10, 2, 11, 14, 5, 4, 17, 0, 3, 13, 7, 15, 6, 12, 9, 16 };
    private int lastSentColor = -1;

    public override void OnFixedUpdate(PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost || !GameStates.IsInTask || !player.IsAlive()) return;

        // カモフラ中は送らない (送るとカモフラの色を上書きし、誰が虹色か分かる)。明けたらすぐ送り直す
        if (Camouflage.IsCamouflage) { lastSentColor = -1; return; }

        colorchange %= RainbowColors.Length;
        // 色が変わった時だけ送る (毎フレーム送ると同種 Reliable の連射で公式鯖に切断される)
        int color = RainbowColors[(int)colorchange];
        if (color != lastSentColor)
        {
            lastSentColor = color;
            player.RpcSetColor((byte)color);
        }
        colorchange += Time.fixedDeltaTime;
    }

    // 試合の途中で役職が替わった時は、虹の途中の色とネームプレートを残さず試合の始めの物へ戻す
    // (試合の始めに取った控えを使う。ネームプレートが空なら、付けていなかったので「なし」に戻す)
    public override void OnDestroy()
    {
        if (!AmongUsClient.Instance.AmHost || !AmongUsClient.Instance.AmConnected || !GameStates.InGame || GameEndChecker.EndingStarted || Player.Data == null || Player.Data.Disconnected) return;
        if (!Camouflage.PlayerSkins.TryGetValue(Player.PlayerId, out var outfit)) return;
        if (!Camouflage.IsCamouflage) Player.RpcSetColor((byte)outfit.ColorId);
        if (Options.GetNameChangeModes() == NameChange.Color) SetColorModeName(Palette.GetColorName(outfit.ColorId));
        var namePlate = string.IsNullOrEmpty(outfit.NamePlateId) ? "nameplate_NoPlate" : outfit.NamePlateId;
        Player.SetNamePlate(namePlate);
        CustomRpcSender.Create(name: $"RpcSetNamePlate({Player.Data.PlayerName})").AutoStartRpc(Player.NetId, (byte)RpcCalls.SetNamePlateStr)
            .Write(namePlate)
            .Write(Player.GetNextRpcSequenceId(RpcCalls.SetNamePlateStr))
            .EndRpc()
            .SendMessage();
    }

    private void SetColorModeName(string name)
    {
        Player.RpcSetName(name);
        Main.AllPlayerNames[Player.PlayerId] = name;
        Utils.NotifyRoles(NoCache: true);
    }

    public override bool ShowsRoleColorToAll(bool isMeeting) => true;
    public override bool KeepsOwnNameInSyncColorMeeting => true;

    public override void OverrideDisplayRoleNameAsSeen(PlayerControl seer, bool isMeeting, ref TownOfHostL.Core.RoleNameView view)
    {
        if (!(!isMeeting && DontSeeTaskTurn)) view.Enabled = true;
        if (!isMeeting) view.Replace(Translator.GetString("RainbowResize"));
    }
}