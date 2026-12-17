using AmongUs.GameOptions;



using TownOfHostL.Roles.Core;

using TownOfHostL.Roles.Core.Interfaces;



namespace TownOfHostL.Roles.Impostor;



public sealed class Evilgambler : RoleBase, IImpostor

{

    // 役職の元: SuperNewRoles (TownOfHost-hamo 経由)
    public static readonly SimpleRoleInfo RoleInfo =

            SimpleRoleInfo.Create(
            typeof(Evilgambler),
            player => new Evilgambler(player),
            CustomRoles.Evilgambler,
            () => RoleTypes.Impostor,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.Hamo + 3900,
            SetupOptionItem,
            "evg"
        );

    public Evilgambler(PlayerControl player)

    : base(

    RoleInfo,

    player

    )

    {

        gamblecollect = OptionGamblecollect.GetInt();

        collectkillCooldown = OptionCollectkillCooldown.GetFloat();

        notcollectkillCooldown = OptionNotcollectkillCooldown.GetFloat();

        spcount = 0;

        l1flug = true;

    }



    private static OptionItem OptionGamblecollect;
    private static OptionItem OptionSlot;

    private static OptionItem OptionCollectkillCooldown;

    private static OptionItem OptionNotcollectkillCooldown;

    enum OptionName

    {

        Evillgamblergamblecollect,

        EvillgamblercollectkillCooldown,

        EvillgamblernotcollectkillCooldown,
        EvillgamblerSlot,

    }



    private static float gamblecollect;

    private static float collectkillCooldown;

    private static float notcollectkillCooldown;



    public bool CanBeLastImpostor { get; } = false;

    private static void SetupOptionItem()

    {

        OptionGamblecollect = FloatOptionItem.Create(RoleInfo, OptionName.Evillgamblergamblecollect, new(0, 100, 5), 50, false)

            .SetValueFormat(OptionFormat.Percent);

        OptionCollectkillCooldown = FloatOptionItem.Create(RoleInfo, OptionName.EvillgamblercollectkillCooldown, new(0f, 180f, 0.5f), 2.5f, false)

            .SetValueFormat(OptionFormat.Seconds);

        OptionNotcollectkillCooldown = FloatOptionItem.Create(RoleInfo, OptionName.EvillgamblernotcollectkillCooldown, new(0f, 180f, 0.5f), 50.0f, false)

            .SetValueFormat(OptionFormat.Seconds);
        OptionSlot = BooleanOptionItem.Create(RoleInfo, OptionName.EvillgamblerSlot, true, false);

    }

    public void OnCheckMurderAsKiller(MurderInfo info)

    {

        if (!info.IsSuicide)

        {

            (var killer, var target) = info.AttemptTuple;

            // 守りに止められた時に戻すための控え
            gambleBefore = (spcount, l1flug);
            gambled = true;

            int chance = IRandom.Instance.Next(1, 101);

            // chance は 1〜100。設定の gamblecollect% で成功させる
            if (chance <= gamblecollect)

            {//gamble成功

                Logger.Info($"{killer?.Data?.PlayerName}:${chance}成功", "Evilgamble");

                Main.AllPlayerKillCooldown[killer.PlayerId] = collectkillCooldown;

                killer.SyncSettings();//キルクール処理を同期

                spcount++;



                l1flug = false;
                StartSlot(true);

            }

            else

            {

                Logger.Info($"{killer?.Data?.PlayerName}:${chance}失敗", "Evilgamble");

                Main.AllPlayerKillCooldown[killer.PlayerId] = notcollectkillCooldown;

                killer.SyncSettings();//キルクール処理を同期

                spcount = -30;
                StartSlot(false);

            }

        }

    }

    // 賭けはキルが通った時だけ効かせる。守りに止められたら、クールと数えを賭けの前へ戻す
    (int spcount, bool l1flug) gambleBefore;
    bool gambled;
    public void OnCheckMurderDontKill(MurderInfo info)
    {
        if (!gambled) return;
        gambled = false;
        spcount = gambleBefore.spcount;
        l1flug = gambleBefore.l1flug;
        // 守りの演出で客のキルの待ちは賭けの値で数え始めているので、ふつうのクールで数え直させる
        Player.SetKillCooldown();
    }
    public void OnMurderPlayerAsKiller(MurderInfo info) => gambled = false;

    // ---- 賭けのスロット (自分にだけ・名前の下)
    private static readonly string[] Reel = { "7", "★", "♦", "♣", "$" };
    private const float SlotFrameGap = 0.35f;
    private const int SlotSpinFrames = 4;
    private const float SlotShowFor = 3f;
    private bool slotHit;
    private string[] slotFinal;
    private int slotFrame = -1;
    private float slotNextAt;
    private string slotShown = "";

    private void StartSlot(bool hit)
    {
        if (!OptionSlot.GetBool()) return;
        slotHit = hit;
        if (hit) slotFinal = new[] { "7", "7", "7" };
        else
        {
            var a = IRandom.Instance.Next(Reel.Length);
            var b = (a + 1 + IRandom.Instance.Next(Reel.Length - 1)) % Reel.Length;
            slotFinal = new[] { Reel[a], Reel[b], Reel[IRandom.Instance.Next(Reel.Length)] };
        }
        slotFrame = 0;
        slotNextAt = 0f;
    }

    public override void OnFixedUpdate(PlayerControl _)
    {
        if (slotFrame < 0 || !AmongUsClient.Instance.AmHost || UnityEngine.Time.time < slotNextAt) return;
        if (GameStates.IsMeeting || !Player.IsAlive()) { slotFrame = -1; slotShown = ""; return; }
        if (slotFrame < SlotSpinFrames)
        {
            var stopped = slotFrame * 3 / SlotSpinFrames;
            var reels = new string[3];
            for (var i = 0; i < 3; i++) reels[i] = i < stopped ? slotFinal[i] : Reel[IRandom.Instance.Next(Reel.Length)];
            slotShown = $"[ {string.Join(" | ", reels)} ]";
            slotNextAt = UnityEngine.Time.time + SlotFrameGap;
        }
        else if (slotFrame == SlotSpinFrames)
        {
            slotShown = slotHit
                ? $"[ {string.Join(" | ", slotFinal)} ]  <color=#ffd84a>JACKPOT!</color>"
                : $"[ {string.Join(" | ", slotFinal)} ]  <color=#888>LOSE...</color>";
            slotNextAt = UnityEngine.Time.time + SlotShowFor;
        }
        else
        {
            slotFrame = -1;
            slotShown = "";
            Utils.NotifyRoles(SpecifySeer: Player);
            return;
        }
        slotFrame++;
        Utils.NotifyRoles(SpecifySeer: Player);
    }

    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (isForMeeting || slotShown.Length == 0 || !Is(seer) || !Is(seen)) return "";
        return isForHud ? $"<color=#ff3c3c>{slotShown}</color>" : $"<size=60%><color=#ff3c3c>{slotShown}</color></size>";
    }

    // 回している途中で会議になったら、スロットは止めて消す (会議の間は OnFixedUpdate が回らないので、ここで消す)
    public override void OnStartMeeting()
    {
        slotFrame = -1;
        slotShown = "";
        // 賭けで決まったクールは次のキルまでの物。会議明けはふつうのクールで数え直させる
        if (!Player.IsAlive()) return;
        Player.ResetKillCooldown();
        Player.SyncSettings();
    }

    public override void AfterMeetingTasks()

    {

        spcount = 0;

    }

    public override void CheckWinner(GameOverReason reason)

    {


    }

    int spcount;

    bool l1flug;


}