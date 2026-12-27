using TownOfHostL.Roles.Core.Class;
using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using Hazel;
using InnerNet;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using UnityEngine;
using static TownOfHostL.Utils;
using static TownOfHostL.Translator;
using static TownOfHostL.Utils;

namespace TownOfHostL.Roles.Impostor;

public sealed class Conjurer : PortedRole, IImpostor, IUsePhantomButton
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Conjurer),
            player => new Conjurer(player),
            CustomRoles.Conjurer,
            () => RoleTypes.Phantom,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.Hamo + 560100,
            SetupOptionItem,
            "cnj"
        );

    public Conjurer(PlayerControl player) : base(RoleInfo, player)
    {
        BeaconCooldown = OptionBeaconCooldown.GetFloat();
        CanKillImpostor = OptionCanKillImpostor.GetBool();
        ShowFlash = OptionShowFlash.GetBool();
        CanAddLength = OptionCanAddLength.GetFloat();

        beaconPositions = new();
        beaconObjects = new();
        beaconDummies = new();
    }

    static OptionItem OptionBeaconCooldown;
    static OptionItem OptionCanKillImpostor;
    static OptionItem OptionShowFlash;
    static OptionItem OptionCanAddLength;

    static float BeaconCooldown;
    static bool CanKillImpostor;
    static bool ShowFlash;
    static float CanAddLength;

    enum OptionName
    {
        ConjurerCanKillImpostor,
        ConjurerShowFlash,
        ConjurerCanAddLength,
    }

    private readonly List<Vector2> beaconPositions;
    private readonly List<GameObject> beaconObjects;
    public int BeaconCount => beaconPositions.Count;

    static void SetupOptionItem()
    {
        OptionBeaconCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.Cooldown,
            new(1f, 60f, 1f), 15f, false).SetValueFormat(OptionFormat.Seconds);
        OptionCanAddLength = FloatOptionItem.Create(RoleInfo, OptionName.ConjurerCanAddLength,
            new(1f, 40f, 1f), 10f, false).SetValueFormat(OptionFormat.Multiplier);
        OptionCanKillImpostor = BooleanOptionItem.Create(RoleInfo, OptionName.ConjurerCanKillImpostor, false, false);
        OptionShowFlash = BooleanOptionItem.Create(RoleInfo, OptionName.ConjurerShowFlash, false, false);
    }

    public bool CanUseKillButton() => false;
    public bool CanUseImpostorVentButton() => true;
    public bool CanUseSabotageButton() => true;

    bool IUsePhantomButton.IsPhantomRole => true;
    bool IUsePhantomButton.IsresetAfterKill => false;
    private readonly List<BeaconDummy> beaconDummies;

    public override void ApplyGameOptions(IGameOptions opt)
    {
        AURoleOptions.PhantomCooldown = BeaconCooldown;
    }

    public override void Add()
    {
        ClearBeacons();
    }

    public override void OnDestroy() => ClearBeacons();

    void IUsePhantomButton.OnClick(ref bool AdjustKillCooldown, ref bool? ResetCooldown)
    {
        AdjustKillCooldown = false;
        ResetCooldown = false;

        if (!Player.IsAlive()) return;
        if (BeaconCount < 3)
        {
            var pos = Player.GetTruePosition();

            if (BeaconCount > 0 && Vector2.Distance(pos, beaconPositions[^1]) > CanAddLength)
                return;

            if (AmongUsClient.Instance.AmHost)
            {
                ExecuteAddBeacon(pos);
            }
            else
            {
            }
        }
        else
        {
            if (AmongUsClient.Instance.AmHost)
            {
                ExecuteTriangleKill();
            }
            else
            {
            }
        }
        if (BeaconCount >= 3)
        {
            
        }
        After(() =>
        {
            if (!Player.IsAlive()) return;
            AURoleOptions.PhantomCooldown = BeaconCooldown;
            Player.RpcResetAbilityCooldown();
        }, 0.1f, "Conjurer.CDReset");
    }

    void ExecuteAddBeacon(Vector2 pos)
    {
        if (BeaconCount >= 3) return;
        if (beaconPositions.Any(p => Vector2.Distance(p, pos) < 0.01f)) return;

        beaconPositions.Add(pos);

        if (Player.AmOwner)
            beaconObjects.Add(CreateBeaconVisual(pos, BeaconCount - 1));

        // ↓追加：魔法陣の位置にダミーを設置(本人にのみ表示)
        var dummy = new BeaconDummy(pos, Player);
        beaconDummies.Add(dummy);

        if (Player?.AmOwner == true)
            Utils.NotifyRoles(SpecifySeer: Player);

        Utils.AddGameLog("Conjurer",
            string.Format(GetString("Conjurer.LogBeacon"), Player.ColoredName(), BeaconCount));

    }
    void ExecuteTriangleKill()
    {
        if (BeaconCount < 3) return;

        var poly = beaconPositions.ToArray();
        int kills = 0;

        foreach (var pc in Main.AllAlivePlayerControls.ToArray())
        {
            if (pc.PlayerId == Player.PlayerId && !CanKillImpostor) continue;
            if (!CanKillImpostor && pc.GetCustomRole().IsImpostor()) continue;
            if (!PointInPolygon(pc.GetTruePosition(), poly)) continue;

            if (CustomRoleManager.OnCheckMurder(Player, pc, pc, pc, true, Killpower: 3, deathReason: CustomDeathReason.MagicC)) kills++;
        }
        //if (kills is not 0)
        //    RPC.PlaySound(Player.PlayerId, Sounds.KillSound);

        beaconPositions.Clear();
        ClearBeacons();

        foreach (var dummy in beaconDummies)
            try { dummy?.Despawn(); } catch { }
        beaconDummies.Clear();

        if (ShowFlash)
        {
            AllPlayerKillFlash();
        }

        Utils.AddGameLog("Conjurer",
            string.Format(GetString("Conjurer.LogKill"), Player.ColoredName(), kills));

        
    }

    private void ClearBeacons()
    {
        beaconPositions.Clear();
        foreach (var obj in beaconObjects)
            if (obj != null) UnityEngine.Object.Destroy(obj);
        beaconObjects.Clear();

        if (Player?.AmOwner == true)
            Utils.NotifyRoles(SpecifySeer: Player);
    }

    private static GameObject CreateBeaconVisual(Vector2 pos, int index)
    {
        try
        {
            var obj = new GameObject($"ConjurerBeacon_{index}");
            obj.transform.position = new Vector3(pos.x, pos.y, pos.y / 1000f);
            obj.layer = 5;
            var sr = obj.AddComponent<SpriteRenderer>();
            var tex = new Texture2D(8, 8);
            var px = new Color[64];
            for (int i = 0; i < px.Length; i++)
                px[i] = new Color(0.61f, 0.19f, 1f, 0.85f);
            tex.SetPixels(px); tex.Apply();
            sr.sprite = Sprite.Create(tex, new Rect(0, 0, 8, 8), new Vector2(0.5f, 0.5f), 100f);
            obj.transform.localScale = Vector3.one * 0.25f;
            return obj;
        }
        catch (System.Exception e) { Logger.Error(e.ToString(), "Conjurer.Visual"); return null; }
    }

    public override void OnStartMeeting()
    {
        ClearBeacons();
    }
    public override void AfterMeetingTasks()
    {
        
    }
    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null,
        bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (!Is(seer) || seer.PlayerId != seen.PlayerId || !Player.IsAlive() || isForMeeting) return "";

        string size = isForHud ? "" : "<size=60%>";
        string color = RoleInfo.RoleColorCode;

        if (BeaconCount == 3)
            return $"{size}<color={color}>{GetString("Conjurer.Ready")}</color>";

        bool inRange = BeaconCount == 0 ||
            Vector2.Distance(Player.GetTruePosition(), beaconPositions[^1]) <= CanAddLength;

        if (!inRange)
            return $"{size}<color=#888888>{string.Format(GetString("Conjurer.TooFar"), CanAddLength)}</color>";

        return $"{size}<color={color}>{string.Format(GetString("Conjurer.HowTo"), BeaconCount)}</color>";
    }

    public override string GetProgressText(bool comms = false)
    {
        if (!Player.IsAlive()) return "";
        return $"<color={RoleInfo.RoleColorCode}>({BeaconCount}/3)</color>";
    }

    public override string GetAbilityButtonText()
        => BeaconCount < 3 ? GetString("ConjurerBeaconButton") : GetString("ConjurerStartButton");

    private static bool PointInPolygon(Vector2 p, Vector2[] poly)
    {
        bool inside = false;
        var old = poly[^1];
        for (int i = 0; i < poly.Length; i++)
        {
            var cur = poly[i];
            Vector2 p1, p2;
            if (cur.x > old.x) { p1 = old; p2 = cur; } else { p1 = cur; p2 = old; }
            if ((p1.x < p.x) == (p.x <= p2.x) &&
                (p.y - p1.y) * (p2.x - p1.x) < (p2.y - p1.y) * (p.x - p1.x))
                inside = !inside;
            old = cur;
        }
        return inside;
    }
}
/// <summary>コンジュラーのビーコン。置いた本人にだけ見せる</summary>
public sealed class BeaconDummy : PortedObject
{
    public BeaconDummy(Vector2 position, PlayerControl owner)
        => Place("<size=400%><color=#9b30ff>◆</color></size>", position, hideFrom: pc => pc.PlayerId != owner.PlayerId);
}
