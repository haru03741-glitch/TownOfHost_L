using AmongUs.GameOptions;
using Hazel;
using UnityEngine;

using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using System.Collections.Generic;

namespace TownOfHostL.Roles.Impostor;

public sealed class Bloodlust : PortedRole, IImpostor
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Bloodlust),
            player => new Bloodlust(player),
            CustomRoles.Bloodlust,
            () => RoleTypes.Shapeshifter,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.Hamo + 27300,
            SetupOptionItem,
            "bl"
        );

    public Bloodlust(PlayerControl player)
        : base(RoleInfo, player)
    {
    }
    static readonly HashSet<Bloodlust> Bloodlusts = new();
    [Attributes.GameModuleInitializer]
    public static void Init() => Bloodlusts.Clear();
    public override void OnDestroy() => Bloodlusts.Remove(this);
    static OptionItem OptionKillCooldown;
    static OptionItem OptionTimeUntilRed;

    enum OptionName
    {
        BloodlustTimeUntilRed,
    }

    float _elapsedSinceReset;
    int _lastElapsedHalfSecondSent = -1;
    public bool IsNameExposed { get; private set; }

    private static void SetupOptionItem()
    {
        OptionKillCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, new(0f, 180f, 0.5f), 30f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionTimeUntilRed = FloatOptionItem.Create(RoleInfo, OptionName.BloodlustTimeUntilRed, new(5f, 600f, 1f), 45f, false)
            .SetValueFormat(OptionFormat.Seconds);
    }

    /// <summary>赤くなった名前は、会議の外では全員に見える</summary>
    public override bool ShowsRoleColorToAll(bool isMeeting) => IsNameExposed && !isMeeting;
    public float CalculateKillCooldown() => OptionKillCooldown.GetFloat();

    public override void ApplyGameOptions(IGameOptions opt)
    {
        if (IsNameExposed || !Player.IsAlive())
        {
            AURoleOptions.ShapeshifterCooldown = 255f;
        }
        else
        {
            AURoleOptions.ShapeshifterCooldown = OptionTimeUntilRed.GetFloat() + Main.LagTime;
        }
        AURoleOptions.ShapeshifterDuration = 1f;
    }

    public override bool OnCheckShapeshift(PlayerControl target, ref bool shouldAnimate)
    {
        shouldAnimate = false;
        return false;
    }

    public override bool CanUseAbilityButton() => Player.IsAlive();

    public override string GetAbilityButtonText()
    {
        if (IsNameExposed) return GetString("BloodlustAbilityExposed");
        return GetString("BloodlustAbilityTimer");
    }

    public override void Add()
    {
        Holdings.SubscribeShared(CustomRoleManager.MarkOthers, OtherMark);
        if (AmongUsClient.Instance.AmHost)
            ResetTimerAndExposeState(sendRpc: true);
        Bloodlusts.Add(this);
    }

    public override void OnIntroEnd()
    {
        if (!AmongUsClient.Instance.AmHost) return;
        ResetTimerAndExposeState(sendRpc: true);
    }

    public override void AfterMeetingTasks()
    {
        if (!AmongUsClient.Instance.AmHost) return;
        ResetTimerAndExposeState(sendRpc: true);
    }

    public override void OnFixedUpdate(PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost || !Player.IsAlive() || IsNameExposed) return;
        if (GameStates.IsMeeting) return;

        _elapsedSinceReset += Time.fixedDeltaTime;
        if (_elapsedSinceReset >= OptionTimeUntilRed.GetFloat())
        {
            SetExposed();
            return;
        }

        var halfSecTick = Mathf.FloorToInt(_elapsedSinceReset * 2f);
        if (halfSecTick != _lastElapsedHalfSecondSent)
        {
            _lastElapsedHalfSecondSent = halfSecTick;
        }
    }

    void IKiller.OnMurderPlayerAsKiller(MurderInfo info)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (!Is(info.AttemptKiller)) return;
        if (!info.IsCanKilling || info.IsFakeSuicide || info.IsSuicide) return;

        ResetTimerAndExposeState(sendRpc: true);
    }

    void ResetTimerAndExposeState(bool sendRpc)
    {
        _elapsedSinceReset = 0f;
        _lastElapsedHalfSecondSent = -1;
        if (IsNameExposed)
        {
            IsNameExposed = false;
        }
        if (sendRpc)
        {
            _lastElapsedHalfSecondSent = Mathf.FloorToInt(_elapsedSinceReset * 2f);
        }
        // 先に設定秒数へ同期してからクールダウンを戻さないと、残り時間のままリセットされる
        Player?.RpcResetAbilityCooldown(sync: true);
        Utils.NotifyRoles();
    }

    void SetExposed()
    {
        if (IsNameExposed) return;
        IsNameExposed = true;
        _lastElapsedHalfSecondSent = Mathf.FloorToInt(_elapsedSinceReset * 2f);
        Player?.MarkDirtySettings();
        Utils.NotifyRoles();
    }
    public static string OtherMark(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        if (isForMeeting || seen.IsAlive() is false) return "";
        foreach (var blood in Bloodlusts)
        {
            if (blood.IsNameExposed && seen.PlayerId == blood.Player.PlayerId)
            {
                return "<#ff1919>★</color>";
            }
        }
        return "";
    }

}
