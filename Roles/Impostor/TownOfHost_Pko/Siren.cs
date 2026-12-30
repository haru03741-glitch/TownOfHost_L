using AmongUs.GameOptions;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using UnityEngine;

namespace TownOfHostL.Roles.Impostor;

public sealed class Siren : PortedRole, IImpostor
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Siren),
            player => new Siren(player),
            CustomRoles.Siren,
            () => RoleTypes.Shapeshifter,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.Hamo + 993700,
            SetupOptionItem,
            "Sir"
        );
    public Siren(PlayerControl player) : base(RoleInfo, player)
    {
        usesLeft = OptionUseCount.GetInt();
        Holdings.Subscribe(CustomRoleManager.LowerOthers, GetLowerTextOthers);
    }

    static OptionItem OptionKillCooldown;
    static OptionItem OptionCooldown;
    static OptionItem OptionUseCount;
    static OptionItem OptionTimeLimit;

    int usesLeft;
    bool usedThisTurn;
    byte targetId = byte.MaxValue;
    SystemTypes room;
    float left;
    int shownSeconds;
    bool Calling => targetId != byte.MaxValue;

    enum OptionName { SirenTimeLimit }

    static void SetupOptionItem()
    {
        OptionKillCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, OptionBaseCoolTime, 35f, false).SetValueFormat(OptionFormat.Seconds);
        OptionCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.Cooldown, OptionBaseCoolTime, 35f, false).SetValueFormat(OptionFormat.Seconds);
        OptionTimeLimit = FloatOptionItem.Create(RoleInfo, OptionName.SirenTimeLimit, new(1f, 180f, 0.5f), 15f, false).SetValueFormat(OptionFormat.Seconds);
        OptionUseCount = IntegerOptionItem.Create(RoleInfo, GeneralOption.OptionCount, new(1, 14, 1), 3, false).SetValueFormat(OptionFormat.Times);
    }

    public float CalculateKillCooldown() => OptionKillCooldown.GetFloat();
    public override void ApplyGameOptions(IGameOptions opt)
    {
        AURoleOptions.ShapeshifterCooldown = Calling ? OptionTimeLimit.GetFloat() : usesLeft <= 0 ? 255f : OptionCooldown.GetFloat();
        AURoleOptions.ShapeshifterDuration = 1f;
    }
    public override bool CanUseAbilityButton() => usesLeft > 0;
    public override int? UsesRemaining => usesLeft;
    public override bool StealOneUse()
    {
        if (usesLeft <= 0) return false;
        usesLeft--;
        if (usesLeft == 0 && !Calling) Player.RpcResetAbilityCooldown(sync: true);
        return true;
    }

    public override bool OnCheckShapeshift(PlayerControl target, ref bool animate)
    {
        animate = false;
        if (Calling || usedThisTurn || usesLeft <= 0 || !Player.IsAlive() || target.PlayerId == Player.PlayerId || !target.IsAlive()) return false;
        if (Utils.IsActive(SystemTypes.Electrical) || Player.GetPlainShipRoom() is not { } here || target.GetPlainShipRoom()?.RoomId == here.RoomId) return false;
        room = here.RoomId;
        usesLeft--;
        usedThisTurn = true;
        targetId = target.PlayerId;
        left = OptionTimeLimit.GetFloat();
        shownSeconds = Mathf.CeilToInt(left);
        Player.RpcResetAbilityCooldown(sync: true);
        Player.SetKillCooldown();
        Utils.NotifyRoles(SpecifySeer: target);
        Utils.NotifyRoles(SpecifySeer: Player);
        return false;
    }

    public override void OnFixedUpdate(PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost || !Calling || GameStates.IsMeeting) return;
        var target = Utils.GetPlayerById(targetId);
        if (target == null || !target.IsAlive() || !Player.IsAlive() || target.GetPlainShipRoom()?.RoomId == room)
        {
            Stop();
            return;
        }
        left -= Time.fixedDeltaTime;
        if (left <= 0f)
        {
            Stop();
            CustomRoleManager.OnCheckMurder(Player, target, target, target, true, true, 10, CustomDeathReason.Drowning);
            Player.KillFlash();
            return;
        }
        int now = Mathf.CeilToInt(left);
        if (now == shownSeconds) return;
        shownSeconds = now;
        Utils.NotifyRoles(SpecifySeer: target);
    }
    void Stop()
    {
        if (!Calling) return;
        var target = Utils.GetPlayerById(targetId);
        targetId = byte.MaxValue;
        if (GameStates.IsMeeting) return;
        if (target != null) Utils.NotifyRoles(SpecifySeer: target);
        if (Player.IsAlive()) Player.RpcResetAbilityCooldown(sync: true);
    }
    public override void OnReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target) => targetId = byte.MaxValue;
    public override void OnStartMeeting()
    {
        targetId = byte.MaxValue;
        usedThisTurn = false;
    }

    string GetLowerTextOthers(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (isForMeeting || !Calling || seer.PlayerId != targetId || seen.PlayerId != seer.PlayerId) return "";
        var place = DestroyableSingleton<TranslationController>.Instance.GetString(room);
        return Utils.ColorString(RoleInfo.RoleColor, string.Format(GetString("SirenTargetInfo"), place, shownSeconds));
    }
    public override string GetMark(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        return Calling && Is(seer) && seen.PlayerId == targetId ? Utils.ColorString(RoleInfo.RoleColor, "♪") : "";
    }
    public override string GetProgressText(bool comms = false) => Utils.ColorString(usesLeft > 0 ? RoleInfo.RoleColor : Color.gray, $"({usesLeft})");
    public override string GetAbilityButtonText() => GetString(Calling ? "SirenAbility2" : "SirenAbility");
}
