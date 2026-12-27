using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using UnityEngine;

namespace TownOfHostL.Roles.Crewmate;

/// <summary>お菓子を配り、持ったまま死んだ人が落とした物を拾うと、キルした人がお菓子を持っていたか分かる</summary>
public sealed class Sweetgifter : PortedRole, IKiller
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Sweetgifter),
            player => new Sweetgifter(player),
            CustomRoles.Sweetgifter,
            () => RoleTypes.Engineer,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.Hamo + 993400,
            SetupOptionItem,
            "sgf",
            "#FF6600"
        );
    public Sweetgifter(PlayerControl player) : base(RoleInfo, player)
    {
        candies = OptionCount.GetInt();
        picksLeft = OptionPickCount.GetInt();
        giveCooldown = OptionCooldown.GetFloat();
        SetPetAction(PickUp);
        Holdings.Subscribe(CustomRoleManager.BeforeMurderOthers, NoteRoom);
        Holdings.Subscribe(CustomRoleManager.OnMurderPlayerOthers, OnMurderAnyone);
    }

    static OptionItem OptionCooldown;
    static OptionItem OptionCount;
    static OptionItem OptionPickCount;
    static OptionItem OptionKillFlash;
    static OptionItem OptionNotifyTarget;
    static OptionItem OptionNotifyKillerOnly;
    static OptionItem OptionPickSameTurn;

    sealed record Dropped(SystemTypes Room, byte Owner, bool KillerHas, int Day);

    int candies;
    int picksLeft;
    float giveCooldown;
    bool giving;
    readonly RoleView.KillerMask killerMask = new();
    readonly HashSet<byte> holders = new();
    readonly HashSet<byte> notifyNext = new();
    readonly List<Dropped> dropped = new();
    readonly List<Dropped> picked = new();

    enum OptionName
    {
        SweetgifterGiveCount, SweetgifterKaisyuCount, SweetgifterKillFlash, SweetgifterNotifyTaisyo, SweetgifterNotifyKiller, SweetgifterCanKaisyu
    }
    private static void SetupOptionItem()
    {
        OptionCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.Cooldown, OptionBaseCoolTime, 15f, false).SetValueFormat(OptionFormat.Seconds);
        OptionCount = IntegerOptionItem.Create(RoleInfo, OptionName.SweetgifterGiveCount, new(0, 14, 1), 2, false).SetValueFormat(OptionFormat.Players);
        OptionPickCount = IntegerOptionItem.Create(RoleInfo, OptionName.SweetgifterKaisyuCount, new(0, 14, 1), 3, false).SetValueFormat(OptionFormat.Times);
        OptionKillFlash = BooleanOptionItem.Create(RoleInfo, OptionName.SweetgifterKillFlash, true, false);
        OptionNotifyTarget = BooleanOptionItem.Create(RoleInfo, OptionName.SweetgifterNotifyTaisyo, true, false);
        OptionNotifyKillerOnly = BooleanOptionItem.Create(RoleInfo, OptionName.SweetgifterNotifyKiller, true, false, OptionNotifyTarget);
        OptionPickSameTurn = BooleanOptionItem.Create(RoleInfo, OptionName.SweetgifterCanKaisyu, true, false);
    }

    // ---- 配るモードの切り替え (ベントで) ----
    public bool IsKiller => false;
    public bool CanUseSabotageButton() => false;
    public bool CanUseImpostorVentButton() => true;
    public bool CanUseKillButton() => giving && candies > 0;
    public float CalculateKillCooldown() => OptionCooldown.GetFloat();
    public override RoleTypes? CurrentSelfRole => giving ? RoleTypes.Impostor : RoleTypes.Engineer;
    public override RoleTypes? AfterMeetingRole => CurrentSelfRole;
    public override bool CanClickUseVentButton => giving || candies > 0;
    public override bool CanVentMoving(PlayerPhysics physics, int ventId) => false;
    public override bool CanTask() => !giving && base.CanTask();
    public override void ApplyGameOptions(IGameOptions opt)
    {
        opt.SetVision(false);
        AURoleOptions.EngineerCooldown = 0.1f;
        AURoleOptions.EngineerInVentMaxTime = 1f;
    }
    public override bool OnEnterVent(PlayerPhysics physics, int ventId)
    {
        if (!AmongUsClient.Instance.AmHost || (!giving && candies <= 0) || !killerMask.TryToggle()) return false;
        // ベントから追い出す電文が先に届いてから役職を替える
        After(() => Switch(!giving), 0.7f, "Sweetgifter.Switch", LateTaskUntil.Death | LateTaskUntil.Meeting);
        return false;
    }
    void Switch(bool toGiving)
    {
        giving = toGiving;
        if (!Player.IsAlive()) return;
        if (toGiving) killerMask.Hide(Player, includeHost: true);
        RoleView.SendIfChanged(Player, Player, toGiving ? RoleTypes.Impostor : RoleTypes.Engineer);
        if (!toGiving) killerMask.Restore(Player);
        Player.ResetKillCooldown();
        Player.MarkDirtySettings();
        if (toGiving) After(() => { if (giving) Player.SetKillCooldown(Mathf.Max(giveCooldown, 0.1f), ForceProtect: true); }, 0.15f, "Sweetgifter.Cooldown", LateTaskUntil.Death);
        Utils.NotifyRoles(SpecifySeer: Player);
    }
    public override void OnFixedUpdate(PlayerControl player)
    {
        if (AmongUsClient.Instance.AmHost && GameStates.IsInTask && !GameStates.IsMeeting && giveCooldown > 0f) giveCooldown -= Time.fixedDeltaTime;
    }

    // ---- 配る ----
    public void OnCheckMurderAsKiller(MurderInfo info)
    {
        if (!Is(info.AttemptKiller) || info.IsSuicide) return;
        info.DoKill = false;
        var target = info.AttemptTarget;
        if (!giving || candies <= 0 || !holders.Add(target.PlayerId)) return;
        candies--;
        giveCooldown = OptionCooldown.GetFloat();
        if (OptionNotifyTarget.GetBool() && (!OptionNotifyKillerOnly.GetBool() || IsKillerRole(target))) notifyNext.Add(target.PlayerId);
        if (candies <= 0) After(() => Switch(false), 0.3f, "Sweetgifter.Empty", LateTaskUntil.Death | LateTaskUntil.Meeting);
        else Player.SetKillCooldown(giveCooldown, ForceProtect: true);
        Utils.NotifyRoles(SpecifySeer: Player);
    }
    static bool IsKillerRole(PlayerControl pc) => pc.Is(CustomRoleTypes.Impostor) || pc.IsNeutralKiller();

    // ---- 落とす・拾う ----
    // 死んだ後は部屋を調べられないので、キルの直前の部屋を控える
    static readonly Dictionary<byte, SystemTypes> deathRooms = new();
    [Attributes.GameModuleInitializer]
    public static void Init() => deathRooms.Clear();
    static void NoteRoom(PlayerControl target)
    {
        if (target.GetPlainShipRoom() is { } room) deathRooms[target.PlayerId] = room.RoomId;
        else deathRooms.Remove(target.PlayerId);
    }
    static void OnMurderAnyone(MurderInfo info)
    {
        var (killer, target) = info.AttemptTuple;
        if (target == null || !deathRooms.Remove(target.PlayerId, out var room)) return;
        foreach (var pc in Main.AllPlayerControls)
        {
            if (pc.GetRoleClass() is not Sweetgifter gifter || !gifter.holders.Remove(target.PlayerId)) continue;
            gifter.dropped.Add(new(room, target.PlayerId, killer != null && gifter.holders.Contains(killer.PlayerId), MeetingStates.Day));
            if (OptionKillFlash.GetBool() && pc.IsAlive()) pc.KillFlash();
        }
    }
    void PickUp()
    {
        if (!AmongUsClient.Instance.AmHost || !Player.IsAlive() || picksLeft <= 0 || Player.GetPlainShipRoom() is not { } room) return;
        var here = dropped.Where(d => d.Room == room.RoomId && (OptionPickSameTurn.GetBool() || d.Day != MeetingStates.Day)).Take(picksLeft).ToArray();
        if (here.Length == 0) return;
        foreach (var candy in here)
        {
            dropped.Remove(candy);
            picked.Add(candy);
            picksLeft--;
            candies++;
        }
        Player.RpcProtectedMurderPlayer();
        Utils.NotifyRoles(SpecifySeer: Player);
    }

    public override void OnStartMeeting()
    {
        if (!AmongUsClient.Instance.AmHost) return;
        giving = false;
        killerMask.Clear();
        // 落とした物は、次のターンの終わりまで残る
        dropped.RemoveAll(d => d.Day < MeetingStates.Day);
        picksLeft = OptionPickCount.GetInt();
        var results = picked.Select(d => string.Format(GetString(d.KillerHas ? "SweetgifterNotifyKillOkasi" : "SweetgifterNotifyKillNotOkasi"),
            d.Owner.ColoredName(), DestroyableSingleton<TranslationController>.Instance.GetString(d.Room))).ToArray();
        var gifts = notifyNext.ToArray();
        picked.Clear();
        notifyNext.Clear();
        After(() =>
        {
            foreach (var text in results) Utils.SendMessage(text, Player.PlayerId, GetString("SweetgifterNotifyTitle"));
            foreach (var id in gifts) Utils.SendMessage(GetString("SweetgifterNotifytxt"), id, GetString("SweetgifterNotifyTitle"));
        }, 3f, "Sweetgifter.Notify");
    }
    public override void AfterMeetingTasks() => giveCooldown = OptionCooldown.GetFloat();

    public override int? UsesRemaining => candies;
    public override string GetMark(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        return Is(seer) && holders.Contains(seen.PlayerId) ? Utils.ColorString(RoleInfo.RoleColor, "★") : "";
    }
    public override string GetProgressText(bool comms = false) => Utils.ColorString(candies > 0 ? Color.yellow : Color.gray, $"({candies})({picksLeft})");
    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (isForMeeting || !Is(seer) || !Is(seen) || !Player.IsAlive()) return "";
        var text = Utils.ColorString(RoleInfo.RoleColor, GetString(giving ? "SweetgifterGiving" : "SweetgifterTasking"));
        return isForHud ? text : $"<size=60%>{text}</size>";
    }
    public bool OverrideKillButtonText(out string text)
    {
        text = GetString("SweetgifterKillButton");
        return true;
    }
}
