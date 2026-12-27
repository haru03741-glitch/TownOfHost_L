using System.Linq;
using AmongUs.GameOptions;
using Hazel;

using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Roles.Impostor;

public sealed class BlackVisioner : PortedRole, IImpostor, IUsePhantomButton
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(BlackVisioner),
            player => new BlackVisioner(player),
            CustomRoles.BlackVisioner,
            () => RoleTypes.Phantom,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.Hamo + 9500,
            SetupOptionItem,
            "bv",
            "#ff1919",
            introSound: () => GetIntroSound(RoleTypes.Impostor)
        );

    public BlackVisioner(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
        KillCooldown = OptionKillCooldown.GetFloat();
        SidekickCooldown = OptionSidekickCooldown.GetFloat();
        CanMadmateUseVent = OptionMadmateCanUseVent.GetBool();

        __blackVisioner = this;
    }

    static OptionItem OptionKillCooldown;
    static OptionItem OptionSidekickCooldown;
    static OptionItem OptionBlackMadMateSection;
    public static OptionItem OptionMadmateCanUseVent;

    enum OptionName
    {
        BlackVisionerSidekickCooldown,
        BlackVisionerMadmateCanUseVent
    }

    private float KillCooldown;
    private float SidekickCooldown;
    public static bool CanMadmateUseVent;

    // シングルトン参照 (BlackMadMate側が相方を特定するために使う)
    private static BlackVisioner __blackVisioner;
    public static PlayerControl VisionerPlayer => __blackVisioner?.Player;
    // 相方(ブラックマッドメイト)のId。まだ作られていなければ byte.MaxValue
    public byte PartnerId = byte.MaxValue;
    private bool PartnerDead;

    private static void SetupOptionItem()
    {
        OptionKillCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, new(0f, 180f, 0.5f), 20f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionSidekickCooldown = FloatOptionItem.Create(RoleInfo, OptionName.BlackVisionerSidekickCooldown, new(0f, 180f, 0.5f), 30f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionMadmateCanUseVent = BooleanOptionItem.Create(RoleInfo, OptionName.BlackVisionerMadmateCanUseVent, true, false);

        // ブラックマッドメイトはブラックビジョナーが作る子役職なので、設定は親役職内へまとめる。
        OptionBlackMadMateSection = ObjectOptionitem.Create("BlackMadMateSettings", true, null, RoleInfo.Tab)
            .SetParent(Options.CustomRoleSpawnChances[CustomRoles.BlackVisioner])
            .SetParentRole(CustomRoles.BlackVisioner);
        var blackMadMateAddons = RoleAddAddons.Create(RoleInfo, CustomRoles.BlackMadMate, MadMate: true, DefaaultOn: true);
        blackMadMateAddons.GiveAddons.SetParent(OptionBlackMadMateSection);
    }

    public override void ApplyGameOptions(IGameOptions opt) => AURoleOptions.PhantomCooldown = SidekickCooldown;

    public bool CanUseSabotageButton() => true;
    public float CalculateKillCooldown() => KillCooldown;

    // ===== 見た目だけの変更 =====
    // ファントムボタン(アビリティボタン)の画像を差し替える。
    public override string GetAbilityButtonText() => "SK";

    // Phantomボタン(専用ボタン)を使ってキルターゲットをブラックマッドメイトに変える
    bool IUsePhantomButton.IsPhantomRole => PartnerId == byte.MaxValue || PartnerDead;
    bool IUsePhantomButton.IsresetAfterKill => false;
    public void OnClick(ref bool AdjustKillCooldown, ref bool? ResetCooldown)
    {
        ResetCooldown = true;
        AdjustKillCooldown = true;

        if (PartnerId != byte.MaxValue && !PartnerDead) return;

        var target = Player.GetKillTarget(true);
        if (target == null) return;
        // 自分の(本来の)インポスター仲間はブラックマッドメイトにできない
        if (target.IsTeammate(Player)) return;

        target.RpcChangeRole(CustomRoles.BlackMadMate);
        SendRoleInfoNextMeeting(target.PlayerId);
        target.RpcSetRole(CanMadmateUseVent ? RoleTypes.Engineer : RoleTypes.Crewmate, true);
        target.MarkDirtySettings();

        RegisterPartner(target.PlayerId);
        Utils.NotifyRoles();
    }

    private enum RPC_type
    {
        SetPartner,
        SetPartnerDead
    }

    // ブラックマッドメイト生成が確定した瞬間に、自分が親であることを記録する
    public void RegisterPartner(byte partnerId)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        PartnerId = partnerId;
        PartnerDead = false;
        ChangeColor();
    }

    // 自分が死亡したら相方(ブラックマッドメイト)を道連れにする (通常killフロー)
    public override void OnFixedUpdate(PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (PartnerId == byte.MaxValue || PartnerDead) return;
        if (Player?.Data == null || !Player.Data.IsDead) return;

        var partner = Utils.GetPlayerById(PartnerId);
        if (partner?.IsAlive() != true) return;

        PartnerDead = true;
        Kill.Suicide(partner);
    }

    // 自分が会議で追放されたら相方(ブラックマッドメイト)を道連れにする
    public override void OnExileWrapUp(NetworkedPlayerInfo exiled, ref bool DecidedWinner)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (PartnerId == byte.MaxValue || PartnerDead) return;
        if (exiled.PlayerId != Player.PlayerId) return;

        var partner = Utils.GetPlayerById(PartnerId);
        if (partner?.IsAlive() != true) return;

        PartnerDead = true;
        partner.RpcExileV3(CustomDeathReason.etc, keepExisting: true);
    }

    // すべてのクルーが黒く見える。ただしブラックマッドメイト(相方)だけは真の色が見える。
    // シェイプ後・イントロ後・タスクターン開始時に自動で呼ばれる。
    // 色だけでなく、スキン・帽子・バイザー・ペットも自分視点からだけ非表示にする
    // (色を黒くしても、スキンやペットが見えていると誰かバレてしまうため)。
    public override void ChangeColor()
    {
        if (!Player.IsAlive()) return;

        foreach (var pc in Main.AllPlayerControls)
        {
            if (pc == null || pc == Player) continue;
            if (PartnerId != byte.MaxValue && !PartnerDead && pc.PlayerId == PartnerId) continue;

            pc.ShowColorTo(Player, 15); 
            pc.HideCosmeticsFrom(Player);
        }
    }
}
