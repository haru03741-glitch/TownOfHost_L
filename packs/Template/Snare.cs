using AmongUs.GameOptions;
using TownOfHostL;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;

namespace MyPack;

// 役職 1 つ = クラス 1 つ。クラスの名前がそのまま役職の ID になるので、公開した後は変えない
public sealed class Snare : RoleBase
{
    public static readonly SimpleRoleInfo RoleInfo = SimpleRoleInfo.Create(
        typeof(Snare),
        player => new Snare(player),
        Packs.RoleOf(typeof(Snare)),    // 役職の番号 (bot が配る)
        () => RoleTypes.Crewmate,
        CustomRoleTypes.Crewmate,
        Packs.ConfigId(typeof(Snare)),
        SetupOptionItem,
        "足止め役",                      // チャットの命令で使う名前
        "#7fb6a6");

    private static OptionItem OptionTime;
    private enum OptionName { SnareTime }

    public Snare(PlayerControl player) : base(RoleInfo, player) { }

    private static void SetupOptionItem()
    {
        OptionTime = FloatOptionItem.Create(RoleInfo, OptionName.SnareTime, new(1f, 30f, 1f), 5f, false).SetValueFormat(OptionFormat.Seconds);
    }

    // キルされた時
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
