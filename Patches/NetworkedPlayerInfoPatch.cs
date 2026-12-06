//参考：TOH-K
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;

namespace TownOfHostL;



[HarmonyPatch(typeof(NetworkedPlayerInfo), nameof(NetworkedPlayerInfo.Serialize))]
class GameDataSerializePatch
{
   
    public static int SerializeMessageCount;
    
    public static bool DontTouch;

    public static bool Prefix(NetworkedPlayerInfo __instance, ref bool __result, [HarmonyArgument(1)] bool initialState)
    {
        // 試合の開始からホストのイントロまで (DontTouch が立ち、まだ IsInGame でない間) は、全員への配りを止める。
        // 開始の直前にロビーの印 (準備OK・開発者の印など) を外した名前の変更が、DontTouch を立てた後に
        // 本物の PlayerInfo (Disconnected=false) として全員へ出ると、本編の客のイントロの起点が外れて真っ暗になる
        // (log(9) の 2 試合目: ここで id=11・12・13・4 が出て、全員が湧き位置を選べなかった)。
        // TOH-K はこの間に名前を変えないので漏れない。名前はイントロで全員へ送り直すので、ここで止めても欠けない
        if (DontTouch && !initialState && SerializeMessageCount == 0 && AmongUsClient.Instance != null && AmongUsClient.Instance.IsGameStarted && !GameStates.IsInGame)
        {
            if (!__instance.Disconnected)
                Logger.Info($"試合の開始の待ちの間の PlayerInfo の配りを止めた: id={__instance.PlayerId} dirty={__instance.DirtyBits}", "GameDataSerialize");
            __instance.ClearDirtyBits();
            __result = false;
            return false;
        }
        // ロビーのコマンド隠しの間は、全員への配りを本人と他の客で送り分ける (生成の時の書き出しは止めない)
        if (SerializeMessageCount == 0 && !initialState && Modules.Net.ChatShield.TrySplitBroadcast(__instance))
        {
            __instance.ClearDirtyBits();
            __result = false;
            return false;
        }
        if (AmongUsClient.Instance == null || !GameStates.IsInGame)
        {
            // 試合の開始からホストのイントロまでは IsInGame が偽なので、下の DontTouch の止めが効かない。
            // この間に本物の PlayerInfo (Disconnected=false) が全員へ出ると、本編の客のイントロの起点
            // (全員が Disconnected の瞬間の SetRole) が外れて客が真っ暗になりうる。出た時だけ、出どころを残す
            if (DontTouch && !initialState && SerializeMessageCount == 0 && !__instance.Disconnected)
                Logger.Warn($"試合の開始の待ちの間に PlayerInfo が全員へ出る: id={__instance.PlayerId} dirty={__instance.DirtyBits} 呼び元={string.Join(" < ", new System.Diagnostics.StackTrace(1, false).GetFrames().Take(4).Select(f => f.GetMethod()?.Name))}", "GameDataSerialize");
            __result = true;
            return true;
        }
        // CNO の絵を名前に載せて送る時は、その名前のまま送る
        if (Core.CustomNetObject.SerializingSprite) return true;
        if (DontTouch)
        {
            __instance.ClearDirtyBits();
            __result = false;
            return false;
        }
        // バイタルで生きているように見せている死者は、全員への配りの代わりに人ごとに送り分ける
        // (見る人へ本物が届くと、開いているバイタルが死亡のまま戻らない)
        if (SerializeMessageCount == 0 && Modules.Net.VitalsMask.TrySplitBroadcast(__instance))
        {
            __instance.ClearDirtyBits();
            __result = false;
            return false;
        }
        if (SerializeMessageCount > 0)
        {
            SendRealName(__instance);
            __result = true;
            return true;
        }

        if (!Core.Modes.ModeCatalog.Current.UsesStandardRoles
            || !GameStates.IsMeeting
            || ExileController.Instance != null
            || AntiBlackout.IsCached)
        {
            SendRealName(__instance);
            return true;
        }
        __instance.ClearDirtyBits();
        __result = false;
        return false;
    }
    public static void Postfix(NetworkedPlayerInfo __instance)
    {
        if (swappedInfo == null) return;
        if (swappedInfo == __instance) __instance.DefaultOutfit.PlayerName = swappedName;
        swappedInfo = null;
        swappedName = null;
    }

    // 試合中、ホストの手元の名前はホストから見た表示 (役職・タスク数など) に書き換わっている。
    // PlayerInfo は全員に送られるので、送る間だけ本当の名前に戻し、ホストに見えている情報を他の人へ流さない。
    private static NetworkedPlayerInfo swappedInfo;
    private static string swappedName;

    /// <summary>
    /// 全員に同じ名前を一時的に見せている人の、その名前 (Revealer の追放の画面など)。PlayerInfo もこの名前で送る。
    /// 本当の名前で送ると、送った時点で客の画面の名前が本当の名前に戻ってしまう
    /// </summary>
    public static readonly Dictionary<byte, string> SharedNameOverride = new();
    [Attributes.GameModuleInitializer]
    public static void Init() => SharedNameOverride.Clear();

    private static void SendRealName(NetworkedPlayerInfo info)
    {
        var outfit = info.DefaultOutfit;
        if (outfit == null || !Main.AllPlayerNames.TryGetValue(info.PlayerId, out var realName)) return;
        if (SharedNameOverride.TryGetValue(info.PlayerId, out var sharedName)) realName = sharedName;
        if (outfit.PlayerName == realName) return;
        swappedInfo = info;
        swappedName = outfit.PlayerName;
        outfit.PlayerName = realName;
    }
}

[HarmonyPatch(typeof(NetworkedPlayerInfo), nameof(NetworkedPlayerInfo.MarkDirty))]
class NetworkedPlayerInfoMarkDirtyPatch
{
    public static bool Prefix() => GameDataSerializePatch.DontTouch is false;
}
