using System.Collections.Generic;
using TownOfHostL.Attributes;
using TownOfHostL.Roles.Core;
using UnityEngine;

namespace TownOfHostL.Modules;

///   暗転 (視界 0) と一緒に使うと全部影に隠れるので、この時は暗転もリアクターの点滅もしない。
public static class SeerFlash
{
    public static readonly Color Blue = new Color32(42, 187, 245, 255);

    private const int CoverSize = 12000;
    private const string FontName = "NotoSansJP-Regular SDF";
    private const string CoverColor = "#176584B0";
    private const string DarkColor = "#00000099";
    private static readonly string Cover = MakeCover(CoverColor);
    private static readonly string DarkCover = MakeCover(DarkColor);
    private static string MakeCover(string color) => $"<font=\"{FontName}\"><line-height=0><size={CoverSize}%><color={color}>█</color></size><br>";

    private const float DarkDuration = 0.2f;

    private static OptionItem Mode;
    private static readonly Dictionary<byte, int> showing = new();
    private static readonly HashSet<byte> darkening = new();
    private static int generation;
    private const float BlockAfterReport = 5f;
    private static float blockedUntil;

    public static void SetupCustomOption()
    {
        Mode = StringOptionItem.Create("SeerFlashColor", new string[] { "SeerFlashColor.Blue", "SeerFlashColor.Red" }, 0, TabGroup.ModMainSettings, true)
            .SetColor(Blue)
            .SetGameMode(CustomGameMode.All).SetNeedsRoles();
    }

    [GameModuleInitializer]
    public static void Init()
    {
        showing.Clear();
        darkening.Clear();
        generation++;
        blockedUntil = 0f;
    }

    static bool UsesBlueOnVanilla => Mode == null || Mode.GetValue() == 0;

    public static bool Applies(PlayerControl seer)
        => seer != null && seer.IsAlive() && !GmOptions.IsGM(seer) && (seer.Is(CustomRoles.Seer) || seer.Is(CustomRoles.AddSeer));

    public static bool Holds(PlayerControl player, PlayerControl seer)
        => player != null && seer != null && player.PlayerId == seer.PlayerId && showing.ContainsKey(seer.PlayerId)
            && GameStates.IsInGame && !GameStates.IsMeeting;

    public static string Wrap(PlayerControl seer, string name) => (darkening.Contains(seer.PlayerId) ? DarkCover : Cover) + name;

    public static bool TryShow(PlayerControl seer)
    {
        if (seer == null || !AmongUsClient.Instance || !AmongUsClient.Instance.AmHost) return false;
        if (!GameStates.IsInGame || GameStates.IsMeeting || Time.realtimeSinceStartup < blockedUntil) return false;

        if (seer.AmOwner)
        {
            Utils.VanillaFlash(Blue, Options.KillFlashDuration.GetFloat());
            seer.KillFlashBlackOut();
            return true;
        }

        var clientId = seer.GetClientId();
        if (clientId < 0) return false;
        if (Net.ModClientSync.IsPeer(clientId))
        {
            if (!ClientEffects.Flash(seer, Blue, Options.KillFlashDuration.GetFloat())) return false;
            seer.KillFlashBlackOut();
            return true;
        }

        if (!UsesBlueOnVanilla) return false;
        if (IntroRolePage.HoldsNames(seer.PlayerId) || IntroTeamLabel.Holds(seer, seer)) return false;
        var name = NameNow(seer);
        if (string.IsNullOrEmpty(name)) return false;

        int gen = ++generation;
        showing[seer.PlayerId] = gen;
        darkening.Remove(seer.PlayerId);
        HudManagerPatch.LastSetNameDesyncCount++;
        NameRpcBatcher.Enqueue(clientId, seer.NetId, seer.Data.NetId, Wrap(seer, name), true);
        _ = new LateTask(() => Darken(seer, gen), Options.KillFlashDuration.GetFloat(), "SeerFlash.Darken");
        PlayChime(seer);
        return true;
    }

    /// 暗転とリアクターの音の代わりに、守りの失敗の音 (本人の画面のどこにいても同じ大きさ) を本人にだけ鳴らす。
    private static void PlayChime(PlayerControl seer)
    {
        if (HasKillButtonOnOwnScreen(seer)) return;
        PlayerControl far = null;
        float best = -1f;
        foreach (var pc in Main.AllPlayerControls)
        {
            if (pc == null || pc == seer || pc.Data == null || pc.Data.Disconnected) continue;
            float d = ((Vector2)(pc.transform.position - seer.transform.position)).sqrMagnitude;
            if (d > best) { best = d; far = pc; }
        }
        seer.RpcProtectedMurderPlayer(far ?? seer);
    }

    private static bool HasKillButtonOnOwnScreen(PlayerControl seer)
        => seer.CanUseKillButton()
            || seer.GetCustomRole().GetRoleTypes() is AmongUs.GameOptions.RoleTypes.Impostor or AmongUs.GameOptions.RoleTypes.Shapeshifter or AmongUs.GameOptions.RoleTypes.Phantom;

    private static void Darken(PlayerControl seer, int gen)
    {
        if (seer == null || !showing.TryGetValue(seer.PlayerId, out var g) || g != gen) return;
        if (!GameStates.IsInGame || GameStates.IsMeeting || !CanSend(seer)) { End(seer, gen); return; }
        var name = NameNow(seer);
        if (string.IsNullOrEmpty(name)) { End(seer, gen); return; }
        darkening.Add(seer.PlayerId);
        HudManagerPatch.LastSetNameDesyncCount++;
        NameRpcBatcher.Enqueue(seer.GetClientId(), seer.NetId, seer.Data.NetId, Wrap(seer, name), true);
        _ = new LateTask(() => End(seer, gen), DarkDuration, "SeerFlash.End");
    }

    private static void End(PlayerControl seer, int gen)
    {
        if (seer == null || !showing.TryGetValue(seer.PlayerId, out var g) || g != gen) return;
        showing.Remove(seer.PlayerId);
        darkening.Remove(seer.PlayerId);
        if (!GameStates.IsInGame || GameStates.IsMeeting || !CanSend(seer)) return;
        var name = NameNow(seer);
        if (!string.IsNullOrEmpty(name)) seer.RpcSetNamePrivate(name, true, seer, force: true);
    }

    public static void ClearAll()
    {
        blockedUntil = Time.realtimeSinceStartup + BlockAfterReport;
        if (showing.Count == 0) return;
        var ids = new List<byte>(showing.Keys);
        showing.Clear();
        darkening.Clear();
        generation++;
        foreach (var id in ids)
        {
            var pc = Utils.GetPlayerById(id);
            if (!CanSend(pc)) continue;
            var name = NameNow(pc);
            if (!string.IsNullOrEmpty(name)) pc.RpcSetNamePrivate(name, true, pc, force: true);
        }
    }

    private static bool CanSend(PlayerControl pc) => pc != null && pc.Data != null && !pc.Data.Disconnected && pc.GetClientId() >= 0;

    private static string NameNow(PlayerControl seer)
        => Main.LastNotifyNames.TryGetValue((seer.PlayerId, seer.PlayerId), out var name) && !string.IsNullOrEmpty(name) ? name
            : Main.AllPlayerNames.TryGetValue(seer.PlayerId, out var plain) ? plain
            : seer.Data?.PlayerName;
}
