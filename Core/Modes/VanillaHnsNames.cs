using System;
using System.Linq;
using HarmonyLib;
using TownOfHostL.Modules;
using UnityEngine;

namespace TownOfHostL.Core.Modes;

/// かくれんぼの試合中の名前の飾り (プレイヤーの番号・幽霊と GM に見せる役職・タスク・死因)。見る人ごとに、変わった時だけ送る。
/// 中身を決める設定と文は通常モードと同じ物を使う。本人の名前は VanillaHnsIntroNotice のお知らせが使うので触らない。
[PatchBundle(PatchBundles.VanillaHideAndSeek)]
public static class VanillaHnsNames
{
    // イントロの間は鬼の名前の横に役職のお知らせを出しているので、それが戻ってから始める
    private const float StartDelay = 11f;
    private const float Interval = 1f;
    private static float nextAt;
    private static bool ended;

    [TownOfHostL.Attributes.GameModuleInitializer]
    public static void Reset()
    {
        nextAt = 0f;
        ended = false;
    }

    internal static void Tick()
    {
        float now = Time.realtimeSinceStartup;
        if (ended || now < nextAt || VanillaHnsMeeting.Active || !GameStates.IsInTask || Main.IntroEndTime == DateTime.MinValue) return;
        nextAt = now + Interval;
        if ((DateTime.Now - Main.IntroEndTime).TotalSeconds < StartDelay) return;
        Update();
    }

    private static void Update()
    {
        var all = Main.AllPlayerControls.Where(pc => pc && pc.Data != null && !pc.Data.Disconnected && !CustomNetObject.Is(pc)).ToArray();
        foreach (var seer in all)
            foreach (var seen in all)
            {
                if (seer == seen) continue;
                try { Put(seer, seen, Build(seer, seen)); }
                catch (Exception ex) { Logger.Exception(ex, nameof(VanillaHnsNames)); }
            }
    }

    // ホストの手元で SetName を使うと PlayerInfo の名前まで変わり、次に送る PlayerInfo で全員に飾りが見える。文字だけを書く
    private static void Put(PlayerControl seer, PlayerControl seen, string name)
    {
        if (!seer.AmOwner) { seen.RpcSetNamePrivate(name, true, seer); return; }
        var label = seen.cosmetics ? seen.cosmetics.nameText : null;
        if (label && label.text != name) label.text = name;
    }

    private static string PlainName(PlayerControl pc) => Main.AllPlayerNames.TryGetValue(pc.PlayerId, out var name) ? name : pc.Data.PlayerName;

    private static string Build(PlayerControl seer, PlayerControl seen)
    {
        var looks = Looks(seen);
        var name = PlayerIdTag.Prefix(looks.PlayerId) + PlainName(looks);
        var (shown, text) = Utils.GetRoleNameAndProgressTextData(false, seer, seen);
        return (shown ? $"<size={Main.RoleTextSize}>{text}</size>\r\n" : "") + name + NameParts.DeathReason(seer, seen);
    }

    private static PlayerControl Looks(PlayerControl seen)
    {
        if (seen.CurrentOutfitType != PlayerOutfitType.Shapeshifted) return seen;
        var worn = seen.CurrentOutfit?.PlayerName;
        return Main.AllPlayerControls.FirstOrDefault(pc => pc && pc.Data != null && pc.Data.PlayerName == worn) ?? seen;
    }

    /// PlayerInfo を送り直した人の名前は、受け取った側で素の名前に戻っている。
    internal static void Forget(PlayerControl seen)
    {
        if (Main.LastNotifyNames == null) return;
        foreach (var seer in Main.AllPlayerControls) Main.LastNotifyNames[(seen.PlayerId, seer.PlayerId)] = PlainName(seen);
    }

    [HarmonyPatch(typeof(GameManager), nameof(GameManager.RpcEndGame))]
    private static class EndPatch
    {
        public static void Prefix()
        {
            if (ended || !AmongUsClient.Instance.AmHost || !GameStates.IsInGame) return;
            ended = true;
            try
            {
                foreach (var seen in Main.AllPlayerControls)
                    foreach (var seer in Main.AllPlayerControls)
                        if (seen && seer && seen != seer && seen.Data != null && seer.Data != null && !seer.Data.Disconnected)
                            Put(seer, seen, PlainName(seen));
                NameRpcBatcher.Flush();
            }
            catch (Exception ex) { Logger.Exception(ex, nameof(VanillaHnsNames)); }
        }
    }
}
