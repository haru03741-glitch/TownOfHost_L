using System.Collections.Generic;
using TownOfHostL.Attributes;
using TownOfHostL.Roles.Core;
using UnityEngine;

namespace TownOfHostL.Modules;

/// <summary>
/// シーア・シーイングのキルフラッシュを青く光らせる (元の役職の光の色)。ほかの理由のキルフラッシュは赤のまま。
///
/// - ホスト: 本編のキルフラッシュと同じ物 (視界 0 + 色の板 + 警報音) を手元で青く出す。
/// - TOHL を入れた客: 演出の RPC で、その客の手元で同じ物を出させる (視界 0 は設定の送信で)。
/// - MOD なしの客: 本人の画面の本人の名前に、画面を覆う大きさの半透明の青い四角を足し、光る長さの後に名前を戻す。音は守りの割れる音
///   (<see cref="IntroRolePage"/> と同じ型)。視界の外の影は名前より手前に描かれるので、青くなるのは見えている範囲だけ。
///   暗転 (視界 0) と一緒に使うと全部影に隠れるので、この時は暗転もリアクターの点滅もしない。
///   名前を使えない時 (会議中・イントロの名前を使っている間) は、その 1 回だけ今までの赤い光にする。
/// </summary>
public static class SeerFlash
{
    /// <summary>光の色 (シーアの元の光の色)</summary>
    public static readonly Color Blue = new Color32(42, 187, 245, 255);

    // 四角の大きさ (%)。IntroRolePage で画面を覆うと確かめた大きさ
    private const int CoverSize = 12000;
    private const string FontName = "NotoSansJP-Regular SDF";
    // 本編のキルフラッシュ (視界 0 で暗くなった上に、リアクターの赤 (α 0.37) が重なる) と同じ見え方を 1 枚で出す色。
    // 暗くなった明るさを元の約 0.5 倍として、α = 1 - 0.63 × 0.5 ≈ 0.69、色 = 0.37 × 青 / 0.69 ≈ 0.54 × 青
    private const string CoverColor = "#176584B0";
    private static readonly string Cover = $"<font=\"{FontName}\"><line-height=0><size={CoverSize}%><color={CoverColor}>█</color></size><br>";

    // 暗転と違って見えにくくならないので、暗転の長さより少し長く出す (0.3 秒の設定では客の画面で 0.17 秒ほどしか映らなかった・2026-12-05 実測)
    private const float ExtraDuration = 0.2f;

    private static OptionItem Mode;
    // 名前に四角を足している人と、その回の番号 (後から来た回の戻しだけを効かせる)
    private static readonly Dictionary<byte, int> showing = new();
    private static int generation;
    // 通報から会議の画面が出るまでの間は出さない (四角を足した名前が会議の名前の後に届くと、会議の札に残る)
    private const float BlockAfterReport = 5f;
    private static float blockedUntil;

    public static void SetupCustomOption()
    {
        Mode = StringOptionItem.Create("SeerFlashColor", new string[] { "SeerFlashColor.Blue", "SeerFlashColor.Red" }, 0, TabGroup.ModMainSettings, true)
            .SetColor(Blue)
            .SetGameMode(CustomGameMode.All);
    }

    [GameModuleInitializer]
    public static void Init()
    {
        showing.Clear();
        generation++;
        blockedUntil = 0f;
    }

    static bool UsesBlueOnVanilla => Mode == null || Mode.GetValue() == 0;

    /// <summary>この人のキルフラッシュを青くするか (生きているシーア・シーイング)</summary>
    public static bool Applies(PlayerControl seer)
        => seer != null && seer.IsAlive() && !GmOptions.IsGM(seer) && (seer.Is(CustomRoles.Seer) || seer.Is(CustomRoles.AddSeer));

    /// <summary>この人の画面の本人の名前に、青い四角を足している間か</summary>
    public static bool Holds(PlayerControl player, PlayerControl seer)
        => player != null && seer != null && player.PlayerId == seer.PlayerId && showing.ContainsKey(seer.PlayerId)
            && GameStates.IsInGame && !GameStates.IsMeeting;

    public static string Wrap(string name) => Cover + name;

    /// <summary>
    /// 青い光を出す。出せない時は false (呼んだ側が今までの赤い光を出す)。
    /// </summary>
    public static bool TryShow(PlayerControl seer)
    {
        if (seer == null || !AmongUsClient.Instance || !AmongUsClient.Instance.AmHost) return false;
        if (!GameStates.IsInGame || GameStates.IsMeeting || Time.realtimeSinceStartup < blockedUntil) return false;

        // ホストと TOHL を入れた客は、本編のキルフラッシュ (視界 0 + 色の板 + 警報音) を青で出す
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
        // 覚えている名前は四角なしのまま (戻す時・ほかの送りの比べに使う)。四角を足した名前は直に送る
        HudManagerPatch.LastSetNameDesyncCount++;
        NameRpcBatcher.Enqueue(clientId, seer.NetId, seer.Data.NetId, Wrap(name), true);
        _ = new LateTask(() => End(seer, gen), Options.KillFlashDuration.GetFloat() + ExtraDuration, "SeerFlash.End");
        PlayChime(seer);
        return true;
    }

    /// <summary>
    /// 暗転とリアクターの音の代わりに、守りの失敗の音 (本人の画面のどこにいても同じ大きさ) を本人にだけ鳴らす。
    /// 受け手を殺し手にした守られたキルの失敗を、本人宛てに送る。受け手の画面ではキルクールが最初から数え直しになるので、
    /// 本人の画面でキルボタンを持つ人には鳴らさない。守りの割れる絵は対象の所に出るので、本人から一番遠い人を対象にする。
    /// </summary>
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

    private static void End(PlayerControl seer, int gen)
    {
        if (seer == null || !showing.TryGetValue(seer.PlayerId, out var g) || g != gen) return;
        showing.Remove(seer.PlayerId);
        if (!GameStates.IsInGame || GameStates.IsMeeting || !CanSend(seer)) return;
        var name = NameNow(seer);
        if (!string.IsNullOrEmpty(name)) seer.RpcSetNamePrivate(name, true, seer, force: true);
    }

    /// <summary>会議の前に全部外す (会議の札に四角が残らないよう、会議の名前を送る前に呼ぶ)</summary>
    public static void ClearAll()
    {
        blockedUntil = Time.realtimeSinceStartup + BlockAfterReport;
        if (showing.Count == 0) return;
        var ids = new List<byte>(showing.Keys);
        showing.Clear();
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
