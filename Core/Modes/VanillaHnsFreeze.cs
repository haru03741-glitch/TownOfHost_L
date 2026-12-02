using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TownOfHostL.Roles.Core;
using UnityEngine;

using static TownOfHostL.Translator;

namespace TownOfHostL.Core.Modes;

/// <summary>
/// 本編のかくれんぼの氷鬼。捕まった人は死なずに凍り、仲間がそばに立つと溶ける。全員が凍ったら鬼の勝ち。
/// 凍った人は、砕けるまでの時間が尽きると死ぬ (何もできない時間に終わりを付ける)。この時間は溶けても戻らない。
/// 鬼が近くにいる間は砕ける時間が進まないので、鬼は凍った人のそばで待っていても得をしない。
/// </summary>
public static class VanillaHnsFreeze
{
    private const float HelpRange = 1.2f;
    private const float GuardRange = 3f;
    // 境目に立つ人で知らせが点滅しないように
    private const float GuardMargin = 0.4f;
    private const float ShowInterval = 0.5f;
    // 何度も凍った人でも、これだけは助けを待てる
    private const float MinLife = 10f;
    private const float TickInterval = 0.1f;
    private const float EndDelay = 1.5f;
    private const float PullBackInterval = 1f;
    private const float PullBackRange = 0.7f;
    private const string Why = "freeze";
    private const string WhyRescue = "rescue";

    // 氷の塊 (4×6 マス)
    private const byte ColorCyan = 10;
    private const string IceTags = "<size=85%><line-height=97%><cspace=0.16em>";
    private const string IceSprite = "<mark=#e8fbff>WWWW</mark>\n<mark=#e8fbff>W</mark><mark=#ffffff>W</mark><mark=#9fe4fa>W</mark><mark=#6fc6ea>W</mark>\n<mark=#e8fbff>W</mark><mark=#9fe4fa>WW</mark><mark=#6fc6ea>W</mark>\n<mark=#c4f1ff>W</mark><mark=#9fe4fa>W</mark><mark=#ffffff>W</mark><mark=#6fc6ea>W</mark>\n<mark=#c4f1ff>W</mark><mark=#9fe4fa>WW</mark><mark=#4aa6d2>W</mark>\n<mark=#6fc6ea>WWW</mark><mark=#4aa6d2>W</mark>\n<alpha=#00>W\nW";

    // 氷の上に溶け具合の目盛りを 4 マス載せる。絵は縦の中央揃えなので、下にも透明な行を足して氷の位置を変えない
    private static string Sprite(int bars)
    {
        string on = bars > 0 ? $"<mark=#ff9a1f>{new string('W', bars)}</mark>" : "";
        string off = bars < 4 ? $"<mark=#1f3a4d>{new string('W', 4 - bars)}</mark>" : "";
        return $"{IceTags}{on}{off}\n{IceSprite}\nW";
    }

    // 出し終えた後にも見た目を送り直す (画面が 0.5 秒ほど止まった客では、出す時の送り直しも間に合わない)
    private static readonly float[] RefreshDelays = [1.5f, 4f];

    private sealed class Ice
    {
        public Vector2 Position;
        public float Progress;
        public float NextPullBack;
        public CustomNetObject Object;
        public string Shown;
        public float NextShow;
        public bool Guarded;
    }

    private static readonly Dictionary<byte, Ice> frozen = new();
    // 砕けるまでの残り。溶けても戻らない
    private static readonly Dictionary<byte, float> life = new();
    private static readonly Dictionary<byte, float> boostUntil = new();
    // 溶かしている人に出している知らせ
    private static readonly Dictionary<byte, (string Text, float At)> helping = new();
    private static float allFrozenAt;
    private static bool over;
    private static float sinceTick;

    private static float Now => Time.realtimeSinceStartup;
    private static bool Breaks => Options.VanillaHnsIceLife.GetInt() > 0;
    public static bool Enabled => Options.VanillaHnsCatch.GetValue() == 3;
    public static bool IsFrozen(byte id) => frozen.Count > 0 && frozen.ContainsKey(id);
    public static bool IsFreeHider(PlayerControl pc) => VanillaHnsRoleSwap.IsLivingHider(pc) && !IsFrozen(pc.PlayerId);

    internal static void Reset()
    {
        frozen.Clear();
        life.Clear();
        boostUntil.Clear();
        helping.Clear();
        allFrozenAt = 0f;
        over = false;
    }

