using System.Collections.Generic;
using System.Linq;
using System.Text;
using AmongUs.GameOptions;
using TownOfHostL.Roles.AddOns.Common;
using TownOfHostL.Roles.Core;
using UnityEngine;

namespace TownOfHostL.Roles.Neutral;

/// <summary>人に見える所にいるとベントのクールが減り、0 になると恥ずかしさで死ぬ。生き残れば勝つ</summary>
public sealed class Shyboy : PortedRole
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Shyboy),
            player => new Shyboy(player),
            CustomRoles.Shyboy,
            () => RoleTypes.Engineer,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.Hamo + 993100,
            SetupOptionItem,
            "Sy",
            "#00fa9a"
        );
    public Shyboy(PlayerControl player) : base(RoleInfo, player, () => HasTask.False) { }

    static OptionItem OptionCanSeeTeammate;
    static OptionItem OptionShyTime;
    static OptionItem OptionCalmTime;
    static OptionItem OptionBomb;
    static OptionItem OptionShowArrow;
    static OptionItem OptionArrowColor;
    static OptionItem OptionShowNearby;
    static OptionItem OptionNearbyRange;

    float shy;
    float calm;
    float range = 4f;
    bool started;
    int shownSeconds = -1;
    string shownNearby = "";
    readonly HashSet<byte> arrows = new();

    enum OptionName
    {
        StandMasterCanSeeOtherStand, ShyboyShytime, ShyboyAfterMeetingNotShytime, ShyboyBooooom,
        ShyboyShowArrow, ShyboyArrowMatchColor, ShyboyShowNearby, ShyboyShowNearbyRange,
    }
    private static void SetupOptionItem()
    {
        SoloWinOption.Create(RoleInfo, defo: 50);
        OptionCanSeeTeammate = BooleanOptionItem.Create(RoleInfo, OptionName.StandMasterCanSeeOtherStand, true, false);
        OptionShyTime = FloatOptionItem.Create(RoleInfo, OptionName.ShyboyShytime, new(0.5f, 15f, 0.5f), 5f, false).SetValueFormat(OptionFormat.Seconds);
        OptionCalmTime = FloatOptionItem.Create(RoleInfo, OptionName.ShyboyAfterMeetingNotShytime, new(0f, 30f, 1f), 10f, false).SetValueFormat(OptionFormat.Seconds);
        OptionBomb = BooleanOptionItem.Create(RoleInfo, OptionName.ShyboyBooooom, false, false);
        OptionShowArrow = BooleanOptionItem.Create(RoleInfo, OptionName.ShyboyShowArrow, true, false);
        OptionArrowColor = BooleanOptionItem.Create(RoleInfo, OptionName.ShyboyArrowMatchColor, true, false, OptionShowArrow);
        OptionShowNearby = BooleanOptionItem.Create(RoleInfo, OptionName.ShyboyShowNearby, true, false);
        OptionNearbyRange = FloatOptionItem.Create(RoleInfo, OptionName.ShyboyShowNearbyRange, new(0.5f, 15f, 0.5f), 4f, false, OptionShowNearby);
    }

    int SecondsLeft => Mathf.Max(1, Mathf.CeilToInt(OptionShyTime.GetFloat() - shy));
    public override void ApplyGameOptions(IGameOptions opt)
    {
        AURoleOptions.EngineerCooldown = SecondsLeft;
        AURoleOptions.EngineerInVentMaxTime = 0f;
    }
    public override bool CanClickUseVentButton => false;
    public override bool OnEnterVent(PlayerPhysics physics, int ventId) => false;
    public override string GetAbilityButtonText() => GetString("ShyBoyText");

    public override void OnIntroEnd()
    {
        // 見られる距離は、自分の視界の広さで決まる
        float vision = Player.Is(CustomRoles.AddLight) ? Main.DefaultImpostorVision : Main.DefaultCrewmateVision;
        if (Player.Is(CustomRoles.Sunglasses)) vision = Mathf.Max(0f, vision - Sunglasses.SubCrewmateVision);
        range = Mathf.Min(vision * 4.5f, 4f);
        calm = OptionCalmTime.GetFloat();
    }

    bool Near(PlayerControl pc, float distance, int mask)
    {
        Vector2 from = Player.transform.position, to = pc.transform.position;
        float d = Vector2.Distance(from, to);
        return pc.PlayerId != Player.PlayerId && d <= distance && !PhysicsHelpers.AnyNonTriggersBetween(from, (to - from).normalized, d, mask);
    }

    protected override void OnTick(float seconds)
    {
        if (!GameStates.IsInTask || GameStates.Intro || GameStates.CalledMeeting || GameStates.ExiledAnimate || !Player.IsAlive()) return;
        UpdateArrows();
        if (calm > 0f) calm -= seconds;
        else
        {
            if (!started)
            {
                started = true;
                Player.RpcProtectedMurderPlayer();
            }
            shy = Main.AllAlivePlayerControls.Any(pc => Near(pc, range, Constants.ShadowMask)) ? shy + seconds : Mathf.Max(0f, shy - seconds / 4f);
            if (shy >= OptionShyTime.GetFloat())
            {
                Die();
                return;
            }
        }
        // 残りの秒が変わった時だけ、本人のベントのクールを合わせ直す
        if (SecondsLeft != shownSeconds)
        {
            shownSeconds = SecondsLeft;
            Player.SyncSettings();
            Player.RpcResetAbilityCooldown();
        }
        else if (!Player.inVent) Player.RpcResetAbilityCooldown();
        var nearby = Nearby();
        if (nearby == shownNearby) return;
        shownNearby = nearby;
        Utils.NotifyRoles(SpecifySeer: Player);
    }
    void Die()
    {
        shy = 0f;
        var around = OptionBomb.GetBool() ? Main.AllAlivePlayerControls.Where(pc => Near(pc, range, Constants.ShipAndObjectsMask)).ToArray() : [];
        // 死んだ人のキルは通らないので、巻き込みは自分が死ぬ前に
        foreach (var pc in around) CustomRoleManager.OnCheckMurder(Player, pc, pc, pc, true, true, 10, CustomDeathReason.Bombed);
        MyState.DeathReason = CustomDeathReason.Suicide;
        Kill.Suicide(Player);
        ClearArrows();
    }

    void UpdateArrows()
    {
        if (!OptionShowNearby.GetBool() || !OptionShowArrow.GetBool()) return;
        foreach (var pc in Main.AllAlivePlayerControls)
            if (pc.PlayerId != Player.PlayerId && arrows.Add(pc.PlayerId)) TargetArrow.Add(Player.PlayerId, pc.PlayerId);
        foreach (var id in arrows.Where(id => !Utils.GetPlayerById(id).IsAlive()).ToArray())
        {
            TargetArrow.Remove(Player.PlayerId, id);
            arrows.Remove(id);
        }
    }
    void ClearArrows()
    {
        foreach (var id in arrows) TargetArrow.Remove(Player.PlayerId, id);
        arrows.Clear();
        shownNearby = "";
    }
    public override void OnStartMeeting()
    {
        shy = 0f;
        started = false;
        calm = OptionCalmTime.GetFloat();
        ClearArrows();
    }
    public override void AfterMeetingTasks() => calm = OptionCalmTime.GetFloat();
    public override void OnDestroy() => ClearArrows();

    /// <summary>近くにいる人 (矢印か ●)</summary>
    string Nearby()
    {
        if (!OptionShowNearby.GetBool()) return "";
        var text = new StringBuilder();
        foreach (var pc in Main.AllAlivePlayerControls)
        {
            if (!Near(pc, OptionNearbyRange.GetFloat(), Constants.ShadowMask)) continue;
            var color = OptionArrowColor.GetBool() && pc.Data.DefaultOutfit.ColorId is >= 0 and var id && id < Palette.PlayerColors.Length
                ? (Color)Palette.PlayerColors[id] : RoleInfo.RoleColor;
            text.Append(Utils.ColorString(color, OptionShowArrow.GetBool() ? TargetArrow.GetArrows(Player, pc.PlayerId) : "●"));
        }
        return text.ToString();
    }
    public override string GetSuffix(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        return isForMeeting || !Player.IsAlive() || !Is(seer) || !Is(seen) || shownNearby == "" ? "" : $"<size=80%>{shownNearby}</size>";
    }

    protected override void RoleNameAsSeer(PlayerControl seen, ref bool enabled, ref Color roleColor, ref string roleText, ref bool addon)
    {
        if (seen.PlayerId == Player.PlayerId || !seen.Is(CustomRoles.Shyboy) || !OptionCanSeeTeammate.GetBool()) return;
        enabled = true;
        addon = false;
    }
    public override void CheckWinner(GameOverReason reason)
    {
        if (Player.IsAlive() && CustomWinnerHolder.ResetAndSetAndChWinner(CustomWinner.Shyboy, Player.PlayerId))
            CustomWinnerHolder.NeutralWinnerIds.Add(Player.PlayerId);
    }
}
