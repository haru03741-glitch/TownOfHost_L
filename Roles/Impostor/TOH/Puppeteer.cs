using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using AmongUs.GameOptions;

using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Impostor;
public sealed class Puppeteer : RoleBase, IImpostor
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Puppeteer),
            player => new Puppeteer(player),
            CustomRoles.Puppeteer,
            () => RoleTypes.Impostor,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.ImpTOH + 1000,
            SetupOptionItem,
            "パペッティア"
        );
    public Puppeteer(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {

        Holdings.Subscribe(CustomRoleManager.OnFixedUpdateOthers, OnFixedUpdateOthers);
    }
    /// <summary>
    /// Key: ターゲットのPlayerId, Value: パペッティア
    /// </summary>
    private static OptionItem OptionKillCooldown, OptionPuppetDelay;
    enum OptionName { PuppeteerPuppetCool }
    private static void SetupOptionItem()
    {
        OptionKillCooldown = RoleKillCooldown.Create(RoleInfo);
        OptionPuppetDelay = FloatOptionItem.Create(RoleInfo, OptionName.PuppeteerPuppetCool, new(0f, 100f, 0.5f), 0f, false).SetValueFormat(OptionFormat.Seconds);
        OverrideKilldistance.Create(RoleInfo);
    }
    public float CalculateKillCooldown() => RoleKillCooldown.Get(OptionKillCooldown);

    private static Dictionary<byte, Puppeteer> Puppets = new(15);
    // 操り始めた時刻 (すぐにはキルさせない設定で使う)
    private static readonly Dictionary<byte, float> PuppetSince = new();
    public override bool NeedsSeenNames => true;

    // 同じ役職が複数いる時に、1 人の作成や破棄で他の持ち主の分まで消さないよう、共有の一覧は試合の開始で空にし、破棄では自分の分だけ外す
    [TownOfHostL.Attributes.GameModuleInitializer]
    public static void Init() => Puppets.Clear();
    public override void OnDestroy()
    {
        foreach (var targetId in Puppets.Where(kv => kv.Value == this).Select(kv => kv.Key).ToArray())
            Puppets.Remove(targetId);
    }

    // 人形にするのはキルでないので、守りより前に振り分ける (人形にした人の守りを使わせない。守りは人形が殺す人で通す)
    public bool OnCheckMurderBeforeGuards(MurderInfo info)
    {
        if (info.IsSuicide) return true;
        var (puppeteer, target) = info.AttemptTuple;

        Puppets[target.PlayerId] = this;
        PuppetSince[target.PlayerId] = UnityEngine.Time.time;
        puppeteer.SetKillCooldown();
        Utils.NotifyRoles(SpecifySeer: puppeteer);
        return false;
    }
    public override void OnReportDeadBody(PlayerControl _, NetworkedPlayerInfo __)
    {
        Puppets.Clear();
    }
    public static void OnFixedUpdateOthers(PlayerControl puppet)
    {
        if (!AmongUsClient.Instance.AmHost) return;

        if (Puppets.TryGetValue(puppet.PlayerId, out var puppeteer))
            puppeteer.CheckPuppetKill(puppet);
    }
    private void CheckPuppetKill(PlayerControl puppet)
    {
        if (!puppet.IsAlive())
        {
            Puppets.Remove(puppet.PlayerId);
        }
        else if (UnityEngine.Time.time - PuppetSince.GetValueOrDefault(puppet.PlayerId) >= OptionPuppetDelay.GetFloat())
        {
            var puppetPos = puppet.transform.position;//puppetの位置
            Dictionary<PlayerControl, float> targetDistance = new();
            foreach (var pc in Main.AllAlivePlayerControls.ToArray())
            {
                if (pc.PlayerId != puppet.PlayerId && !Player.IsTeammate(pc))
                {
                    var dis = Vector2.Distance(puppetPos, pc.transform.position);
                    targetDistance.Add(pc, dis);
                }
            }
            if (targetDistance.Keys.Count <= 0) return;

            var min = targetDistance.OrderBy(c => c.Value).FirstOrDefault();//一番値が小さい
            var target = min.Key;
            // 鬼の体の差し替えの窓の間は GameManager が無い
            if (!GameManager.Instance) return;
            var KillRange = GameManager.Instance.LogicOptions.GetKillDistance();
            if (min.Value <= KillRange && puppet.CanMove && target.CanMove)
            {
                // 人形のキルも相手の守りを通す。守られても人形は 1 回で解ける (毎フレーム守りを使わせない)
                if (Kill.Attempt(puppet, target, realKiller: Player))
                    RPC.PlaySound(Player.PlayerId, Sounds.KillSound);
                Utils.MarkEveryoneDirtySettings();
                Puppets.Remove(puppet.PlayerId);
                Utils.NotifyRoles();
            }
        }
    }
    public override string GetMark(PlayerControl seer, PlayerControl seen, bool _ = false)
    {
        //seenが省略の場合seer
        seen ??= seer;

        // 自分の人形だけに付ける (パペッティアが 2 人いても、相手の人形には付けない)
        if (!Puppets.TryGetValue(seen.PlayerId, out var owner) || owner != this) return "";

        return Utils.ColorString(RoleInfo.RoleColor, "◆");
    }
    public bool OverrideKillButtonText(out string text)
    {
        text = GetString("PuppeteerOperateButtonText");
        return true;
    }
}