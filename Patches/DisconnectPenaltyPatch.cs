using AmongUs.Data;
using HarmonyLib;

namespace TownOfHostL;

// Based on https://github.com/Rabek009/MoreGamemodes (Patches/ClientPatch.cs CheckOnlinePermissionsPatch, GPL-3.0)
// 試合の途中で抜けると、本編は手元の保存データの banPoints を積み、一定の点数で部屋の作成と参加を一時的に塞ぐ。
// mod のホストは試合を中断して部屋を立て直すことが多いので、点数を見る直前に 0 に戻す。
// 部屋を作る画面 (開く所・出す所) とローカルの部屋は、オンラインの権限の確かめを通らずに点数を直接見る。
// banPoints は手元だけで計算される値で、サーバー側の BAN とは関係しない。
[HarmonyPatch]
[TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
static class DisconnectPenaltyPatch
{
    [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.CheckOnlinePermissions)), HarmonyPrefix]
    public static void BeforeOnlineCheck() => Clear();

    [HarmonyPatch(typeof(MainMenuManager), nameof(MainMenuManager.OpenCreateGame)), HarmonyPrefix]
    public static void BeforeOpenCreateGame() => Clear();

    [HarmonyPatch(typeof(CreateGameOptions), nameof(CreateGameOptions.Show)), HarmonyPrefix]
    public static void BeforeShowCreateGame() => Clear();

    [HarmonyPatch(typeof(HostLocalGameButton), nameof(HostLocalGameButton.OnClick)), HarmonyPrefix]
    public static void BeforeHostLocal() => Clear();

    private static void Clear() => DataManager.Player.Ban.banPoints = 0f;
}
