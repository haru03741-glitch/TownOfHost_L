using AmongUs.GameOptions;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Roles.Impostor;

// TownOfHost-Shell (sijimi2222/TownOfHost-Shell@5fed59da・GPL-3.0) のブッチャーを元に書き直した。
// ブッチャー: キルクールが短いが、キルのたびに決めた時間だけ動けない。トラッパーを殺した時は、罠と拘束の長い方だけ動けない。
public sealed class Butcher : RoleBase, IImpostor
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Butcher),
            player => new Butcher(player),
            CustomRoles.Butcher,
            () => RoleTypes.Impostor,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.ImpL + 800,
            SetupOptionItem,
            "but",
            "#ff1919"
        );

    public Butcher(PlayerControl player)
    : base(RoleInfo, player)
    {
        killCooldown = OptionKillCooldown.GetFloat();
        bindTime = OptionBindTime.GetFloat();
    }

    private static OptionItem OptionKillCooldown;
    private static OptionItem OptionBindTime;
    private enum OptionName
    {
        ButcherBindTime,
    }

    private static float killCooldown;
    private static float bindTime;
    private int bindSerial;

    private static void SetupOptionItem()
    {
        OptionKillCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, new(0.5f, 180f, 0.5f), 20f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionBindTime = FloatOptionItem.Create(RoleInfo, OptionName.ButcherBindTime, new(0.5f, 30f, 0.5f), 5f, false)
            .SetValueFormat(OptionFormat.Seconds);
    }

    public float CalculateKillCooldown() => killCooldown;

    public void OnMurderPlayerAsKiller(MurderInfo info)
    {
        if (info.IsSuicide || info.IsMeeting) return;
        // トラッパーの罠は別の足止めとして掛かるので、長い方が残る
        var key = $"Butcher{Player.PlayerId}";
        var serial = ++bindSerial;
        Holdings.Freeze(Player.PlayerId, key);
        Player.MarkDirtySettings();
        _ = After(() =>
        {
            if (serial != bindSerial) return;
            Holdings.RemoveSpeed(Player.PlayerId, key);
            Player.MarkDirtySettings();
        }, bindTime, "Butcher Bind");
    }

    public override void OnStartMeeting()
    {
        bindSerial++;
        Holdings.RemoveSpeed(Player.PlayerId, $"Butcher{Player.PlayerId}");
    }
}
