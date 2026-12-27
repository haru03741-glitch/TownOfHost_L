// 追放の画面の文を書き換える。TownOfHost-TheOtherRoles・Endless Host Roles (TownofHost-Enhanced の追放の画面の部分) の仕様を参考に書き直した
using System.Text;
using HarmonyLib;
using TownOfHostL.Roles.AddOns.Common;
using TownOfHostL.Roles.Core;

namespace TownOfHostL.Modules;

public static class ExileScreenText
{
    private const int MaxBytes = 500;
    private const string HideRest = "<size=0>";

    private static byte shownId = byte.MaxValue;
    private static string shownText;
    private const float SendDelay = 3f;
    private static byte reservedId = byte.MaxValue;
    private static string reservedText;

    [Attributes.GameModuleInitializer]
    public static void Init()
    {
        shownId = byte.MaxValue;
        shownText = null;
        reservedId = byte.MaxValue;
        reservedText = null;
    }

    public static void Reserve(byte id, string text)
    {
        reservedId = id;
        reservedText = text;
    }

    public static void ClearReserved()
    {
        reservedId = byte.MaxValue;
        reservedText = null;
    }

    private enum Mode { Off, Name, Team, Role }

    /// <param name="showOnExileScreen">追放の画面に追放者の名前が出る時だけ true。暗転対策で追放者を伏せた時は名前を書き換えない</param>
    public static void OnExiled(PlayerControl pc, bool showOnExileScreen)
    {
        if (pc == null) return;
        bool revealer = pc.Is(CustomRoles.Revealer);
        if (revealer) Revealer.OnExiled(pc);
        string reserved = reservedId == pc.PlayerId ? reservedText : null;
        reservedId = byte.MaxValue;
        reservedText = null;
        var mode = (Mode)Options.ExileScreenMode.GetValue();
        if (revealer) mode = Mode.Role;
        if (!showOnExileScreen)
        {
            Utils.SendMessage(reserved ?? Build(pc, mode == Mode.Off ? Mode.Name : mode, revealer).Replace(HideRest, ""));
            return;
        }

        if (reserved == null && mode == Mode.Off) return;

        string text = reserved != null ? reserved + HideRest : Build(pc, mode, revealer);
        int bytes = Encoding.UTF8.GetByteCount(text);
        if (bytes > MaxBytes)
        {
            Logger.Warn($"追放の画面の文が長すぎる ({bytes}B) ので本編の文のままにする", "ExileScreenText");
            return;
        }

        shownId = pc.PlayerId;
        shownText = text;
        _ = new LateTask(() =>
        {
            if (pc == null || pc.Data == null || pc.Data.Disconnected || shownId != pc.PlayerId) return;
            if (!GameStates.IsMeeting || GameEndChecker.EndingStarted) return;
            // 会議の終わりに暗転対策が PlayerInfo を送り直しても戻らないよう、PlayerInfo の名前も揃える
            GameDataSerializePatch.SharedNameOverride[pc.PlayerId] = text;
            pc.RpcSetName(text);
        }, SendDelay, "ExileScreenText.Send");
        byte id = pc.PlayerId;
        _ = new LateTask(() =>
        {
            GameDataSerializePatch.SharedNameOverride.Remove(id);
            ChatCommands.ForgetNotifiedNames(pc);
            if (shownId == id)
            {
                shownId = byte.MaxValue;
                shownText = null;
            }
        }, 8f, "ExileScreenText");
    }

    private static string Build(PlayerControl pc, Mode mode, bool revealer)
    {
        var role = pc.GetCustomRole();
        string realName = pc.GetRealName(true);
        if (pc == PlayerControl.LocalPlayer && Main.nickName != "") realName = Main.nickName;
        string name = Main.PlayerColors.TryGetValue(pc.PlayerId, out var color) ? Utils.ColorString(color, realName) : realName;

        var sb = new StringBuilder();
        switch (mode)
        {
            case Mode.Team:
                sb.Append(string.Format(Translator.GetString("ExileText.Was"), name, Utils.RoleTeamText(role)));
                break;
            case Mode.Role:
                string roleText = Utils.ColorString(Utils.GetRoleColor(role), Utils.GetRoleName(role));
                if (revealer) roleText = Utils.ColorString(Utils.GetRoleColor(CustomRoles.Revealer), "[" + Utils.GetRoleName(CustomRoles.Revealer) + "]") + roleText;
                sb.Append(string.Format(Translator.GetString("ExileText.Was"), name, roleText));
                break;
            default:
                sb.Append(string.Format(Translator.GetString("ExileText.Ejected"), name));
                break;
        }

        if (Options.ExileScreenShowKillers.GetBool())
        {
            int imp = 0, neutral = 0;
            foreach (var other in Main.AllAlivePlayerControls)
            {
                if (other.PlayerId == pc.PlayerId || Main.AfterMeetingDeathPlayers.ContainsKey(other.PlayerId)) continue;
                var r = other.GetCustomRole();
                if (r.GetCustomRoleTypes() == CustomRoleTypes.Impostor) imp++;
                else if (r.IsNeutralKiller()) neutral++;
            }
            sb.Append('\n').Append(string.Format(Translator.GetString("ExileText.Killers"), imp, neutral));
        }

        return sb.ToString().Replace("<color=", "<") + HideRest;
    }

    [HarmonyPatch(typeof(ExileController), nameof(ExileController.Begin))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    private static class BeginPatch
    {
        public static void Postfix(ExileController __instance, [HarmonyArgument(0)] ExileController.InitProperties init)
        {
            if (!AmongUsClient.Instance.AmHost || shownText == null || init?.networkedPlayer == null) return;
            if (init.networkedPlayer.PlayerId != shownId) return;
            __instance.completeString = shownText[..^HideRest.Length];
        }
    }
}
