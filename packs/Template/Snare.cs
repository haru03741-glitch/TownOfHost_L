using AmongUs.GameOptions;
using TownOfHostL;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;

namespace MyPack;

public sealed class Snare : RoleBase
{
    public static readonly SimpleRoleInfo RoleInfo = SimpleRoleInfo.Create(
        typeof(Snare),
        player => new Snare(player),
        Packs.RoleOf(typeof(Snare)),
        () => RoleTypes.Crewmate,
        CustomRoleTypes.Crewmate,
        Packs.ConfigId(typeof(Snare)),
        SetupOptionItem,
        "足止め役",
        "#7fb6a6");

    private static OptionItem OptionTime;
    private enum OptionName { SnareTime }

    public Snare(PlayerControl player) : base(RoleInfo, player) { }

    private static void SetupOptionItem()
    {
        OptionTime = FloatOptionItem.Create(RoleInfo, OptionName.SnareTime, new(1f, 30f, 1f), 5f, false).SetValueFormat(OptionFormat.Seconds);
    }

    public override void OnMurderPlayerAsTarget(MurderInfo info)
    {
        if (info.IsSuicide || info.IsMeeting) return;
        var killer = info.AttemptKiller;
        var key = "Snare" + Player.PlayerId;
        PlayerSpeed.Freeze(killer.PlayerId, key);
        killer.MarkDirtySettings();
        _ = new LateTask(() =>
        {
            PlayerSpeed.Remove(killer.PlayerId, key);
            killer.MarkDirtySettings();
        }, OptionTime.GetFloat(), "Snare");
    }
}
