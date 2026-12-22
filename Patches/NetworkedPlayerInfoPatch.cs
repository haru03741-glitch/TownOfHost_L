//参考：TOH-K
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;

namespace TownOfHostL;



[HarmonyPatch(typeof(NetworkedPlayerInfo), nameof(NetworkedPlayerInfo.Serialize))]
[TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
class GameDataSerializePatch
{
   
    public static int SerializeMessageCount;
    
    /// <summary>
    /// PlayerInfo を配らない間。試合の開始の待ち (<see cref="Modules.Net.StartWindow.Holding"/>) と、役職が立てる止め (書き込みはこちら)
    /// </summary>
    public static bool DontTouch
    {
        get => held || Modules.Net.StartWindow.Holding;
        set => held = value;
    }
    private static bool held;

    public static bool Prefix(NetworkedPlayerInfo __instance, ref bool __result, [HarmonyArgument(1)] bool initialState)
    {
        // 他の仕組みが客へ直に送る PlayerInfo。コマンド隠しの死亡扱いが上書きされるので、隠しをかけ直してもらう
        if (SerializeMessageCount > 0 && !initialState) Modules.Net.ChatShield.NoteRealDataSent(__instance);
        // 試合の開始の待ちで全員を Disconnected にして抱えている間は、全員への配りを止める。
        // この間に本物の PlayerInfo (Disconnected=false) が 1 本でも出ると、本編の客の全員のイントロの起点が外れて真っ暗になる
        // (2026-12-06: 開始の直前の名前の変更などで出て、2 試合目から全員が湧き位置を選べなかった)。
        // 名前などはイントロで全員へ送り直すので、ここで止めても欠けない
        if (Modules.Net.StartWindow.Holding && !initialState && SerializeMessageCount == 0)
        {
            if (!__instance.Disconnected)
                Logger.Info($"試合の開始の待ちの間の PlayerInfo の配りを止めた: id={__instance.PlayerId} dirty={__instance.DirtyBits}", "GameDataSerialize");
            __instance.ClearDirtyBits();
            __result = false;
            return false;
        }
        // 試合が始まってからイントロまでと、試合が終わってから (InGame が立っていない間) も、ホストの手元の名前はホストから見た表示になっている。
        // ここで本当の名前に戻さずに配ると、客の手元の PlayerInfo の名前 (試合の情報の人の一覧が出す欄) にホストの見え方が残る
        if (AmongUsClient.Instance == null
            || (!GameStates.IsInGame && AmongUsClient.Instance.GameState is not (InnerNet.InnerNetClient.GameStates.Started or InnerNet.InnerNetClient.GameStates.Ended)))
        {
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
        if (swappedInfo != null)
        {
            if (swappedInfo == __instance) __instance.DefaultOutfit.PlayerName = swappedName;
            swappedInfo = null;
            swappedName = null;
        }
        Modules.Net.SoloExile.OnSerialized(__instance);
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
[TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
class NetworkedPlayerInfoMarkDirtyPatch
{
    public static bool Prefix() => GameDataSerializePatch.DontTouch is false;
}
