using System.Linq;
using AmongUs.GameOptions;
using TownOfHostL.Roles.Core;
using UnityEngine;

namespace TownOfHostL.Roles.Crewmate;

/// <summary>ベントに触れた部屋を見張り、そこで死体が出ると音が鳴る。音の間にベントを使うと、見張りを始めたベントへ戻る</summary>
public sealed class Gatekeeper : PortedRole
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Gatekeeper),
            player => new Gatekeeper(player),
            CustomRoles.Gatekeeper,
            () => RoleTypes.Engineer,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.Hamo + 993200,
            SetupOptionItem,
            "gt",
            "#dc143c",
            introSound: () => GetIntroSound(RoleTypes.Tracker)
        );
    public Gatekeeper(PlayerControl player) : base(RoleInfo, player)
        => Holdings.Subscribe(CustomRoleManager.BeforeMurderOthers, SoundDeath);

    static OptionItem OptionCooldown;
    static OptionItem OptionEveryoneHears;
    static OptionItem OptionTeleport;
    static OptionItem OptionTaskCount;
    /// <summary>音が鳴っている秒数 (この間だけベントへ戻れる)</summary>
    const float NoiseSeconds = 10f;

    SystemTypes? room;
    Vector2 ventPosition;
    float noiseUntil = -1f;
    bool Noised => Time.time < noiseUntil;

    enum OptionName { GatekeeperCanseeNoiseAllPlayer, GateKeepeeCanTeleport }

    private static void SetupOptionItem()
    {
        OptionCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.Cooldown, new(0.5f, 180f, 0.5f), 10f, false).SetValueFormat(OptionFormat.Seconds);
        OptionEveryoneHears = BooleanOptionItem.Create(RoleInfo, OptionName.GatekeeperCanseeNoiseAllPlayer, false, false);
        OptionTeleport = BooleanOptionItem.Create(RoleInfo, OptionName.GateKeepeeCanTeleport, false, false);
        OptionTaskCount = IntegerOptionItem.Create(RoleInfo, GeneralOption.cantaskcount, new(0, 99, 1), 0, false);
    }

    public override void ApplyGameOptions(IGameOptions opt)
    {
        AURoleOptions.EngineerCooldown = OptionCooldown.GetFloat();
        AURoleOptions.EngineerInVentMaxTime = 1f;
    }
    bool CanUse => MyTaskState.HasCompletedEnoughCountOfTasks(OptionTaskCount.GetInt());
    public override bool CanClickUseVentButton => CanUse;

    public override bool OnEnterVent(PlayerPhysics physics, int ventId)
    {
        if (!AmongUsClient.Instance.AmHost || !CanUse) return false;
        if (Noised) After(ReturnToVent, 0.7f, "Gatekeeper.Return", LateTaskUntil.Death | LateTaskUntil.Meeting);
        else if (room == null && Player.GetPlainShipRoom() is { } here)
        {
            room = here.RoomId;
            ventPosition = Player.transform.position;
            Utils.NotifyRoles(SpecifySeer: Player);
        }
        return false;
    }
    void ReturnToVent() => Player.RpcSnapTo(ventPosition);

    static void SoundDeath(PlayerControl target)
    {
        if (target.GetPlainShipRoom() is not { } place) return;
        foreach (var pc in Main.AllAlivePlayerControls)
        {
            if (pc.PlayerId == target.PlayerId || pc.GetRoleClass() is not Gatekeeper keeper || keeper.room != place.RoomId) continue;
            keeper.noiseUntil = Time.time + NoiseSeconds;
            foreach (var seer in OptionEveryoneHears.GetBool() ? Main.AllPlayerControls.ToArray() : new[] { pc }) target.SoundDeathTo(seer);
            if (OptionTeleport.GetBool()) keeper.After(keeper.ReturnToVent, 0.3f, "Gatekeeper.Teleport", LateTaskUntil.Death | LateTaskUntil.Meeting);
        }
    }

    public override void AfterMeetingTasks()
    {
        room = null;
        noiseUntil = -1f;
    }
    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (isForMeeting || !Is(seer) || !Is(seen) || !Player.IsAlive() || room == null) return "";
        var text = Utils.ColorString(RoleInfo.RoleColor, string.Format(GetString("GatekeeperWatching"), DestroyableSingleton<TranslationController>.Instance.GetString(room.Value)));
        return isForHud ? text : $"<size=60%>{text}</size>";
    }
    public override string GetAbilityButtonText() => GetString("GatekeeperAbility");
}
