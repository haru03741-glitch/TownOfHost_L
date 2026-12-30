using System;
using System.Linq;
using UnityEngine;
using AmongUs.GameOptions;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;

using TownOfHostL.Roles.Core;
using static TownOfHostL.Modules.SelfVoteManager;
using Hazel;
using TownOfHostL.Roles.Core.Interfaces;
using TownOfHostL.Roles.Madmate;

namespace TownOfHostL.Roles.Crewmate;

public sealed class Satellite : PortedRole, ISelfVoter, IGavelUser
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Satellite),
            player => new Satellite(player),
            CustomRoles.Satellite,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.Hamo + 34700,
            SetupOptionItem,
            "Sat",
            "#00e1ff",
            introSound: () => DestroyableSingleton<AutoOpenDoor>.Instance.OpenSound
        );
    public Satellite(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
    }
    private static OptionItem OptionMaximum; static int maximum;
    private static OptionItem OptiontaskCount; static int skillusetaskcount;
    private static OptionItem Option1MeetingMaximum; static int meetingmaximum;
    private static OptionItem OptionAwakening;
    bool IsAwaken;
    int UsedSkillCount;
    int MeetingUsedSkillCount;
    private static Dictionary<byte, LocationData> AllPlayerLocationData = new();
    private static Dictionary<byte, SystemTypes?> SentPlayers = new();
    [TownOfHostL.Attributes.GameModuleInitializer]
    public static void ResetGame()
    {
        AllPlayerLocationData = new();
        SentPlayers = new();
    }
    enum OptionName
    {
        SatelliteCount
    }
    public override void Add()
    {
        maximum = OptionMaximum.GetInt();
        skillusetaskcount = OptiontaskCount.GetInt();
        meetingmaximum = Option1MeetingMaximum.GetInt();
        IsAwaken = OptionAwakening.GetBool() && OptiontaskCount.GetInt() > 0;

        UsedSkillCount = 0;
        MeetingUsedSkillCount = 0;

        foreach (var pc in Main.AllPlayerControls)
        {
            AllPlayerLocationData.TryAdd(pc.PlayerId, new LocationData(pc.PlayerId));
        }
    }

    static void SetupOptionItem()
    {
        OptionMaximum = IntegerOptionItem.Create(RoleInfo, OptionName.SatelliteCount, new(1, 99, 1), 2, false)
            .SetValueFormat(OptionFormat.Times);
        Option1MeetingMaximum = IntegerOptionItem.Create(RoleInfo, GeneralOption.MeetingMaxTime, new(0, 99, 1), 1, false)
            .SetValueFormat(OptionFormat.Times)
            .SetZeroNotation(OptionZeroNotation.Infinity);
        OptiontaskCount = IntegerOptionItem.Create(RoleInfo, GeneralOption.cantaskcount, new(0, 99, 1), 5, false);
        OptionAwakening = BooleanOptionItem.Create(RoleInfo, GeneralOption.AbilityAwakening, false, false);
    }

    class LocationData
    {
        public byte PlayerId;
        public HashSet<SystemTypes> visitedLocations;
        public LocationData(byte playerId)
        {
            PlayerId = playerId;
            visitedLocations = new();
        }
    }

    private bool CanUseAbility => !GameStates.Intro && UsedSkillCount < maximum && MyTaskState.HasCompletedEnoughCountOfTasks(skillusetaskcount);

    public override void OnFixedUpdate(PlayerControl player)
    {
        if (Utils.IsActive(SystemTypes.Comms) || !AmongUsClient.Instance.AmHost || player.IsAlive() is false) return;
        Il2CppReferenceArray<Collider2D> colliders = new((long)45);
        foreach (var room in ShipStatus.Instance.AllRooms)
        {
            var roomId = room.RoomId;
            if (room.roomArea == null) continue;

            ContactFilter2D filter = new()
            {
                useLayerMask = true,
                layerMask = Constants.LivingPlayersOnlyMask,
                useTriggers = true,
            };
            var numColliders = room.roomArea.OverlapCollider(filter, colliders);

            for (var i = 0; i < numColliders; i++)
            {
                var collider = colliders[i];
                if (!collider.isTrigger && !collider.CompareTag("DeadBody"))
                {
                    var playerControl = collider.GetComponent<PlayerControl>();
                    if (playerControl.IsAlive() && playerControl.GetPlayerState().HasSpawned)
                    {
                        var locationData = AllPlayerLocationData[playerControl.PlayerId];
                        locationData.visitedLocations.Add(roomId);
                    }
                }
            }
        }
    }
    bool ISelfVoter.CanUseVoted() => Canuseability() && !IsAwaken && CanUseAbility && (MeetingUsedSkillCount < meetingmaximum || meetingmaximum == 0);
    GavelState IGavelUser.Gavel => new(((ISelfVoter)this).CanUseVoted(), skillusetaskcount, maximum - UsedSkillCount, meetingmaximum != 0 && MeetingUsedSkillCount >= meetingmaximum);
    public override bool CheckAnyVote(byte votedForId, PlayerControl voter)
    {
        if (Is(voter) && !IsAwaken && CanUseAbility && (MeetingUsedSkillCount < meetingmaximum || meetingmaximum == 0))
        {
            if (CheckSelfVoteMode(Player, votedForId, out var status))
            {
                switch (status)
                {
                    case VoteStatus.Self:
                        Utils.SendMessage(string.Format(GetString("SkillMode"), GetString("Mode.CrewSatellite"), GetString("Vote.CrewSatellite")) + GetString("VoteSkillMode"), Player.PlayerId);
                        break;
                    case VoteStatus.Skip:
                        Utils.SendMessage(GetString("VoteSkillFin"), Player.PlayerId);
                        break;
                    case VoteStatus.Vote:
                        UseAbility(votedForId);
                        break;
                }
                SetMode(Player, status is VoteStatus.Self);
                return false;
            }
        }
        return true;
    }

    public void UseAbility(byte votedForId)
    {
        var target = Utils.GetPlayerById(votedForId);
        if (target.GetRoleClass() is MadPsycho ms)
        {
            ms.Psycho(Player, 1, true);
            return;
        }
        if (Utils.IsActive(SystemTypes.Comms))
        {
            Utils.SendMessage(string.Format(GetString("SatelliteModeInfoFall") + string.Format(GetString("EvilSateliteSkillInfo3"), maximum - UsedSkillCount), Player.PlayerId, $"<{RoleInfo.RoleColorCode}>{string.Format(GetString("SatelliteTitle"), votedForId.ColoredName())}"), Player.PlayerId);
            return;
        }

        var systemTypes = SentPlayers.TryGetValue(votedForId, out var sentdata) ? sentdata : null;

        if (systemTypes != null)
        {
            Utils.SendMessage(string.Format(GetString("SatelliteModeInfoAgain"), votedForId.ColoredName(), GetString($"{systemTypes}")) + string.Format(GetString("EvilSateliteSkillInfo3"), maximum - UsedSkillCount), Player.PlayerId, $"<{RoleInfo.RoleColorCode}>{string.Format(GetString("SatelliteTitle"), votedForId.ColoredName())}");
            return;
        }

        if (AllPlayerLocationData.TryGetValue(votedForId, out var locationData))
        {
            systemTypes = locationData.visitedLocations.OrderBy(x => Guid.NewGuid()).FirstOrDefault();
            SentPlayers.Add(votedForId, systemTypes);
            UsedSkillCount++;
            MeetingUsedSkillCount++;
        }

        Logger.Info($"{Player.Data.PlainName()} => {Utils.GetPlayerInfoById(votedForId).PlainName()} $({systemTypes}) , {maximum - UsedSkillCount} / {meetingmaximum - MeetingUsedSkillCount}", "Satellite");
        Utils.SendMessage(string.Format(GetString("SatelliteModeInfo"), votedForId.ColoredName(), GetString($"{systemTypes}")) + string.Format(GetString("EvilSateliteSkillInfo3"), maximum - UsedSkillCount), Player.PlayerId, $"<{RoleInfo.RoleColorCode}>{string.Format(GetString("SatelliteTitle"), votedForId.ColoredName())}");
    }

    public override string GetProgressText(bool comms = false) => $" <{RoleInfo.RoleColorCode}>({maximum - UsedSkillCount})</color>";
    public override void AfterMeetingTasks()
    {
        SentPlayers.Clear();
        MeetingUsedSkillCount = 0;
        foreach (var locationData in AllPlayerLocationData.Values)
        {
            locationData.visitedLocations.Clear();
        }
    }
    public override CustomRoles Misidentify() => IsAwaken ? CustomRoles.Crewmate : CustomRoles.NotAssigned;
    public override bool OnCompleteTask()
    {
        if (MyTaskState.HasCompletedEnoughCountOfTasks(skillusetaskcount))
        {
            if (IsAwaken)
            {
                SendRoleInfoNextMeeting(Player.PlayerId);
            }
            IsAwaken = false;
        }
        return true;
    }

    public override void CheckWinner(GameOverReason reason)
    {
    }
}