    internal static void Freeze(PlayerControl seeker, PlayerControl target)
    {
        var id = target.PlayerId;
        VanillaHnsSpeed.FinishCatch(seeker, target);
        var ice = frozen[id] = new Ice { Position = target.transform.position };
        life[id] = Math.Max(MinLife, life.GetValueOrDefault(id, Options.VanillaHnsIceLife.GetInt()));
        boostUntil.Remove(id);
        VanillaHnsSpeed.Clear(id, WhyRescue);
        VanillaHnsSpeed.Set(id, Why, 0f);
        // 氷を頭上の名前の下に重ねる
        ice.Object = CustomNetObject.Create(Sprite(0), target.GetTruePosition(), ColorCyan);
        // 長く残る物なので、客の画面が止まった時に借りた人の姿のまま残らないよう送り直す
        ice.Object?.ResendSprite();
        foreach (var delay in RefreshDelays)
            _ = new LateTask(() => ice.Object?.RefreshSprite(), delay, "VanillaHnsFreeze.Refresh");

        var free = Players.All.Where(IsFreeHider).ToList();
        var text = string.Format(GetString("VanillaHns.SomeoneFrozen"), target.Data.PlayerName, RoomName(ice.Position), free.Count);
        foreach (var pc in free) VanillaHnsIntroNotice.ShowOwn(pc, text, 4f);
        Logger.Info($"{target.Data.PlayerName} が凍った (凍っていない人 {free.Count}・砕けるまで {life[id]:0})", nameof(VanillaHnsFreeze));
    }

    private static string RoomName(Vector2 pos)
    {
        var room = ShipStatus.Instance.AllRooms.FirstOrDefault(r => r && r.roomArea && r.roomArea.OverlapPoint(pos));
        return DestroyableSingleton<TranslationController>.Instance.GetString(room ? room.RoomId : SystemTypes.Hallway);
    }

    /// <summary>凍った人を狙ったキルを、キルの届く所にいる凍っていない人へ替える (溶かしに来た人が凍った人の陰に隠れられないように)。いなければ null。</summary>
    internal static PlayerControl Redirect(PlayerControl seeker, PlayerControl target)
    {
        if (!IsFrozen(target.PlayerId)) return target;
        Vector2 from = seeker.GetTruePosition();
        // 客の画面で届いていた相手を取りこぼさないよう、送られてくる間に動く分を足す
        float range = GameManager.Instance.LogicOptions.GetKillDistance() + 0.4f;
        return Players.All
            .Where(pc => IsFreeHider(pc) && !pc.inVent && !pc.onLadder && !pc.inMovingPlat)
            // 守られている人と、殺すと勝ってしまうトロールへは替えない
            .Where(pc => !VanillaHnsAbilities.IsGuarded(pc.PlayerId) && VanillaHideAndSeekRoles.RoleOf(pc.PlayerId) != CustomRoles.HASTroll)
            .Where(pc => Vector2.Distance(pc.GetTruePosition(), from) <= range
                && !PhysicsHelpers.AnythingBetween(from, pc.GetTruePosition(), Constants.ShipAndObjectsMask, false))
            .OrderBy(pc => Vector2.Distance(pc.GetTruePosition(), from))
            .FirstOrDefault();
    }

    internal static void Tick()
    {
        if (!Enabled || over) return;
        sinceTick += Time.fixedDeltaTime;
        if (sinceTick < TickInterval) return;
        float dt = sinceTick;
        sinceTick = 0f;
        if (frozen.Count > 0) TickFrozen(dt);
        foreach (var (id, until) in boostUntil.ToArray())
        {
            if (Now < until) continue;
            boostUntil.Remove(id);
            VanillaHnsSpeed.Clear(id, WhyRescue);
        }
        CheckAllFrozen();
    }

    private static void TickFrozen(float dt)
    {
        var seekers = Players.All.Where(pc => VanillaHnsRoleSwap.IsSeeker(pc) && !pc.Data.IsDead).ToList();
        var helpers = Players.All.Where(pc => IsFreeHider(pc) && !pc.inVent).ToList();
        var helped = new Dictionary<byte, string>();
        float thaw = Options.VanillaHnsThawTime.GetInt();
        foreach (var (id, ice) in frozen.ToArray())
        {
            var pc = Players.ById(id);
            if (!VanillaHnsRoleSwap.IsLivingHider(pc))
            {
                Remove(id, ice);
                continue;
            }
            PullBack(pc, ice);
            var near = helpers.Where(h => Vector2.Distance(h.transform.position, ice.Position) <= HelpRange).ToList();
            // 大勢で囲めば鬼の前でもすぐ溶かせる、とならないよう、鬼が近い間は何人いても 1 人分
            float guardRange = ice.Guarded ? GuardRange + GuardMargin : GuardRange;
            bool guarded = ice.Guarded = seekers.Any(s => Vector2.Distance(s.transform.position, ice.Position) <= guardRange);
            int hands = Math.Min(near.Count, guarded ? 1 : 2);
            // 離れてもすぐには戻らず、ゆっくり凍り直す
            ice.Progress = Math.Max(0f, ice.Progress + (hands > 0 ? hands * dt / thaw : -dt / thaw / 2f));
            if (ice.Progress >= 1f)
            {
                Thaw(pc, ice, near);
                continue;
            }
            if (Breaks && !guarded && near.Count == 0 && (life[id] -= dt) <= 0f)
            {
                Remove(id, ice);
                Logger.Info($"{pc.Data.PlayerName} が砕けた", nameof(VanillaHnsFreeze));
                pc.RpcMurderPlayer(pc, true); // キルの入口を通さない: 本編のかくれんぼの間は TOHL の役職が休んでいる
                continue;
            }
            int bars = Math.Min(4, (int)(ice.Progress * 4f) + (near.Count > 0 ? 1 : 0));
            // 目盛りは氷の絵に出す。氷が出せていない間だけ文に付ける
            ice.Object?.ChangeSprite(Sprite(bars));
            var gauge = ice.Object?.IsLive == true ? "" : new string('■', bars) + new string('□', 4 - bars);
            var text = bars > 0 ? string.Format(GetString("VanillaHns.Thawing"), gauge)
                : !Breaks ? GetString("VanillaHns.FrozenForever")
                : guarded ? GetString("VanillaHns.FrozenGuarded")
                : string.Format(GetString("VanillaHns.Frozen"), Mathf.CeilToInt(life[id] / 5f) * 5);
            if (ice.Shown != text && Now >= ice.NextShow)
            {
                ice.NextShow = Now + ShowInterval;
                ice.Shown = text;
                VanillaHnsIntroNotice.ShowOwn(pc, text, 120f);
            }
            foreach (var h in near) helped[h.PlayerId] = string.Format(GetString("VanillaHns.Helping"), pc.Data.PlayerName, gauge);
        }
        foreach (var (id, text) in helped)
        {
            var before = helping.GetValueOrDefault(id);
            if (Now < before.At + ShowInterval || (before.Text == text && Now < before.At + 2f) || !IsFreeHider(Players.ById(id))) continue;
            helping[id] = (text, Now);
            VanillaHnsIntroNotice.ShowOwn(Players.ById(id), text, 3f);
        }
    }

