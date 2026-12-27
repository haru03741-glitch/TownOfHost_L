using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using Hazel;

using TownOfHostL.Attributes;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Roles.Impostor;

// ===== 悪役の狼 (VillainWolf) =====
// From: TownOfHost_hamo
// イントロ：この舞台の終幕を望みつ
// 陣営：インポスター / 判定：インポスター
//
// ゲーム開始から設定ターン数経過 or 設定キル数到達のどちらか早い方まで、
// 悪役の狼が行ったキルの死体にマークが付き、「悪役の狼生存中」の通知が定期的に流れる。
// 条件達成で覚醒し、キルクールダウンが短縮される。設定次第で覚醒時に属性(AddOn)を1つ付与できる。
public sealed class VillainWolf : PortedRole, IImpostor, IKiller
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(VillainWolf),
            player => new VillainWolf(player),
            CustomRoles.VillainWolf,
            () => RoleTypes.Impostor,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.Hamo + 41000,
            SetupOptionItem,
            "vw",
            "#ff1919",
            introSound: () => GetIntroSound(RoleTypes.Impostor)
        );

    public VillainWolf(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
        KillCooldownBefore = OptionKillCooldown.GetFloat();
        KillCooldownAfter = OptionAwakenedKillCooldown.GetFloat();
        AwakenTurns = OptionAwakenTurns.GetInt();
        AwakenKills = OptionAwakenKills.GetInt();
        GiveAttribute = OptionGiveAttributeOnAwaken.GetBool();
        AttributesToGive = OptionAttributeToGive.GetNowRoleValue().ToList();

        KillCount = 0;
        TurnCount = 0;
        Awakened = false;
        MarkedVictims = new();

        Instances[player.PlayerId] = this;
        Holdings.SubscribeShared(CustomRoleManager.MarkOthers, GetMarkOthers);
    }

    [GameModuleInitializer]
    public static void Init()
    {
        Instances.Clear();
    }

    // 全プレイヤー総当たりの死体マーク判定から使うため、静的にインスタンスを引けるようにしておく。
    private static readonly Dictionary<byte, VillainWolf> Instances = new();

    static OptionItem OptionAwakenTurns;
    static OptionItem OptionAwakenKills;
    static OptionItem OptionKillCooldown;
    static OptionItem OptionAwakenedKillCooldown;
    static OptionItem OptionGiveAttributeOnAwaken;
    static AssignOptionItem OptionAttributeToGive;

    enum OptionName
    {
        VillainWolfAwakenTurns,
        VillainWolfAwakenKills,
        VillainWolfAwakenedKillCooldown,
        VillainWolfGiveAttributeOnAwaken,
        VillainWolfAttributeToGive
    }

    private float KillCooldownBefore;
    private float KillCooldownAfter;
    private int AwakenTurns;
    private int AwakenKills;
    private bool GiveAttribute;
    private List<CustomRoles> AttributesToGive = new();

    private int KillCount;
    private int TurnCount;
    public bool Awakened { get; private set; }
    private List<byte> MarkedVictims;

    private static void SetupOptionItem()
    {
        OptionAwakenTurns = IntegerOptionItem.Create(RoleInfo, OptionName.VillainWolfAwakenTurns, new(1, 10, 1), 4, false)
            .SetValueFormat(OptionFormat.Times);
        OptionAwakenKills = IntegerOptionItem.Create(RoleInfo, OptionName.VillainWolfAwakenKills, new(1, 10, 1), 3, false)
            .SetValueFormat(OptionFormat.Times);
        OptionKillCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, new(0.5f, 60f, 0.5f), 29.5f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionAwakenedKillCooldown = FloatOptionItem.Create(RoleInfo, OptionName.VillainWolfAwakenedKillCooldown, new(0.5f, 60f, 0.5f), 22.5f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionGiveAttributeOnAwaken = BooleanOptionItem.Create(RoleInfo, OptionName.VillainWolfGiveAttributeOnAwaken, true, false);
        // 付与する属性は、フォーチュナーと同じく一覧から選ぶ(複数選ぶと全部付く)
        OptionAttributeToGive = AssignOptionItem.Create(RoleInfo, OptionName.VillainWolfAttributeToGive, 0, false, OptionGiveAttributeOnAwaken, false, false, false, false, true, TownOfHostL.Roles.Crewmate.Fortuner.RemoveAddon);
    }

    public override void ApplyGameOptions(IGameOptions opt) { }

    public bool CanUseSabotageButton() => true;
    public float CalculateKillCooldown() => Awakened ? KillCooldownAfter : KillCooldownBefore;

    private enum RPC_type
    {
        SetAwakened,
        AddMarkedVictim,
        SetProgress
    }

    // キル成功後: 覚醒前ならキル数を加算し死体にマークを付ける
    public void OnMurderPlayerAsKiller(MurderInfo info)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (Awakened) return;

        var target = info.AttemptTarget;
        if (!MarkedVictims.Contains(target.PlayerId))
        {
            MarkedVictims.Add(target.PlayerId);
        }

        KillCount++;
        CheckAwaken();
    }

    // 会議終了 = 1ターン経過
    public override void AfterMeetingTasks()
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (Awakened) return;

        TurnCount++;
        CheckAwaken();
    }

    private void CheckAwaken()
    {
        if (Awakened) return;
        if (TurnCount < AwakenTurns && KillCount < AwakenKills) return;

        Awakened = true;

        Player.ResetKillCooldown();
        Player.SetKillCooldown();

        if (GiveAttribute)
        {
            var state = PlayerState.GetByPlayerId(Player.PlayerId);
            foreach (var addon in AttributesToGive)
                if (addon != CustomRoles.NotAssigned && !Player.Is(addon)) state.SetSubRole(addon);
        }

        Logger.Info($"{Player.GetNameWithRole().RemoveHtmlTags()} が覚醒した (turns={TurnCount}, kills={KillCount})", "VillainWolf");
    }

    // 覚醒前のみ、会議が始まったタイミングで「悪役の狼生存中」通知を全員に送る
    public override void OnStartMeeting()
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (Awakened) return;
        if (Player?.IsAlive() != true) return;

        Utils.SendMessage(GetString("VillainWolfAliveNotice"));
    }

    /// <summary>
    /// 悪役の狼が殺した死体に、全員から見えるマークを付ける(ヴァルチャー等と同じCustomRoleManager.MarkOthers方式)。
    /// 元は自役職限定のGetMarkでのみ実装されており、悪役の狼本人にしかマークが見えず
    /// 「全員に表示する」という仕様を満たしていなかったため、こちらに置き換えた。
    /// </summary>
    public static string GetMarkOthers(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        foreach (var wolf in Instances.Values)
        {
            if (wolf.MarkedVictims.Contains(seen.PlayerId))
                return Utils.ColorString(RoleInfo.RoleColor, "☾");
        }
        return "";
    }

    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        if (isForMeeting) return "";
        seen ??= seer;
        if (!Is(seer) || !Is(seen)) return "";

        return Awakened
            ? Utils.ColorString(RoleInfo.RoleColor, GetString("VillainWolfAwakenedText"))
            : Utils.ColorString(RoleInfo.RoleColor, $"{GetString("VillainWolfBeforeAwakenText")} ({TurnCount}/{AwakenTurns} , {KillCount}/{AwakenKills})");
    }
}
