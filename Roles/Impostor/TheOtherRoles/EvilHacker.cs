using UnityEngine;
using AmongUs.GameOptions;

using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Impostor;
public sealed class EvilHacker : RoleBase, IImpostor, IKillFlashSeeable
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(EvilHacker),
            player => new EvilHacker(player),
            CustomRoles.EvilHacker,
            () => RoleTypes.Phantom,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.ImpSpecial + 300,
            //(int)Options.offsetId.ImpY + 2000,
            SetUpOptionItem,
            "イビルハッカー",
            assignInfo: new(CustomRoles.EvilHacker, CustomRoleTypes.Impostor)
            {
                IsInitiallyAssignableCallBack = () => GameMap.Current is not MapNames.Fungle
            }
        );
    public EvilHacker(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
        playerId = player.PlayerId;
        KillCooldown = OptionKillCooldown.GetFloat();
        AdminCooldown = OptionAdminCooldown.GetFloat();
    }
    private static OptionItem OptionKillCooldown;
    private static OptionItem OptionAdminCooldown;
    private static OptionItem OptionMeetingAdmin, OptionSeesDead, OptionSeesImpostor, OptionSeesKillFlash, OptionSeesRoom;
    private static float KillCooldown;
    private static float AdminCooldown;
    // 切断の後も足止めを外せるよう、PlayerControl を経ずに引く
    private readonly byte playerId;
    public float CalculateKillCooldown() => KillCooldown;
    public override void ApplyGameOptions(IGameOptions opt)
    {
        AURoleOptions.PhantomCooldown = AdminCooldown;
        // 戻ってから少しして姿が出るようにし、アドミンの前で姿が出ないようにする
        AURoleOptions.PhantomDuration = WarpDelay + StayTime + 0.5f;
    }
    enum OptionName
    {
        EvilHackerAdminCooldown,
        EvilHackerMeetingAdmin,
        EvilHackerCanSeeDeadMark,
        EvilHackerCanSeeImpostorMark,
        EvilHackerCanSeeKillFlash,
        EvilHackerCanSeeMurderRoom,
    }
    private static void SetUpOptionItem()
    {
        OptionKillCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, new(2.5f, 180f, 2.5f), 30f, false)
                .SetValueFormat(OptionFormat.Seconds);
        OptionAdminCooldown = FloatOptionItem.Create(RoleInfo, OptionName.EvilHackerAdminCooldown, new(2.5f, 180f, 2.5f), 30f, false)
                .SetValueFormat(OptionFormat.Seconds);
        OptionMeetingAdmin = BooleanOptionItem.Create(RoleInfo, OptionName.EvilHackerMeetingAdmin, false, false);
        OptionSeesDead = BooleanOptionItem.Create(RoleInfo, OptionName.EvilHackerCanSeeDeadMark, true, false, OptionMeetingAdmin);
        OptionSeesImpostor = BooleanOptionItem.Create(RoleInfo, OptionName.EvilHackerCanSeeImpostorMark, true, false, OptionMeetingAdmin);
        OptionSeesKillFlash = BooleanOptionItem.Create(RoleInfo, OptionName.EvilHackerCanSeeKillFlash, false, false);
        OptionSeesRoom = BooleanOptionItem.Create(RoleInfo, OptionName.EvilHackerCanSeeMurderRoom, false, false, OptionSeesKillFlash);
    }
    // アドミンの前の位置 (スケルドは反転前の船で測った位置を、反転スケルドでは鏡に映す)。
    // ファングルは IsInitiallyAssignableCallBack で配らない。
    private static Vector2? GetAdminPosition()
    {
        return GameMap.Current switch
        {
            MapNames.Skeld or MapNames.Dleks => GameMap.Fix(new Vector2(2.96f, -8.62f)),
            MapNames.MiraHQ => new Vector2(22.22f, 18.77f),
            MapNames.Polus => new Vector2(22.63f, -21.75f),
            MapNames.Airship => new Vector2(-22.13f, 0.56f),
            _ => null,
        };
    }
    const float WarpDelay = 2.5f;
    const float StayTime = 2.5f;
    // ワープの最中に会議・死亡・試合の終わりが来たら、この番号を進めて残りの LateTask を捨てる
    private int warpId;
    // 続けてよいか。死亡や試合の終わりで止まる時は、ここで足止めを外す
    private bool CanContinueWarp(int id)
    {
        if (id != warpId) return false;
        if (Player != null && Player.IsAlive() && GameStates.IsInTask) return true;
        warpId++;
        EndWarp();
        return false;
    }

    public override bool OnCheckVanish(ref float killCooldown, ref bool canResetAbilityCooldown)
    {
        if (GetAdminPosition() is not Vector2 adminPosition) return true;

        var id = ++warpId;
        // SnapTo は transform の位置で受けるので、足元 (GetTruePosition) ではなく transform の位置で戻す
        var lastPosition = (Vector2)Player.transform.position;
        Freeze();

        // ワープの後始末 (続けられなければ CanContinueWarp が終わらせる) なので役職が外れても走らせる
        _ = new LateTask(() =>
        {
            if (!CanContinueWarp(id)) return;
            if (!Player.SnapToTeleport(adminPosition))
            {
                EndWarp();
                return;
            }
            // ワープの後始末なので役職が外れても走らせる
            _ = new LateTask(() =>
            {
                if (!CanContinueWarp(id)) return;
                Player.SnapToTeleport(lastPosition, force: true);
                EndWarp();
                Player.RpcResetAbilityCooldown();
            }, StayTime, "EvilHacker.Return");
        }, WarpDelay, "EvilHacker.Warp");
        return true;
    }
    public override void OnReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target)
    {
        CancelWarp();
        if (OptionMeetingAdmin.GetBool() && Player.IsAlive()) TellAdmin();
    }
    // 会議が始まる直前のアドミンの情報を、本人にだけ送る
    private void TellAdmin()
    {
        var text = new System.Text.StringBuilder(256);
        foreach (var entry in AdminProvider.CalculateAdmin(Player).Values)
        {
            if (entry.TotalPlayers <= 0) continue;
            if (OptionSeesImpostor.GetBool() && entry.NumImpostors > 0) text.Append(Utils.ColorString(Palette.ImpostorRed, "★"));
            text.Append(TranslationController.Instance.GetString(entry.Room)).Append(": ").Append(entry.TotalPlayers);
            if (OptionSeesDead.GetBool() && entry.NumDeadBodies > 0) text.Append('(').Append(GetString("Deadbody")).Append('×').Append(entry.NumDeadBodies).Append(')');
            text.Append('\n');
        }
        if (text.Length == 0) return;
        var message = text.ToString();
        _ = new LateTask(() => Utils.SendMessage(message, playerId, Utils.ColorString(Color.green, GetString("LastAdminInfo"))), 4f, "EvilHacker.Admin");
    }

    /// <summary>仲間がキルした時に、光と (設定で) 起きた部屋を知らせる</summary>
    public bool CheckKillFlash(MurderInfo info)
    {
        if (!OptionSeesKillFlash.GetBool() || info.IsSuicide || info.IsAccident || !info.AttemptKiller.IsTeammate(Player)) return false;
        if (OptionSeesRoom.GetBool() && Player.IsAlive())
        {
            murderRoom = info.AttemptTarget.GetPlainShipRoom()?.RoomId ?? SystemTypes.Hallway;
            int id = ++murderRoomId;
            Utils.NotifyRoles(SpecifySeer: Player);
            _ = After(() =>
            {
                if (id != murderRoomId) return;
                murderRoom = null;
                Utils.NotifyRoles(SpecifySeer: Player);
            }, 10f, "EvilHacker.MurderRoom");
        }
        return true;
    }
    private SystemTypes? murderRoom;
    private int murderRoomId;
    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
        => isForMeeting || murderRoom is not { } room || !Is(seer) || !Is(seen ?? seer) ? "" : Utils.ColorString(Color.green, $"{GetString("MurderNotify")}: {TranslationController.Instance.GetString(room)}");
    public override void OnStartMeeting() => CancelWarp();
    // 会議の後は全員が出現位置へ戻るので、元の位置へは戻さず足止めだけ外す
    private void CancelWarp()
    {
        warpId++;
        EndWarp();
    }
    private void Freeze()
    {
        Holdings.Freeze(playerId, "EvilHacker");
        Player.MarkDirtySettings();
    }
    private void EndWarp()
    {
        if (!TownOfHostL.Modules.PlayerSpeed.Has(playerId, "EvilHacker")) return;
        Holdings.RemoveSpeed(playerId, "EvilHacker");
        if (Player != null) Player.MarkDirtySettings();
    }
}