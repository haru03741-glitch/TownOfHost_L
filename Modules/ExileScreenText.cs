// 追放の画面の文を書き換える。TownOfHost-TheOtherRoles・Endless Host Roles (TownofHost-Enhanced の追放の画面の部分) の仕様を参考に書き直した
using System.Text;
using HarmonyLib;
using TownOfHostL.Roles.AddOns.Common;
using TownOfHostL.Roles.Core;

namespace TownOfHostL.Modules;

/// <summary>
/// MOD なしのクライアントにも、追放の画面に陣営・役職・残りのキル役の数を出す。
/// 本編の追放の画面は「{0} は追放された。」の {0} に追放者の名前を入れるだけなので、
/// 追放者の名前を全員へ「出したい文 + &lt;size=0&gt;」に差し替えておくと、後ろに付く本編の文が見えなくなる。
/// </summary>
public static class ExileScreenText
{
    // 名前に載せてよい長さ (UTF-8)。公式サーバーの名前の上限より十分短く置く。超えたら差し替えず本編の文のまま
    private const int MaxBytes = 500;
    private const string HideRest = "<size=0>";

    private static byte shownId = byte.MaxValue;
    private static string shownText;
    // 名前を差し替えるまでの待ち。追放の画面は投票の結果から 5 秒後に閉じ始めるので、その少し前まで待ち、
    // 結果を見ている間のチャットなどに差し替えた名前が出る時間を短くする
    private const float SendDelay = 3f;
    // 役職が決めた文 (アサシンの答え合わせなど)。設定より優先する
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

    /// <summary>この後の締めで id が追放される時に、追放の画面に出す文を決めておく</summary>
    public static void Reserve(byte id, string text)
    {
        reservedId = id;
        reservedText = text;
    }

    /// <summary>締めで使われなかった文を次の会議へ残さない</summary>
    public static void ClearReserved()
    {
        reservedId = byte.MaxValue;
        reservedText = null;
    }

    private enum Mode { Off, Name, Team, Role }

    /// <summary>
    /// 投票の結果を送った直後に呼ぶ。
    /// </summary>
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
        // リヴェラーは設定に関わらず役職を出す
        if (revealer) mode = Mode.Role;
        if (!showOnExileScreen)
        {
            // 追放の画面には「誰も追放されなかった」と出るので、誰が追放されたか (役職が決めた文があればそれ) をチャットで知らせる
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
            // 待つ間に会議を強制的に閉じた・抜けた・試合が終わった時は差し替えない
            if (pc == null || pc.Data == null || pc.Data.Disconnected || shownId != pc.PlayerId) return;
            if (!GameStates.IsMeeting || GameEndChecker.EndingStarted) return;
            // 会議の終わりに暗転対策が PlayerInfo を送り直しても戻らないよう、PlayerInfo の名前も揃える
            GameDataSerializePatch.SharedNameOverride[pc.PlayerId] = text;
            pc.RpcSetName(text);
        }, SendDelay, "ExileScreenText.Send");
        // 戻す時は覚え書きを捨てて NotifyRoles に組み直させる (素の名前を全員へ送ると、見る人ごとの名前が消える)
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

        // <color=#…> を <#…> に縮めて、名前の長さの余裕を残す
        return sb.ToString().Replace("<color=", "<") + HideRest;
    }

    /// <summary>
    /// ホストの手元の名前は見る人ごとの表示に書き換わっていることがあるので、ホストの画面には文を直接入れる
    /// </summary>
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
