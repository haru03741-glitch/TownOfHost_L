using System;
using HarmonyLib;
using TownOfHostL.Modules;

namespace TownOfHostL.Core.Modes;

/// <summary>
/// 本編のかくれんぼの試合の始まりと終わりに、ホストの仕組みへ知らせる (通常モードでは試合の始まりと結果の処理から呼ぶ物)。
///   ・ロビーの印 (開発者の目印) を名前から外す
///   ・前の試合の人 (JoinGuard) を覚え直す。勝った陣営は見ず、かくれんぼの廃村かで決める
/// </summary>
[PatchBundle(PatchBundles.VanillaHideAndSeek)]
public static class VanillaHnsHostTools
{
    private const string Tag = nameof(VanillaHnsHostTools);

    private static bool AmHost => AmongUsClient.Instance && AmongUsClient.Instance.AmHost;

    // 試合の始まり: ロビーの印を名前から外し、この試合の人を覚える
    [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.CoStartGame))]
    private static class StartPatch
    {
        public static void Prefix()
        {
            if (!AmHost) return;
            try { DevTag.RemoveAll(); }
            catch (Exception ex) { Logger.Exception(ex, Tag); }
            try { JoinGuard.OnGameStart(); }
            catch (Exception ex) { Logger.Exception(ex, Tag); }
            // 通常モードの試合ごとの初期化はかくれんぼでは走らないので、ロビーの投票と視聴者の干渉の待ちをここで捨てる
            try { LobbyPoll.OnGameStart(); }
            catch (Exception ex) { Logger.Exception(ex, Tag); }
            try { Modules.Streaming.Audience.Init(); }
            catch (Exception ex) { Logger.Exception(ex, Tag); }
            // 前の通常の試合で生き返った人を、かくれんぼでも死んだ扱いにして CNO の見え方を変えないように
            try { Revive.ClearRevived(); }
            catch (Exception ex) { Logger.Exception(ex, Tag); }
            // 前のロビーや通常の試合の会話を、かくれんぼの後のロビーのチャットの押し出しで送り直さないように
            try { ChatPushOut.Reset(); }
            catch (Exception ex) { Logger.Exception(ex, Tag); }
        }
    }

    [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.OnGameEnd))]
    private static class EndPatch
    {
        public static void Postfix()
        {
            if (!AmHost) return;
            // 勝った陣営は通常モードの試合の物が残っているので見ず、かくれんぼの廃村かで決める
            try { JoinGuard.OnGameEnd(VanillaHnsGameEnd.Aborted); }
            catch (Exception ex) { Logger.Exception(ex, Tag); }
        }
    }
}
