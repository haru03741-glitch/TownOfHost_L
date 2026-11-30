using AmongUs.GameOptions;
using UnityEngine;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Impostor;

// グール: 最初はふつうのインポスターとして見える。決めた回数キルすると覚醒し、キルは「捕食」になる。
// 捕食: キルボタンで相手を選び、決めた秒数だけ相手の近くにいると、死体を残さず喰らう。
// 飢餓: 覚醒から飢餓のタイマーが動く。会議か捕食で戻る。残りが決めた秒数を切ると視界がとても狭くなり、0 で餓死する。
// ファントムのボタンで残りの秒数を見られる。
public sealed class Ghoul : RoleBase, IImpostor, IUsePhantomButton
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Ghoul),
            player => new Ghoul(player),
            CustomRoles.Ghoul,
            () => RoleTypes.Phantom,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.ImpL + 500,
            SetupOptionItem,
            "gho",
            "#ff0000"
        );

    public Ghoul(PlayerControl player)
    : base(RoleInfo, player)
    {
        killsToAwaken = OptionKillsToAwaken.GetInt();
        preyCooldown = OptionPreyCooldown.GetFloat();
        approachTime = OptionApproachTime.GetFloat();
        hungerTime = OptionHungerTime.GetFloat();
        lowVisionTime = OptionLowVisionTime.GetFloat();
        lowVision = OptionLowVision.GetFloat();
    }

    private static OptionItem OptionKillsToAwaken;
    private static OptionItem OptionPreyCooldown;
    private static OptionItem OptionApproachTime;
    private static OptionItem OptionHungerTime;
    private static OptionItem OptionLowVisionTime;
    private static OptionItem OptionLowVision;
    private enum OptionName
    {
        GhoulKillsToAwaken,
        GhoulPreyCooldown,
        GhoulApproachTime,
        GhoulHungerTime,
        GhoulLowVisionTime,
        GhoulLowVision,
    }

    private static int killsToAwaken;
    private static float preyCooldown;
    private static float approachTime;
    private static float hungerTime;
    private static float lowVisionTime;
    private static float lowVision;

    private int kills;
    private bool awakened;
    private float hunger;
    private bool narrowed;
    private PlayerControl prey;
    private float preyHold;
    private float showHungerUntil;
    private int lastShownSecond = -1;

    private const float PreyRange = 1.5f;

    private static void SetupOptionItem()
    {
        OptionKillsToAwaken = IntegerOptionItem.Create(RoleInfo, OptionName.GhoulKillsToAwaken, new(1, 15, 1), 3, false)
            .SetValueFormat(OptionFormat.Times);
        OptionPreyCooldown = FloatOptionItem.Create(RoleInfo, OptionName.GhoulPreyCooldown, new(2.5f, 100f, 2.5f), 20f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionApproachTime = FloatOptionItem.Create(RoleInfo, OptionName.GhoulApproachTime, new(0.5f, 10f, 0.5f), 2f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionHungerTime = FloatOptionItem.Create(RoleInfo, OptionName.GhoulHungerTime, new(2.5f, 100f, 0.5f), 40f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionLowVisionTime = FloatOptionItem.Create(RoleInfo, OptionName.GhoulLowVisionTime, new(2.5f, 50f, 0.5f), 10f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionLowVision = FloatOptionItem.Create(RoleInfo, OptionName.GhoulLowVision, new(0.25f, 1f, 0.25f), 0.25f, false)
            .SetValueFormat(OptionFormat.Multiplier);
    }

    // 覚醒するまではふつうのインポスターとして見える
    public override CustomRoles? DisplayedRole => awakened ? null : CustomRoles.Impostor;

    public float CalculateKillCooldown() => awakened ? preyCooldown : Options.DefaultKillCooldown;

    public override void ApplyGameOptions(IGameOptions opt)
    {
        AURoleOptions.PhantomCooldown = 1f;
        AURoleOptions.PhantomDuration = 1f;
        if (narrowed) opt.SetFloat(FloatOptionNames.ImpostorLightMod, lowVision);
    }

    public bool OverrideKillButtonText(out string text)
    {
        text = GetString("GhoulPreyButtonText");
        return awakened;
    }
    public override string GetAbilityButtonText() => GetString("GhoulHungerButtonText");

    public void OnMurderPlayerAsKiller(MurderInfo info)
    {
        if (awakened || info.IsSuicide) return;
        if (++kills < killsToAwaken) return;
        awakened = true;
        hunger = hungerTime;
        Player.ResetKillCooldown();
        Player.SyncSettings();
        Logger.Info($"{Player.GetNameWithRole()} が覚醒した", nameof(Ghoul));
        Utils.NotifyRoles(SpecifySeer: Player);
    }

    // 覚醒の後は、キルボタンは捕食の相手を選ぶだけ (近くにいた秒数で喰らう)
    public bool OnCheckMurderBeforeGuards(MurderInfo info)
    {
        if (!awakened) return true;
        prey = info.AttemptTarget;
        preyHold = 0f;
        Player.SetKillCooldown();
        Utils.NotifyRoles(SpecifySeer: Player);
        return false;
    }

    public void OnClick(ref bool AdjustKillCooldown, ref bool? ResetCooldown)
    {
        // 押しても、キルボタンのクールは変えない
        AdjustKillCooldown = true;
        ResetCooldown = true;
        showHungerUntil = Time.time + 3f;
        Utils.NotifyRoles(SpecifySeer: Player);
    }

    public override void OnFixedUpdate(PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost || !awakened || !Player.IsAlive() || !GameStates.IsInTask) return;
        var dt = Time.fixedDeltaTime;

        if (prey != null)
        {
            if (!prey.IsAlive() || prey.Data == null || prey.Data.Disconnected) prey = null;
            else if (Vector2.Distance(Player.transform.position, prey.transform.position) <= PreyRange)
            {
                preyHold += dt;
                if (preyHold >= approachTime)
                {
                    var target = prey;
                    prey = null;
                    if (DeadBodyEraser.KillWithoutBody(Player, target, CustomDeathReason.Bite))
                    {
                        hunger = hungerTime;
                        SetNarrowed(false);
                    }
                    Utils.NotifyRoles(SpecifySeer: Player);
                }
            }
        }

        hunger -= dt;
        if (!narrowed && hunger <= lowVisionTime) SetNarrowed(true);
        if (hunger <= 0f)
        {
            MyState.DeathReason = CustomDeathReason.Starved;
            Player.SetRealKiller(Player);
            Kill.Suicide(Player);
            Logger.Info($"{Player.GetNameWithRole()} が餓死した", nameof(Ghoul));
            return;
        }

        if (showHungerUntil > 0f)
        {
            var sec = Mathf.CeilToInt(hunger);
            if (Time.time >= showHungerUntil) { showHungerUntil = 0f; lastShownSecond = -1; Utils.NotifyRoles(SpecifySeer: Player); }
            else if (sec != lastShownSecond) { lastShownSecond = sec; Utils.NotifyRoles(SpecifySeer: Player); }
        }
    }

    private void SetNarrowed(bool value)
    {
        if (narrowed == value) return;
        narrowed = value;
        Player.MarkDirtySettings();
    }

    public override void OnStartMeeting()
    {
        prey = null;
        showHungerUntil = 0f;
    }

    public override void AfterMeetingTasks()
    {
        if (!awakened) return;
        hunger = hungerTime;
        SetNarrowed(false);
    }

    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (isForMeeting || !Is(seer) || !Is(seen) || !awakened) return "";
        var text = "";
        if (showHungerUntil > 0f) text = string.Format(GetString("GhoulHungerLeft"), Mathf.Max(0, Mathf.CeilToInt(hunger)));
        if (prey != null) text += (text == "" ? "" : " ") + string.Format(GetString("GhoulPreying"), prey.GetRealName());
        return text == "" ? "" : Utils.ColorString(RoleInfo.RoleColor, text);
    }
}
