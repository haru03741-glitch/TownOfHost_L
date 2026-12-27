using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using TownOfHostL.Roles.Core;
using UnityEngine;

namespace TownOfHostL.Modules;

public static class AdminProvider
{
    public static SortedDictionary<SystemTypes, AdminEntry> CalculateAdmin(PlayerControl viewer = null)
    {
        SortedDictionary<SystemTypes, AdminEntry> allAdmins = new();
        HashSet<int> countedPlayers = new(15);
        Il2CppReferenceArray<Collider2D> colliders = new((long)45);
        ContactFilter2D filter = new()
        {
            useLayerMask = true,
            layerMask = Constants.LivingPlayersOnlyMask,
            useTriggers = true,
        };

        foreach (var room in ShipStatus.Instance.AllRooms)
        {
            var roomId = room.RoomId;
            if (roomId == SystemTypes.Hallway || room.roomArea == null)
            {
                continue;
            }
            var numColliders = room.roomArea.OverlapCollider(filter, colliders);
            var totalPlayers = 0;
            var numDeadBodies = 0;
            var numImpostors = 0;

            for (var i = 0; i < numColliders; i++)
            {
                var collider = colliders[i];
                if (collider.CompareTag("DeadBody"))
                {
                    var deadBody = collider.GetComponent<DeadBody>();
                    if (deadBody != null && countedPlayers.Add(deadBody.ParentId))
                    {
                        totalPlayers++;
                        numDeadBodies++;
                        if (Utils.GetPlayerById(deadBody.ParentId)?.Is(CustomRoleTypes.Impostor) == true)
                        {
                            numImpostors++;
                        }
                    }
                }
                else if (!collider.isTrigger)
                {
                    var playerControl = collider.GetComponent<PlayerControl>();
                    if (playerControl.IsAlive() && countedPlayers.Add(playerControl.PlayerId))
                    {
                        totalPlayers++;
                        if (playerControl.PlayerId != viewer?.PlayerId && playerControl.Is(CustomRoleTypes.Impostor))
                        {
                            numImpostors++;
                        }
                    }
                }
            }

            allAdmins[roomId] = new()
            {
                Room = roomId,
                TotalPlayers = totalPlayers,
                NumDeadBodies = numDeadBodies,
                NumImpostors = numImpostors,
            };
        }
        return allAdmins;
    }

    public readonly record struct AdminEntry
    {
        public SystemTypes Room { get; init; }
        public int TotalPlayers { get; init; }
        public int NumDeadBodies { get; init; }
        public int NumImpostors { get; init; }
    }
}
