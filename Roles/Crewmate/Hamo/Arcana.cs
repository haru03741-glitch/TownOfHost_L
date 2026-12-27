using AmongUs.GameOptions;

using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;

namespace TownOfHostL.Roles.Crewmate;

// ===== アルカナ (Arcana) =====
// イントロ：この秘密は、私だけのもの
// 陣営：クルーメイト / 置き換え：クルーメイト / カウント：クルーメイト
//
// タスクが完了すると生存クルーメイトの数を常に知れる(アナライザーと同じ判定)。
// 役職・属性が変更されない。変更されようとした時、設定により反射して殺害する。
// 何らかの手段で正体が知られる時、必ず「クルーメイト」として伝わる。
public sealed class Arcana : PortedRole
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Arcana),
            player => new Arcana(player),
            CustomRoles.Arcana,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.Hamo + 39300,
            SetupOptionItem,
            "arc",
            "#FF33D4",
            introSound: () => GetIntroSound(RoleTypes.Crewmate),
            countType: CountTypes.Crew
        );

    public Arcana(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
    }

    static OptionItem OptionReflectRoleChange;
    static OptionItem OptionReflectAttributeGrant;
    static OptionItem OptionKnowSelf;
    private static Options.OverrideTasksData Tasks;

    enum OptionName
    {
        ArcanaReflectRoleChange,
        ArcanaReflectAttributeGrant,
        ArcanaKnowSelf,
    }

    static void SetupOptionItem()
    {
        OptionReflectRoleChange = BooleanOptionItem.Create(RoleInfo, OptionName.ArcanaReflectRoleChange, true, false);
        OptionReflectAttributeGrant = BooleanOptionItem.Create(RoleInfo, OptionName.ArcanaReflectAttributeGrant, false, false);
        // タスク置き換え(レジェンドスターと同じ0/99/1形式: オン/オフ, 通常, ロング, ショート)
        Tasks = Options.OverrideTasksData.Create(RoleInfo, RoleInfo.RoleName, tasks: (false, 4, 3, 4));
        // ONにすると、自分の役職をクルーメイトではなくアルカナと分かる
        OptionKnowSelf = BooleanOptionItem.Create(RoleInfo, OptionName.ArcanaKnowSelf, false, false);
    }

    /// <summary>役職が変更されようとした時、反射して殺害する設定かどうか</summary>
    public static bool ReflectRoleChangeEnabled => OptionReflectRoleChange.GetBool();
    /// <summary>属性が付与されようとした時、反射して殺害する設定かどうか</summary>
    public static bool ReflectAttributeGrantEnabled => OptionReflectAttributeGrant.GetBool();

    // アナライザーと同じ判定(クルーメイト or マッドメイトを「クルーメイト」としてカウント)で
    // 生存クルーメイト数を数える。
    public static int CountAliveCrewmates()
    {
        var count = 0;
        foreach (var pc in Main.AllAlivePlayerControls)
        {
            var role = pc.GetTellResults(null);
            if (role.IsCrewmate() || role.IsMadmate()) count++;
        }
        return count;
    }

    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (!Is(seen) || !Player.IsAlive()) return "";
        if (MyTaskState.HasCompletedEnoughCountOfTasks(1) is false) return "";

        var count = CountAliveCrewmates();
        var mes = $"<color={RoleInfo.RoleColorCode}>{string.Format(GetString("Arcana.AliveCrewmateCount"), count)}</color>";
        return isForHud ? mes : $"<size=40%>{mes}</size>";
    }

    // 何らかの手段(占い師・霊媒師等)で正体が知られる時、必ず「クルーメイト」として伝わる。
    public override CustomRoles Misidentify() => OptionKnowSelf.GetBool() ? CustomRoles.NotAssigned : CustomRoles.Crewmate;
    public override CustomRoles TellResults(PlayerControl player) => CustomRoles.Crewmate;

    // ===== 役職・属性 反射キル =====
    // アルカナは役職・属性が変更されない。変更されようとした時、設定がONなら
    // 「変更を実行しようとした側」を殺害することで反射する。
    // (交換自体はキャンセルされ、アルカナの役職はそのまま維持される)

    /// <summary>
    /// 役職変更の反射キル(モイラ用)。交換は行わず、会議後にモイラ自身を死亡させる。
    /// </summary>
    public static void ReflectKillRoleChanger(PlayerControl changer, PlayerControl arcanaTarget)
    {
        if (changer == null || arcanaTarget == null) return;
        if (!AmongUsClient.Instance.AmHost) return;

        Utils.SendMessage(string.Format(GetString("Arcana.ReflectRoleChangeAnnounce"),
            arcanaTarget.ColoredName(),
            changer.ColoredName()));

        Utils.AddGameLog("Arcana",
            string.Format(GetString("Arcana.LogRoleReflect"), arcanaTarget.ColoredName(), changer.ColoredName()));

        _ = new LateTask(() =>
        {
            if (changer != null && changer.IsAlive())
                Kill.Suicide(changer);
        }, Main.LagTime, "Arcana.ReflectKillRoleChanger", true);
    }

    /// <summary>
    /// 属性付与の反射キル(マドンナ用)。付与せず、告白してきた相手を即座に死亡させる(ラバーズにはならない)。
    /// </summary>
    public static void ReflectKillAttributeGranter(PlayerControl granter, PlayerControl arcanaTarget)
    {
        if (granter == null || arcanaTarget == null) return;
        if (!AmongUsClient.Instance.AmHost) return;

        Utils.SendMessage(string.Format(GetString("Arcana.ReflectAttributeGrantAnnounce"),
            arcanaTarget.ColoredName(),
            granter.ColoredName()), granter.PlayerId);

        Utils.AddGameLog("Arcana",
            string.Format(GetString("Arcana.LogAddonReflect"), arcanaTarget.ColoredName(), granter.ColoredName()));

        granter.RpcProtectedMurderPlayer();
    }
}
