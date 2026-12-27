using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using UnityEngine;

using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;

namespace TownOfHostL.Roles.Crewmate;

/// <summary>ペットで動けなくなる代わりに、今いる部屋のキルとベントを見張る</summary>
public sealed class Jizo : PortedRole
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Jizo),
            player => new Jizo(player),
            CustomRoles.Jizo,
            () => RoleTypes.Engineer,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.Hamo + 38800,
            SetupOptionItem,
            "jz",
            "#a9a9a9",
            assignInfo: new RoleAssignInfo(CustomRoles.Jizo, CustomRoleTypes.Crewmate)
            {
                AssignCountRule = new(1, 1, 1)
            }
        );
    public Jizo(PlayerControl player)
        : base(RoleInfo, player)
    {
        Holdings.Subscribe(CustomRoleManager.OnMurderPlayerOthers, OnMurderPlayerOthers);
        Holdings.Subscribe(CustomRoleManager.OnEnterVentOthers, OnEnterVentOthers);
    }
    static OptionItem OptionCooldown;
    static OptionItem OptionUseCount;
    static OptionItem OptionDuration;
    static OptionItem OptionKill;
    static OptionItem OptionVent;
    static OptionItem OptionNotifyName;

    SystemTypes? watching;
    Vector2 pos;
    float cooldownLeft;
    int useCount;
    readonly HashSet<(byte Culprit, SystemTypes Room)> kills = new();
    readonly HashSet<(byte Culprit, SystemTypes Room)> bombs = new();
    readonly HashSet<(byte Culprit, SystemTypes Room)> vents = new();

    enum OptionName
    {
        JizoDuration,
        JizoDetectionKill,
        JizoDetectionVent,
        JizoNotifyName
    }
    static void SetupOptionItem()
    {
        OptionCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.Cooldown, OptionBaseCoolTime, 30, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionDuration = FloatOptionItem.Create(RoleInfo, OptionName.JizoDuration, new(1f, 30f, 1f), 5f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionUseCount = IntegerOptionItem.Create(RoleInfo, GeneralOption.OptionCount, new(1, 10, 1), 1, false)
            .SetValueFormat(OptionFormat.Times);
        OptionKill = BooleanOptionItem.Create(RoleInfo, OptionName.JizoDetectionKill, true, false);
        OptionVent = BooleanOptionItem.Create(RoleInfo, OptionName.JizoDetectionVent, true, false);
        OptionNotifyName = BooleanOptionItem.Create(RoleInfo, OptionName.JizoNotifyName, true, false);
    }
    public override void Add()
    {
        useCount = OptionUseCount.GetInt();
        cooldownLeft = OptionCooldown.GetFloat();
        SetPetAction(StartWatching);
    }
    public override void OnSpawn(bool initialState = false)
    {
        cooldownLeft = OptionCooldown.GetFloat();
        Player.RpcResetAbilityCooldown(sync: true);
    }
    public override void ApplyGameOptions(IGameOptions opt)
    {
        AURoleOptions.EngineerCooldown = Mathf.Max(0.1f, cooldownLeft);
        AURoleOptions.EngineerInVentMaxTime = 0f;
    }
    public override bool CanClickUseVentButton => false;
    public override bool OnEnterVent(PlayerPhysics physics, int ventId) => false;

    public override void OnFixedUpdate(PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost || !GameStates.IsInTask || !Player.IsAlive()) return;
        if (watching != null && Vector2.Distance(Player.transform.position, pos) > 0.1f) Player.RpcSnapTo(pos);
        if (cooldownLeft > 0f) cooldownLeft = Mathf.Max(0f, cooldownLeft - Time.fixedDeltaTime);
    }
    void StartWatching()
    {
        if (!AmongUsClient.Instance.AmHost || !Player.IsAlive() || watching != null || useCount <= 0 || cooldownLeft > 0f) return;
        var room = Player.GetPlainShipRoom();
        if (room == null) return;

        watching = room.RoomId;
        pos = Player.transform.position;
        useCount--;
        cooldownLeft = OptionDuration.GetFloat();
        Player.RpcResetAbilityCooldown(sync: true);
        Utils.NotifyRoles(SpecifySeer: Player);
        After(() =>
        {
            if (watching == null) return;
            watching = null;
            cooldownLeft = OptionCooldown.GetFloat();
            Player.RpcResetAbilityCooldown(sync: true);
            Utils.NotifyRoles(SpecifySeer: Player);
        }, OptionDuration.GetFloat(), "Jizo.Watch");
    }

    bool Watches(PlayerControl culprit)
        => watching != null && Player.IsAlive() && culprit != null && culprit.PlayerId != Player.PlayerId && culprit.GetPlainShipRoom()?.RoomId == watching;
    static IEnumerable<Jizo> Watching(PlayerControl culprit)
        => Main.AllPlayerControls.Select(pc => pc.GetRoleClass()).OfType<Jizo>().Where(jizo => jizo.Watches(culprit));

    void OnMurderPlayerOthers(MurderInfo info)
    {
        if (OptionKill.GetBool() && info.AttemptKiller != info.AttemptTarget && Watches(info.AttemptKiller)) kills.Add((info.AttemptKiller.PlayerId, watching.Value));
    }
    /// <summary>後で死ぬ噛みつきなど、その場では死なないキル</summary>
    public static void NoteKill(PlayerControl killer)
    {
        if (!OptionKill.GetBool()) return;
        foreach (var jizo in Watching(killer)) jizo.kills.Add((killer.PlayerId, jizo.watching.Value));
    }
    /// <summary>爆弾を付けた所。会議までに爆発した時だけキルとして知らせる</summary>
    public static void NoteBomb(PlayerControl bomber)
    {
        if (!OptionKill.GetBool()) return;
        foreach (var jizo in Watching(bomber)) jizo.bombs.Add((bomber.PlayerId, jizo.watching.Value));
    }
    public static void NoteExplosion(PlayerControl bomber)
    {
        foreach (var jizo in Main.AllPlayerControls.Select(pc => pc.GetRoleClass()).OfType<Jizo>())
            foreach (var bomb in jizo.bombs.Where(b => b.Culprit == bomber.PlayerId).ToArray())
            {
                jizo.bombs.Remove(bomb);
                jizo.kills.Add(bomb);
            }
    }
    bool OnEnterVentOthers(PlayerPhysics physics, int ventId)
    {
        if (OptionVent.GetBool() && Watches(physics.myPlayer)) vents.Add((physics.myPlayer.PlayerId, watching.Value));
        return true;
    }

    public override void OnReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target)
    {
        if (Player.IsAlive())
        {
            Report(kills, "JizoKillText", "JizoKillerText");
            Report(vents, "JizoVentText", "JizoVenterText");
        }
        watching = null;
        kills.Clear();
        bombs.Clear();
        vents.Clear();
    }
    void Report(HashSet<(byte Culprit, SystemTypes Room)> found, string toMe, string toCulprit)
    {
        foreach (var room in found.Select(f => f.Room).Distinct())
            Utils.SendMessage(string.Format(GetString(toMe), GetString($"{room}")), Player.PlayerId);
        foreach (var culprit in found.Select(f => f.Culprit).Distinct())
            Utils.SendMessage(OptionNotifyName.GetBool() ? string.Format(GetString(toCulprit + "2"), Player.ColoredName()) : GetString(toCulprit), culprit);
    }
    public override void AfterMeetingTasks()
    {
        cooldownLeft = OptionCooldown.GetFloat();
        Player.RpcResetAbilityCooldown(sync: true);
    }
    public override string GetProgressText(bool comms = false) => Utils.ColorString(useCount > 0 ? Color.green : Color.gray, $"({useCount})");
    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (watching == null || isForMeeting || !Is(seer) || !Is(seen)) return "";
        var text = string.Format(GetString("JizoWatching"), GetString($"{watching.Value}"));
        return isForHud ? text : $"<size=60%>{text}</size>";
    }
}