    private static void CheckAllFrozen()
    {
        if (frozen.Count == 0 || Players.All.Any(IsFreeHider))
        {
            allFrozenAt = 0f;
            return;
        }
        if (allFrozenAt == 0f) allFrozenAt = Now;
        if (Now - allFrozenAt < EndDelay || Options.NoGameEnd.GetBool()) return;
        Logger.Info("全員が凍った", nameof(VanillaHnsFreeze));
        GameManager.Instance.RpcEndGame(GameOverReason.HideAndSeek_ImpostorsByKills, false);
    }

    // 足を止めても、ベント・梯子・ポータルでは動けるので、凍った場所へ戻す
    private static void PullBack(PlayerControl pc, Ice ice)
    {
        if (Now < ice.NextPullBack || pc.onLadder || pc.inMovingPlat) return;
        if (pc.inVent)
        {
            ice.NextPullBack = Now + PullBackInterval;
            var vent = ShipStatus.Instance.AllVents.OrderBy(v => Vector2.Distance(v.transform.position, ice.Position)).FirstOrDefault();
            if (vent) pc.MyPhysics.RpcBootFromVent(vent.Id);
            return;
        }
        if (pc.walkingToVent || Vector2.Distance(pc.transform.position, ice.Position) <= PullBackRange) return;
        if (!Modules.Net.SnapToBudget.CanSend()) return;
        ice.NextPullBack = Now + PullBackInterval;
        ExtendedPlayerControl.SendSnapTo(pc.NetTransform, ice.Position);
        Modules.Net.SnapToBudget.Record();
    }

    private static void Thaw(PlayerControl pc, Ice ice, List<PlayerControl> rescuers)
    {
        Remove(pc.PlayerId, ice);
        VanillaHnsCatch.Protect(pc.PlayerId);
        VanillaHnsIntroNotice.ShowOwn(pc, GetString("VanillaHns.Thawed"), 3f);
        foreach (var r in rescuers)
        {
            VanillaHnsIntroNotice.ShowOwn(r, string.Format(GetString("VanillaHns.Rescued"), pc.Data.PlayerName), 3f);
            VanillaHnsDash.Refill(r.PlayerId);
        }
        // 助けた人も助けられた人も、その場から一緒に逃げられるように速くする
        foreach (var p in rescuers.Append(pc)) Boost(p.PlayerId);
        Logger.Info($"{pc.Data.PlayerName} が溶けた (助けた人 {string.Join(", ", rescuers.Select(r => r.Data.PlayerName))})", nameof(VanillaHnsFreeze));
    }

    private static void Boost(byte id)
    {
        float factor = Options.VanillaHnsRescueSpeed.GetInt() / 100f;
        if (factor <= 1f) return;
        boostUntil[id] = Now + Options.VanillaHnsRescueTime.GetInt();
        VanillaHnsSpeed.Set(id, WhyRescue, factor);
    }

    private static void Remove(byte id, Ice ice)
    {
        frozen.Remove(id);
        VanillaHnsSpeed.Clear(id, Why);
        ice.Object?.Despawn();
        // 「凍っている」の知らせを消す。溶けた時はこの後の知らせが上書きする
        VanillaHnsIntroNotice.ClearOwn(Players.ById(id));
    }

    // 終わった後に凍らせたり砕いたりしない。凍っている人は、結果の判定 (狐) が読むので残す
    [HarmonyPatch(typeof(GameManager), nameof(GameManager.RpcEndGame)), PatchBundle(PatchBundles.VanillaHideAndSeek)]
    private static class EndPatch
    {
        public static void Prefix()
        {
            if (!AmongUsClient.Instance.AmHost) return;
            over = true;
        }
    }
}
