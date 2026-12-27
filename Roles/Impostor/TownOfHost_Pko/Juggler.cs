using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using TownOfHostL.Modules;
using TownOfHostL.Modules.Net;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using UnityEngine;

namespace TownOfHostL.Roles.Impostor;

/// <summary>ファントムのボタンで、生きている全員の姿をしばらく入れ替える</summary>
public sealed class Juggler : PortedRole, IImpostor, IUsePhantomButton
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Juggler),
            player => new Juggler(player),
            CustomRoles.Juggler,
            () => RoleTypes.Phantom,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.Hamo + 993500,
            SetupOptionItem,
            "jug"
        );
    public Juggler(PlayerControl player) : base(RoleInfo, player) { }

    static OptionItem OptionKillCooldown;
    static OptionItem OptionCooldown;
    static OptionItem OptionTime;
    /// <summary>誰が誰の姿になっているか (ジャグラーが何人いても 1 組)</summary>
    static readonly Dictionary<byte, byte> looks = new();
    static byte owner = byte.MaxValue;
    float left;
    bool Using => looks.Count > 0;

    enum OptionName { GhostNoiseSenderTime }

    private static void SetupOptionItem()
    {
        OptionKillCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, new(0f, 180f, 0.5f), 30f, false).SetValueFormat(OptionFormat.Seconds);
        OptionCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.Cooldown, new(0f, 180f, 0.5f), 20f, false).SetValueFormat(OptionFormat.Seconds);
        OptionTime = FloatOptionItem.Create(RoleInfo, OptionName.GhostNoiseSenderTime, new(1f, 100f, 0.5f), 10f, false).SetValueFormat(OptionFormat.Seconds);
    }
    [Attributes.GameModuleInitializer]
    public static void Init()
    {
        looks.Clear();
        owner = byte.MaxValue;
    }

    public float CalculateKillCooldown() => OptionKillCooldown.GetFloat();
    public override void ApplyGameOptions(IGameOptions opt)
        => AURoleOptions.PhantomCooldown = Using && owner == Player.PlayerId ? OptionTime.GetFloat() : OptionCooldown.GetFloat();
    bool IUsePhantomButton.IsresetAfterKill => false;
    public override bool NeedsSeenNames => true;

    public void OnClick(ref bool AdjustKillCooldown, ref bool? ResetCooldown)
    {
        AdjustKillCooldown = true;
        ResetCooldown = false;
        if (!AmongUsClient.Instance.AmHost || Using) return;
        // 変身中の人の姿は変えない
        var players = Main.AllAlivePlayerControls.Where(p => !(Main.CheckShapeshift.TryGetValue(p.PlayerId, out var shifted) && shifted)
            && Camouflage.PlayerSkins.ContainsKey(p.PlayerId)).OrderBy(_ => IRandom.Instance.Next(10000)).ToList();
        if (players.Count < 2) return;
        // 並べた輪で隣の人の姿になる (自分のままの人が出ない)
        owner = Player.PlayerId;
        for (int i = 0; i < players.Count; i++) looks[players[i].PlayerId] = players[(i + 1) % players.Count].PlayerId;
        foreach (var pc in players) OutfitSync.Apply(pc, Camouflage.PlayerSkins[looks[pc.PlayerId]]);
        left = OptionTime.GetFloat();
        Player.RpcResetAbilityCooldown(sync: true);
        After(() => Utils.NotifyRoles(ForceLoop: true), 0.2f, "Juggler.Names");
    }

    // 名前が元のままだと誰か分かるので、姿の持ち主の名前を出す
    public override bool GetTemporaryName(ref string name, ref bool noMarker, bool isForMeeting, PlayerControl seer, PlayerControl seen = null)
    {
        seen ??= seer;
        if (owner != Player.PlayerId || isForMeeting || seer.PlayerId == seen.PlayerId || !seer.IsAlive() || !looks.TryGetValue(seen.PlayerId, out var look)) return false;
        name = Main.AllPlayerNames.TryGetValue(look, out var other) ? other : name;
        noMarker = true;
        return true;
    }

    public override void OnFixedUpdate(PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost || !Using || owner != Player.PlayerId || GameStates.IsMeeting) return;
        left -= Time.fixedDeltaTime;
        if (left > 0f) return;
        Restore();
        Player.RpcResetAbilityCooldown(sync: true);
        After(() => Utils.NotifyRoles(ForceLoop: true), 0.2f, "Juggler.Names");
    }
    static void Restore()
    {
        foreach (var id in looks.Keys.ToArray())
            if (Utils.GetPlayerById(id) is { } pc && Camouflage.PlayerSkins.TryGetValue(id, out var skin)) OutfitSync.Apply(pc, skin);
        Init();
    }
    public override void OnReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target)
    {
        if (owner == Player.PlayerId) Restore();
    }
    public override void OnDestroy()
    {
        if (AmongUsClient.Instance.AmHost && owner == Player.PlayerId && GameStates.IsInTask) Restore();
    }

    public override string GetAbilityButtonText() => GetString("JugglerText");
    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (seen.PlayerId != seer.PlayerId || isForMeeting || !Player.IsAlive()) return "";
        return isForHud ? GetString("PhantomButtonLowertext") : $"<size=50%>{GetString("PhantomButtonLowertext")}</size>";
    }
}
