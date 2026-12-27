using System.Collections.Generic;
using System.Linq;
using UnityEngine;

using AmongUs.GameOptions;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Impostor;

public sealed class Warlock : RoleBase, IImpostor
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Warlock),
            player => new Warlock(player),
            CustomRoles.Warlock,
            () => RoleTypes.Shapeshifter,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.ImpTOH + 500,
            SetupOptionItem,
            "ウォーロック"
        );
    public Warlock(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
    }
    public override void OnDestroy()
    {
        CursedPlayer = null;
    }

    private static OptionItem OptionStiff, OptionStiffTime, OptionKillImpostor;
    enum OptionName
    {
        WarlockKoutyoku,
        WarlockCantMovetime,
        WarlockCanKillNakama,
    }
    private static void SetupOptionItem()
    {
        OptionStiff = BooleanOptionItem.Create(RoleInfo, OptionName.WarlockKoutyoku, false, false);
        OptionStiffTime = FloatOptionItem.Create(RoleInfo, OptionName.WarlockCantMovetime, new(0f, 180f, 0.5f), 5f, false, OptionStiff).SetValueFormat(OptionFormat.Seconds);
        OptionKillImpostor = BooleanOptionItem.Create(RoleInfo, OptionName.WarlockCanKillNakama, true, false);
    }
    void Stiffen()
    {
        if (!OptionStiff.GetBool() || !Player.IsAlive()) return;
        Holdings.Freeze(Player.PlayerId, nameof(Warlock));
        Player.MarkDirtySettings();
        _ = After(() =>
        {
            Holdings.RemoveSpeed(Player.PlayerId, nameof(Warlock));
            Player.MarkDirtySettings();
        }, OptionStiffTime.GetFloat(), "Warlock.Stiff");
    }

    PlayerControl CursedPlayer;
    bool IsCursed;
    bool Shapeshifting;
    public override void Add()
    {
        CursedPlayer = null;
        IsCursed = false;
        Shapeshifting = false;
    }
    public bool OverrideKillButtonText(out string text)
    {
        if (!Shapeshifting)
        {
            text = GetString("WarlockCurseButtonText");
            return true;
        }
        else
        {
            text = default;
            return false;
        }
    }
    public override void ApplyGameOptions(IGameOptions opt)
    {
        AURoleOptions.ShapeshifterCooldown = IsCursed ? 1f : Options.DefaultKillCooldown;
        AURoleOptions.ShapeshifterDuration = 1f;
    }
    public bool OnCheckMurderBeforeGuards(MurderInfo info)
    {
        if (info.IsSuicide || Shapeshifting) return true;

        var (killer, target) = info.AttemptTuple;
        if (!IsCursed)
        {
            IsCursed = true;
            CursedPlayer = target;
            killer.SetKillCooldown(255f);
            killer.RpcResetAbilityCooldown(sync: true);
        }
        return false;
    }
    public override void OnShapeshift(PlayerControl target)
    {
        Shapeshifting = !Is(target);

        if (!AmongUsClient.Instance.AmHost) return;

        if (Shapeshifting)
        {
            if (CursedPlayer != null && CursedPlayer.IsAlive())
            {
                Vector2 cpPos = CursedPlayer.transform.position;
                Dictionary<PlayerControl, float> candidateList = new();
                float distance;
                foreach (PlayerControl candidatePC in Main.AllAlivePlayerControls)
                {
                    if (candidatePC != CursedPlayer && (OptionKillImpostor.GetBool() || !candidatePC.Is(CustomRoleTypes.Impostor)))
                    {
                        distance = Vector2.Distance(cpPos, candidatePC.transform.position);
                        candidateList.Add(candidatePC, distance);
                        Logger.Info($"{candidatePC?.Data?.PlayerName}の位置{distance}", "Warlock");
                    }
                }
                var nearest = candidateList.OrderBy(c => c.Value).FirstOrDefault();
                var killTarget = nearest.Key;
                if (killTarget != null && Kill.Attempt(CursedPlayer, killTarget, realKiller: Player))
                {
                    Logger.Info($"{killTarget.GetNameWithRole()}was killed", "Warlock");
                    Stiffen();
                }
                Player.ResetKillCooldown();
                CursedPlayer = null;
            }
            else if (CursedPlayer != null)
            {
                Player.ResetKillCooldown();
                CursedPlayer = null;
            }
        }
        else
        {
            if (IsCursed)
            {
                IsCursed = false;
                Player.RpcResetAbilityCooldown(sync: true);
            }
        }
    }
    public override void AfterMeetingTasks()
    {
        CursedPlayer = null;
        IsCursed = false;
    }
}