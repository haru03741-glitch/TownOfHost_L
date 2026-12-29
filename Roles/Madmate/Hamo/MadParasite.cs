using AmongUs.GameOptions;

using TownOfHostL.Roles.Core;

namespace TownOfHostL.Roles.Madmate;

public sealed class MadParasite : PortedRole
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(MadParasite),
            player => new MadParasite(player),
            CustomRoles.MadParasite,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Madmate,
            (int)Options.offsetId.Hamo + 96700,
            SetupOptionItem,
            "Mps",
            "#7A9E2E"
        );

    public MadParasite(PlayerControl player) : base(RoleInfo, player)
    {
        includeImpostor = OptionIncludeImpostor.GetBool();
        canSeeImpostor = OptionCanSeeImpostor.GetBool();
        seenByImpostor = OptionSeenByImpostor.GetBool();
        transformedSeenByImpostor = OptionTransformedSeenByImpostor.GetBool();

        canInfect = !alreadyTransformed.Contains(player.PlayerId);
    }

    [Attributes.GameModuleInitializer]
    public static void ResetTransformHistory()
    {
        alreadyTransformed.Clear();
    }

    static OptionItem OptionIncludeImpostor;
    static OptionItem OptionCanSeeImpostor;
    static OptionItem OptionSeenByImpostor;
    static OptionItem OptionTransformedSeenByImpostor;

    enum OptionName
    {
        MadParasiteIncludeImpostor,
        MadParasiteCanSeeImpostor,
        MadParasiteSeenByImpostor,
        MadParasiteTransformedSeenByImpostor,
    }

    static void SetupOptionItem()
    {
        var parent = TownOfHostL.Roles.Impostor.Infect.RoleInfo.RoleOption;

        OptionIncludeImpostor = BooleanOptionItem.Create(RoleInfo, OptionName.MadParasiteIncludeImpostor, true, false, parent);
        OptionCanSeeImpostor = BooleanOptionItem.Create(RoleInfo, OptionName.MadParasiteCanSeeImpostor, true, false, parent);
        OptionSeenByImpostor = BooleanOptionItem.Create(RoleInfo, OptionName.MadParasiteSeenByImpostor, false, false, parent);
        OptionTransformedSeenByImpostor = BooleanOptionItem.Create(RoleInfo, OptionName.MadParasiteTransformedSeenByImpostor, false, false, parent);
    }

    private readonly bool includeImpostor;
    private readonly bool canSeeImpostor;
    private readonly bool seenByImpostor;
    private readonly bool transformedSeenByImpostor;

    private bool canInfect;

    private static readonly System.Collections.Generic.HashSet<byte> alreadyTransformed = new();

    private bool transformProcessed;

    public override void OnMurderPlayerAsTarget(MurderInfo info)
    {
        var (killer, target) = info.AttemptTuple;

        Logger.Info($"MadParasite.OnMurderPlayerAsTarget呼び出し " +
            $"target={target?.name} self={Player.name} killer={killer?.name} " +
            $"canInfect={canInfect} includeImpostor={includeImpostor}", "MadParasite");

        if (!Is(target)) return;

        TryTransform(killer);
    }

    public override void OnFixedUpdate(PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost || transformProcessed || Player.IsAlive()) return;

        var killerId = MyState.GetRealKiller();
        if (killerId == byte.MaxValue) return;

        var killer = Utils.GetPlayerById(killerId);
        if (killer == null) return;

        Logger.Info($"MadParasite: OnFixedUpdate経由でキラー({killer.name})を検知しました(保険処理)", "MadParasite");
        TryTransform(killer);
    }

    private void TryTransform(PlayerControl killer)
    {
        if (transformProcessed || !canInfect) return;
        if (killer == null || killer.PlayerId == Player.PlayerId) return;

        if (!includeImpostor && killer.GetCustomRole().IsImpostor())
        {
            Logger.Info($"MadParasite: includeImpostorがOFFのためインポスター({killer.name})への変化をスキップしました", "MadParasite");
            transformProcessed = true;
            return;
        }
        // 最後の1人のインポスターは変化させない(インポスターが0人になってその場で試合が終わり、MOD なしの参加者が暗転していた)
        if (killer.GetCustomRole().IsImpostor()
            && System.Linq.Enumerable.Count(Main.AllAlivePlayerControls, pc => pc != killer && pc.GetCustomRole().IsImpostor()) == 0)
        {
            Logger.Info($"MadParasite: 最後のインポスター({killer.name})なので変化をスキップしました", "MadParasite");
            transformProcessed = true;
            return;
        }

        transformProcessed = true;
        alreadyTransformed.Add(killer.PlayerId);
        killer.RpcChangeRole(CustomRoles.MadParasite);

        Logger.Info($"MadParasite: {killer.name}をマッドパラサイトに変化させました " +
            $"変化後の役職={killer.GetCustomRole().Key()}", "MadParasite");

        Utils.SendMessage(GetString("MadParasite.Infected"), killer.PlayerId);

        Utils.AddGameLog("MadParasite",
            string.Format(GetString("MadParasite.LogChanged"), killer.ColoredName(), Player.ColoredName()));
    }

    public override string GetMark(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;

        if (Is(seer) && canSeeImpostor)
        {
            var seenRole = seen.GetCustomRole();
            if (seenRole.GetCustomRoleTypes() is CustomRoleTypes.Impostor)
                return $"<{RoleInfo.RoleColorCode}>★</color>";
        }

        if (Is(seen) && seer.GetCustomRole().GetCustomRoleTypes() is CustomRoleTypes.Impostor)
        {
            var visible = canInfect ? seenByImpostor : transformedSeenByImpostor;
            if (visible)
                return $"<{RoleInfo.RoleColorCode}>★</color>";
        }

        return "";
    }

}
