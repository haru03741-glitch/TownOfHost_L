using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using Hazel;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using TownOfHostL.Roles.Neutral;
using UnityEngine;

namespace TownOfHostL.Roles.Impostor;

public sealed class Camouflager : PortedRole, IImpostor, IUsePhantomButton
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
        typeof(Camouflager),
        player => new Camouflager(player),
        CustomRoles.Camouflager,
        () => RoleTypes.Phantom,
        CustomRoleTypes.Impostor,
        (int)Options.offsetId.Hamo + 127300,
        SetupOptionItem,
        "Mo"
    );

    private static OptionItem OptionKillCoolDown;
    private static OptionItem OptionCooldown;
    private static OptionItem OptionAblitytime;
    private static OptionItem OptionKoufuka;
    public static bool NowUse { get; set; }
    bool Use;

    private float _limit;
    private readonly List<byte> _ventPlayers = new();
    public static byte id;

    private enum OptionName
    {
        CamoKoufuka,
        GhostNoiseSenderTime 
    }
    public override void Add()
    {
        Use = false;
    }
    public Camouflager(PlayerControl player) : base(RoleInfo, player)
    {
        NowUse = false;
        _limit = -50;
        _ventPlayers.Clear();
        Use = false;
    }

    private static void SetupOptionItem()
    {
        OptionKillCoolDown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, new(0f, 180f, 0.5f), 30f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.Cooldown, new(0f, 180f, 0.5f), 20f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionAblitytime = FloatOptionItem.Create(RoleInfo, OptionName.GhostNoiseSenderTime, new(0f, 100f, 0.5f), 10f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionKoufuka = BooleanOptionItem.Create(RoleInfo, OptionName.CamoKoufuka, true, false);
    }

    public override void ApplyGameOptions(IGameOptions opt)
    {
        AURoleOptions.PhantomCooldown = NowUse ? (OptionAblitytime.GetFloat()) : OptionCooldown.GetFloat();
    }

    public override void OnFixedUpdate(PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost || !NowUse || GameStates.CalledMeeting || _limit <= -50) return;

        _limit -= Time.fixedDeltaTime;
        if (_limit <= 0)
        {
            SetCamouflage(false);
        }
    }

    public override void OnReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target)
    {
        if (NowUse) foreach (var pc in Main.AllPlayerControls) Restore(pc);
        NowUse = false;
        _limit = -50;
        _ventPlayers.Clear();
    }

    static void Disguise(PlayerControl pc) => Modules.Net.OutfitSync.Apply(pc, Camouflage.CamouflageOutfit);
    static void Restore(PlayerControl pc)
    {
        if (Camouflage.PlayerSkins.TryGetValue(pc.PlayerId, out var outfit)) Modules.Net.OutfitSync.Apply(pc, outfit);
    }

    // 名前が見えると誰か分かってしまうので、使っている間は全員の名前も隠す
    public override bool GetTemporaryName(ref string name, ref bool noMarker, bool isForMeeting, PlayerControl seer, PlayerControl seen = null)
    {
        seen ??= seer;
        if (!NowUse || isForMeeting || seer.PlayerId == seen.PlayerId || !seen.IsAlive()) return false;
        if (!seer.IsAlive() && OptionKoufuka.GetBool()) return false;
        name = "???";
        noMarker = true;
        return true;
    }

    public override bool NeedsSeenNames => true;

    public void OnClick(ref bool AdjustKillCooldown, ref bool? ResetCooldown)
    {
        AdjustKillCooldown = true;
        ResetCooldown = false;
        if (NowUse) return;
        SetCamouflage(true);
    }
    public void SetCamouflage(bool active, PlayerControl nottarget = null, bool totyu = false)
    {
        if (active)
        {
            if (NowUse && !totyu) return;
            if (totyu && !Use) return;
            Use = true;
            foreach (var pc in Main.AllAlivePlayerControls) Disguise(pc);
            if (!totyu)
            {
                _limit = OptionAblitytime.GetFloat();
                NowUse = true;
                Player.RpcResetAbilityCooldown(sync: true);

                _ = new LateTask(() =>
                {
                    Utils.NotifyRoles(ForceLoop: true);
                }, 0.2f, "", true);
            }
        }
        else
        {
            Use = false;
            _limit = -100;
            NowUse = false;
            _ = new LateTask(() =>
            {
                if (GameStates.CalledMeeting) return;
                foreach (var pc in Main.AllPlayerControls) Restore(pc);
                Utils.NotifyRoles(ForceLoop: true);
            }, 0.2f, "", true);
            Player.RpcResetAbilityCooldown(sync: true);
        }
    }
    public float CalculateKillCooldown() => OptionKillCoolDown.GetFloat();

    public override string GetAbilityButtonText() => GetString("CamouflagerText");

    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (seen.PlayerId != seer.PlayerId || isForMeeting || !Player.IsAlive()) return "";

        if (isForHud) return GetString("PhantomButtonLowertext");
        return $"<size=50%>{GetString("PhantomButtonLowertext")}</size>";
    }

    bool IUsePhantomButton.IsresetAfterKill => false;

}
