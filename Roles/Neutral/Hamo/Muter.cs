using AmongUs.GameOptions;
using HarmonyLib;
using Hazel;

using TownOfHostL.Core.Win;
using TownOfHostL.Roles.Core;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Neutral;

/// <summary>
/// ミューター。1 回の会議で決めた回数を超えてチャットすると死ぬ (死因は自殺)。
/// 試合の終わりに生きていれば単独で勝つ。残りの回数は「/cmd mc」で自分だけに見られる。
/// </summary>
public sealed class Muter : RoleBase
{
    // 役職の元: TownOfHost-hamo
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Muter),
            player => new Muter(player),
            CustomRoles.Muter,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.Hamo + 96000,
            SetupOptionItem,
            "Mut",
            "#A77AFF",
            winTakeOvers: [new(WinTakeOverStage.AfterSoloWins, 40, (ref GameOverReason reason, CustomWinner _) => CheckWin(ref reason))]
        );

    public Muter(PlayerControl player) : base(RoleInfo, player)
    {
        chatLimit = OptionChatLimit.GetInt();
        countSecretChat = OptionCountSecretChat.GetBool();
        chatCountThisMeeting = 0;
        hasDiedThisMeeting = false;
    }

    static OptionItem OptionChatLimit;
    static OptionItem OptionCountSecretChat;

    enum OptionName
    {
        MuterChatLimit,
        MuterCountSecretChat,
    }

    private readonly int chatLimit;
    private readonly bool countSecretChat;
    // 今の会議でのチャットの回数
    private int chatCountThisMeeting;
    // 1 回の会議で 2 度死なせない
    private bool hasDiedThisMeeting;

    static void SetupOptionItem()
    {
        OptionChatLimit = IntegerOptionItem.Create(RoleInfo, OptionName.MuterChatLimit, new(1, 250, 1), 12, false)
            .SetValueFormat(OptionFormat.Times);
        OptionCountSecretChat = BooleanOptionItem.Create(RoleInfo, OptionName.MuterCountSecretChat, true, false);
        SoloWinOption.Create(RoleInfo, defo: 40);
    }

    /// <summary>チャットを送った時に呼ぶ</summary>
    /// <param name="isSecretChat">秘密のチャット (チャットノート) か</param>
    public void OnChatSent(bool isSecretChat)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (!Player.IsAlive() || hasDiedThisMeeting) return;
        if (isSecretChat && !countSecretChat) return;

        chatCountThisMeeting++;
        if (chatCountThisMeeting <= chatLimit) return;

        hasDiedThisMeeting = true;
        MyState.DeathReason = CustomDeathReason.Suicide;
        Player.SetRealKiller(Player);
        // 会議中なら追放の形で、それ以外 (ロビーなど) は自殺で死なせる
        if (GameStates.IsMeeting) Player.RpcExileV3(CustomDeathReason.Suicide);
        else Kill.Suicide(Player);
        Utils.AddGameLog("Muter", string.Format(GetString("MuterDeathLog"), Player.ColoredName(), chatLimit));
    }

    public override void OnStartMeeting()
    {
        chatCountThisMeeting = 0;
        hasDiedThisMeeting = false;
    }

    /// <summary>「/cmd mc」: 自分の残りチャット回数を見る</summary>
    public static void HandleRemainingChatCommand(PlayerControl sender)
    {
        if (!AmongUsClient.Instance.AmHost || sender == null) return;
        if (sender.GetRoleClass() is not Muter muter)
        {
            Utils.SendMessage(GetString("Muter.NotMuter"), sender.PlayerId);
            return;
        }
        var remaining = System.Math.Max(0, muter.chatLimit - muter.chatCountThisMeeting);
        Utils.SendMessage(string.Format(GetString("Muter.RemainingChatCount"), remaining), sender.PlayerId);
    }

    private static bool CheckWin(ref GameOverReason reason)
    {
        foreach (var pc in Main.AllAlivePlayerControls)
        {
            if (pc.GetRoleClass() is not Muter) continue;
            if (!CustomWinnerHolder.ResetAndSetAndChWinner((CustomWinner)CustomRoles.Muter, pc.PlayerId)) continue;
            // 生き残ったミューターは全員勝つ
            foreach (var other in Main.AllAlivePlayerControls)
            {
                if (other.GetRoleClass() is not Muter) continue;
                CustomWinnerHolder.WinnerIds.Add(other.PlayerId);
                CustomWinnerHolder.NeutralWinnerIds.Add(other.PlayerId);
                CustomWinnerHolder.CantWinPlayerIds.Remove(other.PlayerId);
            }
            reason = GameOverReason.ImpostorsByKill;
            return true;
        }
        return false;
    }
}

/// <summary>ホスト以外の人のチャット (RPC) を数える</summary>
[HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.HandleRpc))]
[TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
public static class MuterChatPatch
{
    public static void Postfix(PlayerControl __instance, byte callId)
    {
        if (!AmongUsClient.Instance.AmHost || __instance == null) return;
        var isSecretChat = callId == (byte)RpcCalls.SendChatNote;
        if (callId != (byte)RpcCalls.SendChat && !isSecretChat) return;
        if (__instance.GetRoleClass() is Muter muter) muter.OnChatSent(isSecretChat);
    }
}

/// <summary>ホスト自身のチャットを数える</summary>
[HarmonyPatch(typeof(ChatController), nameof(ChatController.SendChat))]
[TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
public static class MuterHostChatPatch
{
    public static void Prefix(ChatController __instance)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        var text = __instance?.freeChatField?.textArea?.text;
        if (string.IsNullOrWhiteSpace(text)) return;
        if (PlayerControl.LocalPlayer?.GetRoleClass() is Muter muter) muter.OnChatSent(false);
    }
}
