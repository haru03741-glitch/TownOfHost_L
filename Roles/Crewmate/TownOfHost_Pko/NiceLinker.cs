using TownOfHostL.Roles.Core.Class;
using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using Hazel;
using TownOfHostL.Modules;
using TownOfHostL.Patches;
using TownOfHostL.Roles.Core;
using UnityEngine;

namespace TownOfHostL.Roles.Crewmate;

public sealed class NiceLinker : PortedRole
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(NiceLinker),
            player => new NiceLinker(player),
            CustomRoles.NiceLinker,
            () => RoleTypes.Engineer,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.Hamo + 160400,
            SetupOptionItem,
            "nl",
            "#aaaaff"
        );

    public NiceLinker(PlayerControl player)
        : base(RoleInfo, player)
    {
        PlaceCooldown = OptionPlaceCooldown.GetFloat();
        MaxPairs = OptionMaxPairs.GetInt();
        WarpCooldown = OptionWarpCooldown.GetFloat();

        linkPairs = new();
        pendingDummy = null;
        placedCount = 0;
        cooldownTimer = PlaceCooldown;
        warpCooldowns = new();
    }

    static OptionItem OptionPlaceCooldown;
    static OptionItem OptionMaxPairs;
    static OptionItem OptionWarpCooldown;

    static float PlaceCooldown;
    static int MaxPairs;
    static float WarpCooldown;

    enum OptionName
    {
        NiceLinkerPlaceCooldown,
        NiceLinkerMaxPairs,
        NiceLinkerWarpCooldown,
    }

    static void SetupOptionItem()
    {
        OptionPlaceCooldown = FloatOptionItem.Create(RoleInfo, OptionName.NiceLinkerPlaceCooldown,
            new(2.5f, 60f, 2.5f), 15f, false).SetValueFormat(OptionFormat.Seconds);
        OptionMaxPairs = IntegerOptionItem.Create(RoleInfo, OptionName.NiceLinkerMaxPairs,
            new(1, 10, 1), 3, false).SetValueFormat(OptionFormat.Times);
        OptionWarpCooldown = FloatOptionItem.Create(RoleInfo, OptionName.NiceLinkerWarpCooldown,
            new(1f, 60f, 1f), 10f, false).SetValueFormat(OptionFormat.Seconds);
    }

    public class LinkPair
    {
        public LinkerDummy DummyA;
        public LinkerDummy DummyB;
        public int ColorId;
        public bool Activated;
        public HashSet<byte> InRangeA = new();
        public HashSet<byte> InRangeB = new();
    }

    static readonly int[] PairColors = { 1, 11, 10, 2, 5, 4, 3, 14, 17, 8 };
    const int PendingColor = 7;

    readonly List<LinkPair> linkPairs;
    LinkPair pendingDummy;
    int placedCount;
    float cooldownTimer;
    readonly Dictionary<byte, float> warpCooldowns;

    public override void Add()
    {
        linkPairs.Clear();
        pendingDummy = null;
        placedCount = 0;
        cooldownTimer = PlaceCooldown;
        warpCooldowns.Clear();
        SetPetAction(OnPetAction);
    }

    public override void OnSpawn(bool initialState = false)
    {
        cooldownTimer = PlaceCooldown + 1.5f;
        Player.RpcResetAbilityCooldown(sync: true);
    }

    public override void ApplyGameOptions(IGameOptions opt)
    {
        AURoleOptions.EngineerCooldown = cooldownTimer > 0f ? cooldownTimer : 0.1f;
        AURoleOptions.EngineerInVentMaxTime = 0f;
    }

    public override bool CanClickUseVentButton => false;
    public override bool OnEnterVent(PlayerPhysics physics, int ventId) => false;

    void OnPetAction()
    {
        if (!Player.IsAlive()) return;
        if (!AmongUsClient.Instance.AmHost) return;
        if (cooldownTimer > 0f) return;

        var pos = Player.transform.position;

        if (pendingDummy == null)
        {
            if (placedCount >= MaxPairs) return;

            int colorId = PairColors[placedCount % PairColors.Length];
            var pair = new LinkPair
            {
                ColorId = colorId,
                DummyA = new LinkerDummy(pos, Player, PendingColor, activated: false),
                Activated = false,
            };
            pendingDummy = pair;
            linkPairs.Add(pair);

            cooldownTimer = PlaceCooldown;
            Player.RpcResetAbilityCooldown(sync: true);
        }
        else
        {
            pendingDummy.DummyB = new LinkerDummy(pos, Player, PendingColor, activated: false);
            pendingDummy = null;
            placedCount++;

            cooldownTimer = PlaceCooldown;
            Player.RpcResetAbilityCooldown(sync: true);
        }

        Utils.NotifyRoles();
    }

    public override void OnFixedUpdate(PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (!GameStates.IsInTask || GameStates.IsMeeting) return;

        if (!Player.IsAlive() && linkPairs.Count > 0)
        {
            foreach (var pair in linkPairs.ToArray())
            {
                try { pair.DummyA?.Despawn(); } catch { }
                try { pair.DummyB?.Despawn(); } catch { }
            }
            linkPairs.Clear();
            pendingDummy = null;
            return;
        }

        if (cooldownTimer > 0f)
        {
            cooldownTimer -= Time.fixedDeltaTime;
            if (cooldownTimer < 0f) cooldownTimer = 0f;
        }

        foreach (var pid in warpCooldowns.Keys.ToArray())
        {
            warpCooldowns[pid] -= Time.fixedDeltaTime;
            if (warpCooldowns[pid] <= 0f)
                warpCooldowns.Remove(pid);
        }

        const float warpRange = 0.2f;

        foreach (var pair in linkPairs)
        {
            if (!pair.Activated) continue;
            if (pair.DummyA == null || pair.DummyB == null) continue;

            var nowInRangeA = new HashSet<byte>();
            var nowInRangeB = new HashSet<byte>();

            foreach (var pc in Main.AllAlivePlayerControls)
            {
                float distA = Vector2.Distance(pc.transform.position, pair.DummyA.Position);
                float distB = Vector2.Distance(pc.transform.position, pair.DummyB.Position);

                if (distA <= warpRange) nowInRangeA.Add(pc.PlayerId);
                if (distB <= warpRange) nowInRangeB.Add(pc.PlayerId);

                if (distA <= warpRange && !pair.InRangeA.Contains(pc.PlayerId)
                    && !warpCooldowns.ContainsKey(pc.PlayerId))
                {
                    pc.RpcSnapTo(pair.DummyB.Position);
                    warpCooldowns[pc.PlayerId] = WarpCooldown;
                    Utils.AddGameLog("NiceLinker",
                        string.Format(GetString("NiceLinker.LogAtoB"), pc.ColoredName()));
                }
                else if (distB <= warpRange && !pair.InRangeB.Contains(pc.PlayerId)
                    && !warpCooldowns.ContainsKey(pc.PlayerId))
                {
                    pc.RpcSnapTo(pair.DummyA.Position);
                    warpCooldowns[pc.PlayerId] = WarpCooldown;
                    Utils.AddGameLog("NiceLinker",
                        string.Format(GetString("NiceLinker.LogBtoA"), pc.ColoredName()));
                }
            }

            pair.InRangeA = nowInRangeA;
            pair.InRangeB = nowInRangeB;
        }
    }

    public override void AfterMeetingTasks()
    {
        if (!AmongUsClient.Instance.AmHost) return;

        for (int i = 0; i < linkPairs.Count; i++)
        {
            var pair = linkPairs[i];
            int idx = i;

            if (pair.DummyA != null && pair.DummyB != null)
            {
                var posA = pair.DummyA.Position;
                var posB = pair.DummyB.Position;
                var colorId = pair.ColorId;
                var owner = Player;
                var oldA = pair.DummyA;
                var oldB = pair.DummyB;

                _ = new LateTask(() =>
                {
                    try { oldA?.Despawn(); } catch { }
                    pair.DummyA = new LinkerDummy(posA, owner, colorId, activated: true);
                }, idx * 0.6f + 1.0f, $"NiceLinker.ActivateA.{idx}", true);

                _ = new LateTask(() =>
                {
                    try { oldB?.Despawn(); } catch { }
                    pair.DummyB = new LinkerDummy(posB, owner, colorId, activated: true);
                    pair.Activated = true;
                    pair.InRangeA.Clear();
                    pair.InRangeB.Clear();
                }, idx * 0.6f + 1.4f, $"NiceLinker.ActivateB.{idx}", true);
            }
            else if (pair.DummyA != null && pair.DummyB == null)
            {
                var posA = pair.DummyA.Position;
                var owner = Player;
                var oldA = pair.DummyA;

                _ = new LateTask(() =>
                {
                    try { oldA?.Despawn(); } catch { }
                    pair.DummyA = new LinkerDummy(posA, owner, PendingColor, activated: false);
                }, idx * 0.6f + 1.0f, $"NiceLinker.ReactivatePending.{idx}", true);
            }
        }

        cooldownTimer = PlaceCooldown;
        Player.RpcResetAbilityCooldown(sync: true);

        foreach (var pair in linkPairs)
        {
            pair.InRangeA.Clear();
            pair.InRangeB.Clear();
        }

    }

    public override void OnStartMeeting()
    {
        warpCooldowns.Clear();
        foreach (var pair in linkPairs)
        {
            pair.InRangeA.Clear();
            pair.InRangeB.Clear();
        }
    }

    public override void OnReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target)
    {
        warpCooldowns.Clear();
    }

    public override void OnMurderPlayerAsTarget(MurderInfo info)
    {
        foreach (var pair in linkPairs.ToArray())
        {
            try { pair.DummyA?.Despawn(); } catch { }
            try { pair.DummyB?.Despawn(); } catch { }
        }
        linkPairs.Clear();
        pendingDummy = null;
    }

    public override string GetProgressText(bool comms = false)
    {
        if (!Player.IsAlive()) return "";
        string pend = pendingDummy != null ? " <color=#ffff00>1/2</color>" : "";
        return $"<color={RoleInfo.RoleColorCode}>{string.Format(GetString("NiceLinker.Pairs"), placedCount, MaxPairs)}{pend}</color>";
    }

}

/// <summary>ナイスリンカーのポータル。組がそろうまでは置いた本人にだけ見せる</summary>
public sealed class LinkerDummy : PortedObject
{
    public bool Activated { get; }
    public LinkerDummy(Vector2 position, PlayerControl owner, int colorId, bool activated)
    {
        Activated = activated;
        Place(Impostor.EvilLinkerDummy.PortalSprite(colorId), position, (byte)colorId, activated ? null : pc => pc.PlayerId != owner.PlayerId);
    }
}
