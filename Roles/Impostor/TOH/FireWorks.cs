using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

using AmongUs.GameOptions;
using TownOfHostL.Core;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Impostor;

public sealed class FireWorks : RoleBase, IImpostor
{
    public enum FireWorksState
    {
        Initial = 1,
        SettingFireWorks = 2,
        WaitTime = 4,
        ReadyFire = 8,
        FireEnd = 16,
        CanUseKill = Initial | FireEnd
    }
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(FireWorks),
            player => new FireWorks(player),
            CustomRoles.FireWorks,
            () => RoleTypes.Shapeshifter,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.ImpTOH + 800,
            SetupCustomOption,
            "花火職人"
        );
    public FireWorks(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
        FireWorksCount = OptionFireWorksCount.GetInt();
        Unlimited = OptionFireWorksUnlimited.GetBool();
        FireWorksRadius = OptionFireWorksRadius.GetFloat();
    }

    static OptionItem OptionFireWorksCount;
    static OptionItem OptionFireWorksRadius;
    static OptionItem OptionFireWorksUnlimited;
    static OptionItem OptionAlwaysKill, OptionCooldown, OptionFireCooldown, OptionKillCooldown;
    enum OptionName
    {
        FireWorksMaxCount,
        FireWorksRadius,
        FireWorksUnlimited,
        FireWorksCanKillAlways,
        FireWorksPaaaaaanCoolDown,
    }

    // ●の半径 (ふちを含む) が 1 になる文字の大きさ
    const float MarkSizePerRadius = 27.6f;
    const int StarSize = 7;

    int FireWorksCount;
    // 何個でも置ける。インポスター最後の生き残りになったら、次の変身で起爆する
    bool Unlimited;
    float FireWorksRadius;
    int NowFireWorksCount;
    List<Vector3> FireWorksPosition = new();
    FireWorksState State = FireWorksState.Initial;
    // 置いた花火の印と爆発する範囲の膜 (本人の画面にだけ出す)
    readonly List<OwnerMark> marks = new();

    public static void SetupCustomOption()
    {
        OptionFireWorksCount = IntegerOptionItem.Create(RoleInfo, OptionName.FireWorksMaxCount, new(1, 99, 1), 1, false).KeepRule()
            .SetValueFormat(OptionFormat.Pieces);
        OptionFireWorksRadius = FloatOptionItem.Create(RoleInfo, OptionName.FireWorksRadius, new(0.5f, 3f, 0.5f), 1f, false)
            .SetValueFormat(OptionFormat.Multiplier);
        // 所持数の上限を無くす (後から足したので、前の設定の並びを崩さないよう最後に置く)
        OptionFireWorksUnlimited = BooleanOptionItem.Create(RoleInfo, OptionName.FireWorksUnlimited, false, false);
        OptionKillCooldown = RoleKillCooldown.Create(RoleInfo);
        OptionAlwaysKill = BooleanOptionItem.Create(RoleInfo, OptionName.FireWorksCanKillAlways, false, false);
        OptionCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.Cooldown, new(0f, 180f, 0.5f), 0f, false)
            .SetZeroNotation(OptionZeroNotation.Off).SetValueFormat(OptionFormat.Seconds);
        OptionFireCooldown = FloatOptionItem.Create(RoleInfo, OptionName.FireWorksPaaaaaanCoolDown, new(0f, 180f, 0.5f), 0f, false)
            .SetZeroNotation(OptionZeroNotation.Off).SetValueFormat(OptionFormat.Seconds);
    }

    public override void Add()
    {
        NowFireWorksCount = FireWorksCount;
        FireWorksPosition.Clear();
        State = FireWorksState.Initial;
    }

    public bool CanUseKillButton()
    {
        if (!Player.IsAlive()) return false;
        return OptionAlwaysKill.GetBool() || (State & FireWorksState.CanUseKill) != 0;
    }
    public float CalculateKillCooldown() => RoleKillCooldown.Get(OptionKillCooldown);
    public override void ApplyGameOptions(IGameOptions opt)
    {
        float cooldown = (State is FireWorksState.ReadyFire or FireWorksState.WaitTime ? OptionFireCooldown : OptionCooldown).GetFloat();
        if (cooldown > 0f) AURoleOptions.ShapeshifterCooldown = cooldown;
        AURoleOptions.ShapeshifterDuration = State != FireWorksState.FireEnd ? 1f : 30f;
    }

    public override void OnShapeshift(PlayerControl target)
    {
        var shapeshifting = !Is(target);
        Logger.Info($"FireWorks ShapeShift", "FireWorks");
        if (!shapeshifting) return;
        switch (State)
        {
            case FireWorksState.Initial:
            case FireWorksState.SettingFireWorks:
                Logger.Info("花火を一個設置", "FireWorks");
                FireWorksPosition.Add(Player.transform.position);
                AddMark(Player.transform.position);
                NowFireWorksCount--;
                if (Unlimited)
                    // 何個でも置ける。最後の生き残りなら、置いた後の次の変身で起爆する
                    State = Main.AliveImpostorCount <= 1 ? FireWorksState.ReadyFire : FireWorksState.SettingFireWorks;
                else if (NowFireWorksCount == 0)
                    State = Main.AliveImpostorCount <= 1 ? FireWorksState.ReadyFire : FireWorksState.WaitTime;
                else
                    State = FireWorksState.SettingFireWorks;
                break;
            case FireWorksState.ReadyFire:
                Logger.Info("花火を爆破", "FireWorks");
                if (AmongUsClient.Instance.AmHost)
                {
                    //爆破処理はホストのみ
                    bool suicide = false;
                    foreach (var pos in FireWorksPosition) TownOfHostL.Modules.DeathBurst.Blast(pos, FireWorksRadius);
                    foreach (var fireTarget in Main.AllAlivePlayerControls)
                    {
                        foreach (var pos in FireWorksPosition)
                        {
                            var dis = Vector2.Distance(pos, fireTarget.transform.position);
                            if (dis > FireWorksRadius) continue;

                            if (fireTarget == Player)
                            {
                                //自分は後回し
                                suicide = true;
                            }
                            else
                            {
                                PlayerState.GetByPlayerId(fireTarget.PlayerId).DeathReason = CustomDeathReason.Bombed;
                                fireTarget.SetRealKiller(Player);
                                Kill.Suicide(fireTarget);
                            }
                            // 範囲が重なる花火で同じ人を 2 回死なせない
                            break;
                        }
                    }
                    if (suicide)
                    {
                        var totalAlive = Main.AllAlivePlayerControls.Count();
                        //自分が最後の生き残りの場合は勝利のために死なない
                        if (totalAlive != 1)
                        {
                            MyState.DeathReason = CustomDeathReason.Misfire;
                            Kill.Suicide(Player);
                        }
                    }
                    Player.MarkDirtySettings();
                }
                State = FireWorksState.FireEnd;
                ClearMarks();
                break;
            default:
                break;
        }
        Utils.NotifyRoles();
    }

    // 爆発する範囲の半透明の膜と、真ん中の★。文字の真ん中が花火の位置に来るように置く
    void AddMark(Vector2 position)
    {
        var size = FireWorksRadius * MarkSizePerRadius;
        Add(FormattableString.Invariant($"<size={size:0.#}><color=#ff8a1a50>●</color></size>"), 0.15f - 0.00393f * size);
        Add($"<size={StarSize}><color=#ffd54a>★</color></size>", 0.13f);

        void Add(string sprite, float center)
        {
            var mark = new OwnerMark(sprite, center);
            mark.Set(Player, position);
            marks.Add(mark);
        }
    }
    void ClearMarks()
    {
        foreach (var mark in marks) mark.Set(null, null);
        marks.Clear();
    }
    // 起爆できるのは生きている本人だけなので、死んだら消す
    public override void OnFixedUpdate(PlayerControl player)
    {
        if (marks.Count > 0 && !Player.IsAlive()) ClearMarks();
    }
    public override void OnDestroy() => ClearMarks();

    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        string retText = "";

        if ((State == FireWorksState.WaitTime || (Unlimited && State == FireWorksState.SettingFireWorks)) && Main.AliveImpostorCount <= 1)
        {
            Logger.Info("爆破準備OK", "FireWorks");
            State = FireWorksState.ReadyFire;
            Utils.NotifyRoles();
        }
        if (isForMeeting || !Player.IsAlive()) return "";
        switch (State)
        {
            case FireWorksState.Initial:
            case FireWorksState.SettingFireWorks:
                retText = Unlimited
                    ? string.Format(GetString("FireworksPutPhaseUnlimited"), FireWorksPosition.Count)
                    : string.Format(GetString("FireworksPutPhase"), NowFireWorksCount);
                break;
            case FireWorksState.WaitTime:
                retText = GetString("FireworksWaitPhase");
                break;
            case FireWorksState.ReadyFire:
                retText = GetString("FireworksReadyFirePhase");
                break;
            case FireWorksState.FireEnd:
                break;
        }
        return retText;
    }
    public override string GetAbilityButtonText()
    {
        if (State == FireWorksState.ReadyFire)
            return GetString("FireWorksExplosionButtonText");
        else
            return GetString("FireWorksInstallAtionButtonText");
    }
}