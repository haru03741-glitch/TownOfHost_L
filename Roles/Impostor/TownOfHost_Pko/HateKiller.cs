using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using UnityEngine;

namespace TownOfHostL.Roles.Neutral;

public sealed class HateKiller : RoleBase, IImpostor
{
    // 役職の元: TownOfHost_Pko (TownOfHost-hamo 経由)
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(HateKiller),
            player => new HateKiller(player),
            CustomRoles.HateKiller,
            () => RoleTypes.Impostor,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.Hamo + 127000,
            SetupOptionItem,
            "htk",
            "#ff1919"
        );
    public HateKiller(PlayerControl player) : base(RoleInfo, player)
    {
        currentKillCooldown = OptionKillCooldown.GetFloat();
        MinimumKillCooldown = OptionMinimumKillCool.GetFloat();
        ImpostorVotes = 0;
        selfvote = 0;
    }
    private static OptionItem OptionKillCooldown;
    private static OptionItem OptionDecreaseKillCool;
    private static OptionItem OptionMinimumKillCool;
    private static OptionItem OptionCountImpostorVotes;
    private static OptionItem OptionCountSelfVotes;
    float currentKillCooldown;
    float MinimumKillCooldown;
    static int ImpostorVotes;
    static int selfvote;

    private enum OptionName
    {
        HateKillerDecreaseKillCool,
        HateKillerMinimumKillCool,
        HateKillerCountImpostorVotes,
        HateKillerCountSelfVotes
    }

    public float CalculateKillCooldown() => currentKillCooldown;
    public bool CanUseSabotageButton() => true;
    public bool CanUseImpostorVentButton() => true;

    private static void SetupOptionItem()
    {
        OptionKillCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, new(0, 180, 0.5f), 35f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionDecreaseKillCool = FloatOptionItem.Create(RoleInfo, OptionName.HateKillerDecreaseKillCool, new(0.5f, 180f, 0.5f), 4f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionMinimumKillCool = FloatOptionItem.Create(RoleInfo, OptionName.HateKillerMinimumKillCool, new(0.5f, 180f, 0.5f), 15f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionCountImpostorVotes = BooleanOptionItem.Create(RoleInfo, OptionName.HateKillerCountImpostorVotes, false, false);
        OptionCountSelfVotes = BooleanOptionItem.Create(RoleInfo, OptionName.HateKillerCountSelfVotes, false, false);
    }

    public override void Add()
    {
        currentKillCooldown = OptionKillCooldown.GetFloat();
        ImpostorVotes = 0;
    }

    // 縮むのは 1 ターンだけなので、次の会議の始めに元へ戻す (票が無かった会議・結果の集計を通らない裁決の会議でも戻るように)
    public override void OnStartMeeting() => currentKillCooldown = OptionKillCooldown.GetFloat();
    public override bool VotingResults(ref NetworkedPlayerInfo Exiled, ref bool IsTie, Dictionary<byte, int> vote, byte[] mostVotedPlayers, bool ClearAndExile)
    {
        // 同数の時の特殊な決め方は止めない (票を数えるだけの役職)
        if (!Player.IsAlive()) return false;

        // 自分に入った票のうち、インポスターの票と自分の票を数える (設定で数から外す)
        ImpostorVotes = 0;
        selfvote = 0;
        if (TownOfHostL.Modules.MeetingVoteManager.Instance?.AllVotes is { } allVotes)
        {
            foreach (var data in allVotes.Values)
            {
                if (data.VotedFor != Player.PlayerId) continue;
                if (data.Voter == Player.PlayerId) selfvote += data.NumVotes;
                else if (Utils.GetPlayerById(data.Voter)?.Is(CustomRoleTypes.Impostor) == true) ImpostorVotes += data.NumVotes;
            }
        }

        vote.TryGetValue(Player.PlayerId, out var count);
        if (!OptionCountImpostorVotes.GetBool())
        {
            count = count - ImpostorVotes;
        }
        if (!OptionCountSelfVotes.GetBool())
        {
            count = count - selfvote;
        }

        if (count <= 0) return false;

        float Decrease = count * OptionDecreaseKillCool.GetFloat();
        currentKillCooldown = OptionKillCooldown.GetFloat() - Decrease;

        if (currentKillCooldown < MinimumKillCooldown) currentKillCooldown = MinimumKillCooldown;
        if (currentKillCooldown < 0.1f) currentKillCooldown = 0.1f;

        return false;
    }
    public override void AfterMeetingTasks()
    {
        ImpostorVotes = 0;
        selfvote = 0;
    }

}
