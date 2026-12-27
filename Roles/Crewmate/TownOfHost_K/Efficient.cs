using AmongUs.GameOptions;
using Hazel;
using TownOfHostL.Roles.Core;
using UnityEngine;

namespace TownOfHostL.Roles.Crewmate;

public sealed class Efficient : PortedRole
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Efficient),
            player => new Efficient(player),
            CustomRoles.Efficient,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.Hamo + 31300,
            SetupOptionItem,
            "ef",
            "#a68b96"
        );
    public Efficient(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
        Cooldown = 0f;
    }
    enum Option { EfficientCollectRect }
    static OptionItem CollectRect;
    float Cooldown;
    private static void SetupOptionItem()
    {
        CollectRect = FloatOptionItem.Create(RoleInfo, Option.EfficientCollectRect, new(0, 100, 1), 15, false).SetValueFormat(OptionFormat.Percent);
        Options.OverrideTasksData.Create(RoleInfo);
    }
    public override void OnFixedUpdate(PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost) return;

        Cooldown -= Time.fixedDeltaTime;
    }
    public override bool OnCompleteTask()
    {
        if (!AmongUsClient.Instance.AmHost) return true;
        if (MyTaskState.CompletedTasksCount >= MyTaskState.AllTasksCount) return false;
        if (Cooldown > 0f) return true;

        int chance = IRandom.Instance.Next(1, 101);

        if (CollectRect.GetFloat() > chance)
        {
            if (Cooldown > 0f) return true;

            Cooldown = 3;
            MyTaskState.Update(Player);
            Player.RpcProtectedMurderPlayer();
            Logger.Info($"{Player.name} => 効率化成功!タスクを一個減らすぞ!", "Efficient");
        }
        return true;
    }
}
