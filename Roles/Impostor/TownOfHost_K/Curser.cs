using AmongUs.GameOptions;
using Hazel;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Roles.Impostor;

public sealed class Curser : PortedRole, IImpostor
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Curser),
            player => new Curser(player),
            CustomRoles.Curser,
            () => RoleTypes.Shapeshifter,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.Hamo + 6600,
            SetupCustomOption,
            "cs"
        );
    public Curser(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
        CurseKillCooldown = OptionCurseKillCooldown.GetFloat();
        KillCooldown = OptionKillCooldown.GetFloat();
        Cooldown = OptionCooldown.GetFloat();
        CurseCount = OptionCurseCount.GetInt();

        TargetId = byte.MaxValue;
        count = 0;
    }
    private static OptionItem OptionCurseKillCooldown;
    private static OptionItem OptionKillCooldown;
    private static OptionItem OptionCurseCount;
    private static OptionItem OptionCooldown;
    private static float CurseKillCooldown;
    private static float KillCooldown;
    private static float Cooldown;
    int CurseCount;
    byte TargetId;
    enum OptionName
    {
        CurserCurseKillCooldown,
        CurserCurseCount
    }
    private static void SetupCustomOption()
    {
        OptionCurseKillCooldown = FloatOptionItem.Create(RoleInfo, OptionName.CurserCurseKillCooldown, OptionBaseCoolTime, 20f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionKillCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, OptionBaseCoolTime, 30f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.Cooldown, OptionBaseCoolTime, 30f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionCurseCount = IntegerOptionItem.Create(RoleInfo, OptionName.CurserCurseCount, new(1, 15, 1), 2, false);
    }

    public override bool OnCheckShapeshift(PlayerControl target, ref bool animate)
    {
        if ((target.IsTeammate(Player) && !SuddenDeath.Active) || CurseCount == 0 || target.PlayerId == TargetId
        || target.PlayerId == Player.PlayerId) return false;

        TargetId = target.PlayerId;
        Logger.Info($"{Player.GetNameWithRole()}のターゲットを{target.GetNameWithRole()}に設定", "CurserTarget");
        Player.MarkDirtySettings();
        Player.RpcResetAbilityCooldown();
        Utils.NotifyRoles(SpecifySeer: Player);
        CurseCount--;
        return false;
    }
    public void OnCheckMurderAsKiller(MurderInfo info)
    {
        if (!info.IsSuicide)
        {
            (var killer, var target) = info.AttemptTuple;
            // ターゲットを設定したプレイヤーを切ったらTKillcooldownにする処理
            if (TargetId == target.PlayerId)
            {
                Logger.Info($"{Player.GetNameWithRole()}が呪い殺しました", "CurserShapeshift");
                Main.AllPlayerKillCooldown[killer.PlayerId] = CurseKillCooldown;
                TargetId = byte.MaxValue;
                Player.SyncSettings(); // キルクールダウンを同期
                count++;
            }
            else
            {
                Logger.Info($"{Player.GetNameWithRole()}が通常キルしました", "CurserNormalKillCooldown");
                Main.AllPlayerKillCooldown[killer.PlayerId] = KillCooldown;
                Player.SyncSettings(); // 通常のキルクールダウンを同期
            }
        }
    }
    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (isForMeeting || !Player.IsAlive()) return "";
        if (!Is(seer) || !Is(seen)) return "";

        var target = Utils.GetPlayerById(TargetId);
        return target != null ? $"Target:{target.PlayerId.ColoredName()}" : "";
    }
    public override string GetMark(PlayerControl seer, PlayerControl seen = null, bool _ = false)
    {
        seen ??= seer;
        return TargetId == seen.PlayerId ? Utils.ColorString(Palette.ImpostorRed, "θ") : "";
    }
    public override string GetProgressText(bool comms = false) => Utils.ColorString(RoleInfo.RoleColor, $"({CurseCount})");
    public override void ApplyGameOptions(IGameOptions opt) => AURoleOptions.ShapeshifterCooldown = Cooldown;
    public float CalculateKillCooldown() => KillCooldown;
    public override string GetAbilityButtonText() => GetString("MadChanger_Targetset");
    int count;
}
