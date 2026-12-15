using AmongUs.GameOptions;
using UnityEngine;

using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Neutral;

// ===== ヌル (Null) =====
// イントロ：1-1=0
// 陣営：ニュートラル / 置き換え：エンジニア (ベントのクールのゲージで、フェーズの残り時間を見せる)
//
// 2 段階の勝ち方を持つ第三陣営。
// フェーズ1: 誰かが近くにいる時間が合わせて決めた秒数 (既定 100 秒) になると、フェーズ2 へ。
// フェーズ2: 誰も近くにいない時間が合わせて決めた秒数 (既定 100 秒) になると、条件達成 (見た目はクルーメイトになる)。
// 条件を達成して生きていれば、試合の終わりに勝つ (単独勝利の優先度で、単独か追加勝利かが決まる)。
//
// 時間の数えとフェーズの判定はホストだけが行う。
// ゲージ: 本編のクールは一度送ると現実の時間で減り続けるので、数えが止まっている間は少しずつ同じ残りを送り直して止めて見せる。
public sealed class Null : RoleBase, IAdditionalWinner
{
    // 役職の元: TownOfHost-hamo
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Null),
            player => new Null(player),
            CustomRoles.Null,
            () => RoleTypes.Engineer,
            CustomRoleTypes.Neutral,
            // hamo の番号 (56500) はドラキュラが使っているので、隣を使う
            (int)Options.offsetId.Hamo + 56600,
            SetupOptionItem,
            "nul",
            "#ffffff",
            introSound: () => GetIntroSound(RoleTypes.Crewmate)
        );

    public Null(PlayerControl player)
    : base(RoleInfo, player, () => HasTask.False)
    {
        TogetherRange = OptionTogetherRange.GetFloat();
        AloneRange = OptionAloneRange.GetFloat();
        TogetherTimeNeeded = OptionTogetherTimeNeeded.GetFloat();
        AloneTimeNeeded = OptionAloneTimeNeeded.GetFloat();
        TogetherTimer = 0f;
        AloneTimer = 0f;
        Phase = 1;
    }

    // 置き換えはゲージを見せるためのエンジニアなので、ベントは使わせない
    public override bool CanClickUseVentButton => false;

    public override string GetAbilityButtonText()
        => Phase == 3 ? GetString("NullPhase3Text") : string.Format(GetString("NullPhaseButton"), Phase);

    public override void OnSpawn(bool initialState = false)
    {
        if (AmongUsClient.Instance.AmHost) RequestCooldownResync();
    }

    static OptionItem OptionTogetherRange;
    static OptionItem OptionAloneRange;
    static OptionItem OptionTogetherTimeNeeded;
    static OptionItem OptionAloneTimeNeeded;

    enum OptionName
    {
        NullTogetherRange,
        NullAloneRange,
        NullTogetherTimeNeeded,
        NullAloneTimeNeeded
    }

    private readonly float TogetherRange;
    private readonly float AloneRange;
    private readonly float TogetherTimeNeeded;
    private readonly float AloneTimeNeeded;

    // 1 = 誰かと一緒・2 = 誰もいない・3 = 達成
    public int Phase;
    private float TogetherTimer;
    private float AloneTimer;

    // 名前の下の秒を書き直すのは、秒の桁が変わった時だけ
    private int lastShownTogetherSecond = -1;
    private int lastShownAloneSecond = -1;

    // 今数えが進んでいるか (誰かと一緒・ひとりの条件を満たしている)
    private bool _isAdvancing;
    // 止まっている間のゲージの送り直しを間引く
    private float _stoppedResyncTimer;
    private const float StoppedResyncInterval = 0.5f;

    private static void SetupOptionItem()
    {
        SoloWinOption.Create(RoleInfo, defo: 1);
        OptionTogetherRange = FloatOptionItem.Create(RoleInfo, OptionName.NullTogetherRange, new(0.25f, 5.0f, 0.25f), 1.0f, false);
        OptionAloneRange = FloatOptionItem.Create(RoleInfo, OptionName.NullAloneRange, new(0.25f, 5.0f, 0.25f), 2.0f, false);
        OptionTogetherTimeNeeded = FloatOptionItem.Create(RoleInfo, OptionName.NullTogetherTimeNeeded, new(5f, 300f, 5f), 100f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionAloneTimeNeeded = FloatOptionItem.Create(RoleInfo, OptionName.NullAloneTimeNeeded, new(5f, 300f, 5f), 100f, false)
            .SetValueFormat(OptionFormat.Seconds);
    }

    public override void ApplyGameOptions(IGameOptions opt)
    {
        float remaining = Phase switch
        {
            1 => TogetherTimeNeeded - TogetherTimer,
            2 => AloneTimeNeeded - AloneTimer,
            _ => 0f,
        };
        AURoleOptions.EngineerCooldown = Mathf.Max(remaining, 0.1f);
    }

    // 残りの時間でゲージを送り直す (ホストだけ)
    private void RequestCooldownResync()
    {
        if (!AmongUsClient.Instance.AmHost) return;
        Player.MarkDirtySettings();
        Player.RpcResetAbilityCooldown(sync: true);
    }

    private bool SomeoneWithin(float range)
    {
        foreach (var pc in Main.AllAlivePlayerControls)
        {
            if (pc == null || pc == Player) continue;
            if (Vector2.Distance(Player.transform.position, pc.transform.position) <= range) return true;
        }
        return false;
    }

    public override void OnFixedUpdate(PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (!Player.IsAlive() || Phase == 3) return;
        if (!GameStates.IsInTask) return;

        bool phaseChanged = false;
        if (Phase == 1)
        {
            _isAdvancing = SomeoneWithin(TogetherRange);
            if (_isAdvancing)
            {
                TogetherTimer += Time.fixedDeltaTime;
                if (TogetherTimer >= TogetherTimeNeeded)
                {
                    Phase = 2;
                    phaseChanged = true;
                    _isAdvancing = false;
                    // フェーズ1 を抜けた合図に、本人にだけ音を鳴らす
                    RPC.PlaySound(Player.PlayerId, Sounds.TaskComplete);
                }
            }
        }
        else if (Phase == 2)
        {
            _isAdvancing = !SomeoneWithin(AloneRange);
            if (_isAdvancing)
            {
                AloneTimer += Time.fixedDeltaTime;
                if (AloneTimer >= AloneTimeNeeded)
                {
                    Phase = 3;
                    phaseChanged = true;
                    _isAdvancing = false;
                    // 条件達成: 本人の見た目をふつうのクルーメイトにする
                    Player.RpcSetRoleDesync(RoleTypes.Crewmate, Player.GetClientId());
                    Logger.Info($"{Player.GetNameWithRole().RemoveHtmlTags()} は条件を達成し、クルーメイトになりました", "Null");
                }
            }
        }

        int togetherSecond = Mathf.FloorToInt(TogetherTimer);
        int aloneSecond = Mathf.FloorToInt(AloneTimer);
        if (phaseChanged || togetherSecond != lastShownTogetherSecond || aloneSecond != lastShownAloneSecond)
        {
            lastShownTogetherSecond = togetherSecond;
            lastShownAloneSecond = aloneSecond;
            Utils.NotifyRoles(SpecifySeer: Player);
        }
        if (phaseChanged)
        {
            RequestCooldownResync();
            return;
        }

        // 数えが止まっている間は、本編のクールが勝手に減らないよう少しずつ送り直して止める
        if (!_isAdvancing)
        {
            _stoppedResyncTimer += Time.fixedDeltaTime;
            if (_stoppedResyncTimer >= StoppedResyncInterval)
            {
                _stoppedResyncTimer = 0f;
                RequestCooldownResync();
            }
        }
        else _stoppedResyncTimer = 0f;
    }

    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (!Is(seer) || !Is(seen) || isForMeeting) return "";
        string text = Phase switch
        {
            1 => $"{GetString("NullPhase1Text")}: {(int)TogetherTimer}/{(int)TogetherTimeNeeded}",
            2 => $"{GetString("NullPhase2Text")}: {(int)AloneTimer}/{(int)AloneTimeNeeded}",
            _ => GetString("NullPhase3Text"),
        };
        text = Utils.ColorString(RoleInfo.RoleColor, text);
        return isForHud ? text : $"<size=60%>{text}</size>";
    }

    // フェーズ3 (達成) まで行って生きていれば勝つ
    public bool CheckWin(ref CustomRoles winnerRole)
    {
        if (Player?.IsAlive() != true || Phase != 3) return false;
        winnerRole = CustomRoles.Null;
        // 単独勝利の優先度で、単独で勝つか追加で勝つかが決まる
        CustomWinnerHolder.ResetAndSetAndChWinner((CustomWinner)CustomRoles.Null, Player.PlayerId, hantrole: CustomRoles.Null);
        return true;
    }
}
