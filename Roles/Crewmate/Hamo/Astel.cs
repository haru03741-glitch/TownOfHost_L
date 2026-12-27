using TownOfHostL.Roles.Core.Class;
using AmongUs.GameOptions;
using Hazel;
using TownOfHostL.Patches;
using TownOfHostL.Roles.Core;

namespace TownOfHostL.Roles.Crewmate;

public sealed class Astel : PortedRole
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Astel),
            player => new Astel(player),
            CustomRoles.Astel,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.Hamo + 33120,
            SetupOptionItem,
            "atl",
            "#ffe066"
        );

    public Astel(PlayerControl player) : base(RoleInfo, player)
    {
        SetPetAction(OnPet);
    }

    static OptionItem OptionRequiredTaskCount;
    static OptionItem OptionStarDuration;

    enum OptionName { AstelRequiredTaskCount, AstelStarDuration }

    static void SetupOptionItem()
    {
        OptionRequiredTaskCount = IntegerOptionItem.Create(RoleInfo, OptionName.AstelRequiredTaskCount, new(0, 99, 1), 7, false);
        OptionStarDuration = FloatOptionItem.Create(RoleInfo, OptionName.AstelStarDuration, new(0.5f, 255f, 0.5f), 8f, false)
            .SetValueFormat(OptionFormat.Seconds);
    }

    AstelStar currentStar;

    void OnPet()
    {
        if (!Player.IsAlive()) return;
        if (!AmongUsClient.Instance.AmHost) return;

        var completed = Player.GetPlayerTaskState().CompletedTasksCount;
        if (completed < OptionRequiredTaskCount.GetInt()) return;

        currentStar?.Remove();
        currentStar = new AstelStar(Player, OptionStarDuration.GetFloat());
    }

    public override void OnFixedUpdate(PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        currentStar?.Tick(UnityEngine.Time.fixedDeltaTime);
        if (currentStar is { IsAlive: false }) currentStar = null;
    }

    public override void OnDestroy()
    {
        currentStar?.Remove();
    }

    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null,
        bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (!Is(seer) || seer.PlayerId != seen.PlayerId || !Player.IsAlive()) return "";
        if (isForMeeting) return "";

        string size = isForHud ? "" : "<size=60%>";
        string color = RoleInfo.RoleColorCode;
        var completed = Player.GetPlayerTaskState().CompletedTasksCount;
        var required = OptionRequiredTaskCount.GetInt();
        return completed >= required
            ? $"{size}<color={color}>{GetString("AstelLowerTextReady")}</color>"
            : $"{size}<color={color}>{string.Format(GetString("AstelLowerTextNotReady"), completed, required)}</color>";
    }
}

/// <summary>アステルが置く星。設定の秒数で消える</summary>
public sealed class AstelStar : PortedObject
{
    private readonly byte ownerId;
    private float lifeTime;
    public bool IsAlive { get; private set; } = true;

    public AstelStar(PlayerControl owner, float lifeTimeSeconds)
    {
        ownerId = owner.PlayerId;
        lifeTime = lifeTimeSeconds;
        Place("<size=800%><color=#ffe066>★</color></size>", owner.transform.position);
    }
    public void Tick(float deltaTime)
    {
        if (!IsAlive) return;
        lifeTime -= deltaTime;
        if (lifeTime <= 0f || Utils.GetPlayerById(ownerId) == null) Remove();
    }
    public void Remove()
    {
        if (!IsAlive) return;
        IsAlive = false;
        Despawn();
    }
}
