using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using TownOfHostL.Modules;
using TownOfHostL.Modules.Net;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Roles.Neutral;

/// <summary>キルボタンで人の色を抜く。次の会議から白い姿・× の名前になる。全員の色を抜くと勝つ</summary>
public sealed class Decolor : PortedRole, IKiller, IUsePhantomButton
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Decolor),
            player => new Decolor(player),
            CustomRoles.Decolor,
            () => RoleTypes.Phantom,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.Hamo + 994400,
            SetupOptionItem,
            "DC",
            "#C9CDD2",
            true,
            introSound: () => GetIntroSound(RoleTypes.Shapeshifter)
        );
    public Decolor(PlayerControl player) : base(RoleInfo, player, () => HasTask.False)
        => Holdings.Subscribe(CustomRoleManager.MarkOthers, GetMarkOthers);

    static OptionItem OptionCooldown;
    static OptionItem OptionSelfCooldown;
    static OptionItem OptionCanVent;
    static OptionItem OptionInstantWin;
    const byte White = 7;

    /// <summary>色を抜いた人 (姿が変わるのは次の会議から) と、もう白くなった人</summary>
    readonly HashSet<byte> waiting = new();
    readonly HashSet<byte> faded = new();
    readonly List<byte> announce = new();
    bool usedSelf;

    enum OptionName { DecolorSelfCool, DecolorSokujiWin }
    private static void SetupOptionItem()
    {
        SoloWinOption.Create(RoleInfo, defo: 1);
        OverrideKilldistance.Create(RoleInfo);
        OptionCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.Cooldown, OptionBaseCoolTime, 15f, false).SetValueFormat(OptionFormat.Seconds);
        OptionSelfCooldown = FloatOptionItem.Create(RoleInfo, OptionName.DecolorSelfCool, OptionBaseCoolTime, 15f, false).SetValueFormat(OptionFormat.Seconds);
        OptionCanVent = BooleanOptionItem.Create(RoleInfo, GeneralOption.CanVent, true, false);
        OptionInstantWin = BooleanOptionItem.Create(RoleInfo, OptionName.DecolorSokujiWin, false, false);
    }

    // ディカラーが何人いても、抜かれた色は 1 つとして扱う
    static IEnumerable<Decolor> All => CustomRoleManager.AllActiveRoles.Values.OfType<Decolor>();
    static bool IsFaded(byte id) => All.Any(d => d.faded.Contains(id));
    static bool IsTouched(byte id) => All.Any(d => d.faded.Contains(id) || d.waiting.Contains(id));

    public bool IsKiller => false;
    public bool CanUseKillButton() => Player.IsAlive();
    public bool CanUseImpostorVentButton() => OptionCanVent.GetBool();
    public bool CanUseSabotageButton() => false;
    public float CalculateKillCooldown() => OptionCooldown.GetFloat();
    public bool IsPhantomRole => !usedSelf;
    public override bool CanUseAbilityButton() => !usedSelf;
    public override void ApplyGameOptions(IGameOptions opt)
    {
        AURoleOptions.PhantomCooldown = usedSelf ? 255f : OptionSelfCooldown.GetFloat();
        opt.SetVision(false);
    }

    public void OnClick(ref bool AdjustKillCooldown, ref bool? ResetCooldown)
    {
        AdjustKillCooldown = true;
        ResetCooldown = true;
        if (usedSelf || !AmongUsClient.Instance.AmHost) return;
        usedSelf = true;
        if (!IsTouched(Player.PlayerId)) waiting.Add(Player.PlayerId);
        Player.MarkDirtySettings();
        AfterFade();
    }
    public void OnCheckMurderAsKiller(MurderInfo info)
    {
        if (!Is(info.AttemptKiller) || info.IsSuicide) return;
        info.DoKill = false;
        var target = info.AttemptTarget;
        if (IsTouched(target.PlayerId)) return;
        waiting.Add(target.PlayerId);
        Player.SetKillCooldown(OptionCooldown.GetFloat(), ForceProtect: true);
        AfterFade();
    }
    void AfterFade()
    {
        Utils.NotifyRoles(SpecifySeer: Player);
        if (OptionInstantWin.GetBool()) TryWin(IsTouched);
    }
    void TryWin(System.Func<byte, bool> done)
    {
        if (!AmongUsClient.Instance.AmHost || !Player.IsAlive() || !Main.AllAlivePlayerControls.All(pc => done(pc.PlayerId))) return;
        if (!CustomWinnerHolder.ResetAndSetAndChWinner(CustomWinner.Decolor, byte.MaxValue, false)) return;
        CustomWinnerHolder.WinnerRoles.Add(CustomRoles.Decolor);
        CustomWinnerHolder.NeutralWinnerIds.Add(Player.PlayerId);
    }

    // ---- 姿 ----
    static void Whiten(PlayerControl pc)
    {
        if (pc != null && pc.IsAlive()) OutfitSync.Apply(pc, new NetworkedPlayerInfo.PlayerOutfit().Set("", White, "", "", "", ""));
    }
    public override void OnReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target)
    {
        if (!AmongUsClient.Instance.AmHost || !Player.IsAlive()) return;
        foreach (var id in waiting)
        {
            if (!faded.Add(id) || Utils.GetPlayerById(id) is not { } pc || !pc.IsAlive()) continue;
            announce.Add(id);
            Whiten(pc);
        }
        waiting.Clear();
    }
    public override string MeetingAddMessage()
    {
        if (announce.Count == 0) return "";
        var names = string.Join(GetString("DecolorNameSeparator"), announce.Select(id => id.ColoredName()));
        announce.Clear();
        return $"<size=80%>{string.Format(GetString("DecolorMettingText"), names)}</size>";
    }
    protected override void OnTick(float seconds)
    {
        if (!GameStates.IsInTask) return;
        if (!Player.IsAlive())
        {
            Restore();
            return;
        }
        if (Camouflage.IsCamouflage) return;
        // 通信妨害が直った時などに元の姿へ戻されるので、白くし直す
        foreach (var id in faded)
            if (Utils.GetPlayerById(id) is { } pc && pc.IsAlive() && pc.Data.DefaultOutfit.ColorId != White) Whiten(pc);
    }
    void Restore()
    {
        if (faded.Count == 0 && waiting.Count == 0) return;
        var mine = faded.ToArray();
        faded.Clear();
        waiting.Clear();
        foreach (var id in mine)
            if (!IsFaded(id) && Utils.GetPlayerById(id) is { } pc && pc.IsAlive() && !Camouflage.IsCamouflage && Camouflage.PlayerSkins.TryGetValue(id, out var skin))
                OutfitSync.Apply(pc, skin);
        Utils.NotifyRoles(ForceLoop: true);
    }
    public override void OnDestroy()
    {
        if (AmongUsClient.Instance.AmHost && GameStates.IsInGame) Restore();
    }
    public override void AfterMeetingTasks() => TryWin(IsFaded);

    // ---- 名前と印 ----
    public override bool GetTemporaryName(ref string name, ref bool noMarker, bool isForMeeting, PlayerControl seer, PlayerControl seen = null)
    {
        seen ??= seer;
        if (isForMeeting || seer.PlayerId == seen.PlayerId || !seen.IsAlive() || !faded.Contains(seen.PlayerId)) return false;
        name = Utils.ColorString(RoleInfo.RoleColor, "×");
        return true;
    }
    static string GetMarkOthers(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
        => isForMeeting && IsFaded((seen ?? seer).PlayerId) ? Utils.ColorString(RoleInfo.RoleColor, "×") : "";
    public override string GetMark(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        return Is(seer) && waiting.Contains(seen.PlayerId) ? Utils.ColorString(RoleInfo.RoleColor, "★") : "";
    }
    public override string GetProgressText(bool comms = false)
        => Utils.ColorString(RoleInfo.RoleColor, $"({Main.AllAlivePlayerControls.Count(pc => IsTouched(pc.PlayerId))}/{Main.AllAlivePlayerControls.Count()})");
    public bool OverrideKillButtonText(out string text)
    {
        text = GetString("DecolorText");
        return true;
    }
    public override string GetAbilityButtonText() => GetString("DecolorSelfText");
}
