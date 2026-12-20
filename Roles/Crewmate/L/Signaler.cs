using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using UnityEngine;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Crewmate;

// 合図番: ペットを撫でると、決めた秒数のあいだ、生きている全員の名前の下に合図番の方を指す矢印が出る (助けを呼ぶ)。
// インポスターにも見える。ペットの能力にはクールがある。
public sealed class Signaler : RoleBase, IUsePetButton
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Signaler),
            player => new Signaler(player),
            CustomRoles.Signaler,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.CrewL + 800,
            SetupOptionItem,
            "sig",
            "#f0b43c"
        );

    public Signaler(PlayerControl player)
    : base(RoleInfo, player)
    {
        Holdings.SubscribeShared(CustomRoleManager.SuffixOthers, GetSuffixOthers);
    }

    private static OptionItem OptionCooldown, OptionDuration;
    private enum OptionName { SignalerCooldown, SignalerDuration }
    private static float Cooldown => OptionCooldown?.GetFloat() ?? 30f;
    private static float Duration => OptionDuration?.GetFloat() ?? 5f;

    private static void SetupOptionItem()
    {
        OptionCooldown = FloatOptionItem.Create(RoleInfo, OptionName.SignalerCooldown, new(5f, 180f, 2.5f), 30f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionDuration = FloatOptionItem.Create(RoleInfo, OptionName.SignalerDuration, new(1f, 30f, 1f), 5f, false)
            .SetValueFormat(OptionFormat.Seconds);
    }

    // 今合図を出している合図番 → 合図が終わる時刻
    private static readonly Dictionary<byte, float> signaling = new();
    private float readyAt;

    public override void OnSpawn(bool initialState = false) => readyAt = Time.realtimeSinceStartup + Cooldown;
    public override void AfterMeetingTasks() => readyAt = Time.realtimeSinceStartup + Cooldown;
    public override void OnStartMeeting() => Stop();
    public override void OnDestroy() => Stop();

    [Attributes.GameModuleInitializer]
    public static void Init() => signaling.Clear();

    public string PetButtonText => GetString("SignalerButton");

    public void OnPet()
    {
        float now = Time.realtimeSinceStartup;
        if (now < readyAt) return;
        readyAt = now + Cooldown + Duration;
        float until = now + Duration;
        signaling[Player.PlayerId] = until;
        foreach (var pc in Main.AllAlivePlayerControls)
            if (pc.PlayerId != Player.PlayerId) TargetArrow.Add(pc.PlayerId, Player.PlayerId);
        Logger.Info($"{Player.GetNameWithRole()} が合図を出した ({Duration}秒)", nameof(Signaler));
        Utils.AddGameLog("Signaler", $"{Player.ColoredName()} が合図を出した");
        RPC.PlaySound(Player.PlayerId, Sounds.TaskComplete);
        Utils.NotifyRoles();
        _ = After(() => { if (signaling.TryGetValue(Player.PlayerId, out var u) && u == until) Stop(); }, Duration, "Signaler End");
    }

    private void Stop()
    {
        if (!signaling.Remove(Player.PlayerId)) return;
        foreach (var pc in Main.AllPlayerControls) TargetArrow.Remove(pc.PlayerId, Player.PlayerId);
        Utils.NotifyRoles();
    }

    // 合図が出ている間、ほかの人の名前の下 (自分の名前の下) に、合図番への矢印を出す
    private static string GetSuffixOthers(PlayerControl seer, PlayerControl seen, bool isForMeeting)
    {
        seen ??= seer;
        if (isForMeeting || seer.PlayerId != seen.PlayerId || signaling.Count == 0 || !seer.IsAlive()) return "";
        var ids = signaling.Keys.Where(id => id != seer.PlayerId).ToArray();
        if (ids.Length == 0) return "";
        return Utils.ColorString(RoleInfo.RoleColor, "!" + TargetArrow.GetArrows(seer, ids));
    }

    public override string GetProgressText(bool comms = false)
    {
        float left = readyAt - Time.realtimeSinceStartup;
        return left > 0 && !GameStates.IsMeeting
            ? Utils.ColorString(Color.gray, $"({Mathf.CeilToInt(left)}s)")
            : Utils.ColorString(RoleInfo.RoleColor, "(OK)");
    }
}
