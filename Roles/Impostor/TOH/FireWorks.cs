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
        FireWorksRadius = OptionFireWorksRadius.GetFloat();
    }

    static OptionItem OptionFireWorksCount;
    static OptionItem OptionFireWorksRadius;
    enum OptionName
    {
        FireWorksMaxCount,
        FireWorksRadius,
    }

    // ●の半径 (ふちを含む) が 1 になる文字の大きさ
    const float MarkSizePerRadius = 27.6f;
    const int StarSize = 7;

    int FireWorksCount;
    float FireWorksRadius;
    int NowFireWorksCount;
    List<Vector3> FireWorksPosition = new();
    FireWorksState State = FireWorksState.Initial;
    // 置いた花火の印と爆発する範囲の膜 (本人の画面にだけ出す)
    readonly List<CustomNetObject> marks = new();

    public static void SetupCustomOption()
    {
        OptionFireWorksCount = IntegerOptionItem.Create(RoleInfo, OptionName.FireWorksMaxCount, new(1, 3, 1), 1, false)
            .SetValueFormat(OptionFormat.Pieces);
        OptionFireWorksRadius = FloatOptionItem.Create(RoleInfo, OptionName.FireWorksRadius, new(0.5f, 3f, 0.5f), 1f, false)
            .SetValueFormat(OptionFormat.Multiplier);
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
        return (State & FireWorksState.CanUseKill) != 0;
    }
    public override void ApplyGameOptions(IGameOptions opt)
    {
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
                if (NowFireWorksCount == 0)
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
            var mark = CustomNetObject.Create(sprite, position + Vector2.down * center);
            if (mark == null) return;
            mark.ShowOnlyTo(Player.PlayerId);
            // 長く残る物なので、相手の画面が止まった時に借りた人の姿のまま残らないよう送り直す
            mark.ResendSprite();
            marks.Add(mark);
        }
    }
    void ClearMarks()
    {
        foreach (var mark in marks) mark.Despawn();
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

        if (State == FireWorksState.WaitTime && Main.AliveImpostorCount <= 1)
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
                retText = string.Format(GetString("FireworksPutPhase"), NowFireWorksCount);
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