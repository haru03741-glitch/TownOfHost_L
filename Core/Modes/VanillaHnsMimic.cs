using System.Collections.Generic;
using System.Linq;
using TownOfHostL.Roles.Core;
using UnityEngine;

using static TownOfHostL.Translator;

namespace TownOfHostL.Core.Modes;

/// <summary>
/// 本編のかくれんぼの「鬼まね」。隠れる側の人がペットをかわいがると、少しの間だけ他の人の画面で鬼の姿になる。
/// 鬼の画面でも仲間の鬼に見えるので、その間は襲われない。切れた時に鬼のそばにいると、すぐ捕まえられる。
/// 鬼を隠す試合では、鬼からだけ仲間に見える。
/// </summary>
public static class VanillaHnsMimic
{
    private static readonly Dictionary<byte, int> uses = new();
    private static readonly Dictionary<byte, float> until = new();
    private static readonly Dictionary<byte, float> readyAt = new();

    private static float Now => Time.realtimeSinceStartup;

    internal static void Reset()
    {
        uses.Clear();
        until.Clear();
        readyAt.Clear();
    }

    /// <summary>ペットをかわいがった時 (ホストのみ)。</summary>
    internal static void OnPet(PlayerControl pc)
    {
        if (!VanillaHnsRoleSwap.Active || VanillaHideAndSeekRoles.RoleOf(pc.PlayerId) != CustomRoles.HASMimic) return;
        if (!VanillaHnsRoleSwap.IsLivingHider(pc) || !GameManager.Instance || !GameManager.Instance.GameHasStarted || until.ContainsKey(pc.PlayerId)) return;
        int left = Options.VanillaHnsMimicUses.GetInt() - uses.GetValueOrDefault(pc.PlayerId) - 1;
        if (left < 0 || (readyAt.TryGetValue(pc.PlayerId, out var ready) && Now < ready)) return;
        uses[pc.PlayerId] = uses.GetValueOrDefault(pc.PlayerId) + 1;
        float seconds = Options.VanillaHnsMimicDuration.GetInt();
        until[pc.PlayerId] = Now + seconds;
        VanillaHnsRoleSwap.Disguise(pc, true);
        VanillaHnsIntroNotice.ShowOwn(pc, string.Format(GetString("VanillaHns.MimicOn"), left), seconds);
        Logger.Info($"{pc.Data.PlayerName} が鬼に化けた (残り {left} 回)", nameof(VanillaHnsMimic));
    }

    internal static void Tick()
    {
        if (until.Count == 0) return;
        foreach (var (id, t) in until.ToArray())
        {
            var pc = Players.ById(id);
            bool hiding = pc && VanillaHnsRoleSwap.IsLivingHider(pc);
            if (hiding && Now < t) continue;
            until.Remove(id);
            readyAt[id] = Now + Options.VanillaHnsMimicCooldown.GetInt();
            // 鬼になった人・死んだ人の変装は、役職を替えた時に外れている
            if (hiding) VanillaHnsRoleSwap.Disguise(pc, false);
        }
    }
}
