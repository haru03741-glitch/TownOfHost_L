using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using TownOfHostL.Roles.Core;
using UnityEngine;

namespace TownOfHostL.Modules;

public static class AdminProvider
{
    /// <summary>
    /// 実行された時点でのアドミン情報を取得する
    /// </summary>
    /// <param name="viewer">見る本人。インポスターの数に入れない (他のインポスターの位置を知るため)</param>
    /// <returns>Key: 部屋のSystemType, Value: <see cref="AdminEntry"/>で，Key順にソートされた辞書</returns>
    public static SortedDictionary<SystemTypes, AdminEntry> CalculateAdmin(PlayerControl viewer = null)
    {
        SortedDictionary<SystemTypes, AdminEntry> allAdmins = new();
        // 既にカウントされた人のPlayerIdを格納する
        // これに追加しようとしたときにfalseが返ってきたらカウントしないようにすることで，各プレイヤーが1回しかカウントされないようになっている
        HashSet<int> countedPlayers = new(15);
        // 検出された当たり判定の格納用に使い回す配列 変換時の負荷を回避するためIl2CppReferenceArrayで扱う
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
            // 通路か当たり判定がないなら何もしない
            if (roomId == SystemTypes.Hallway || room.roomArea == null)
            {
                continue;
            }
            // 検出された当たり判定の数 検出された当たり判定はここでcollidersに格納される
            var numColliders = room.roomArea.OverlapCollider(filter, colliders);
            var totalPlayers = 0;
            var numDeadBodies = 0;
            var numImpostors = 0;

            for (var i = 0; i < numColliders; i++)
            {
                var collider = colliders[i];
                // おにくの場合
                if (collider.CompareTag("DeadBody"))
                {
                    var deadBody = collider.GetComponent<DeadBody>();
                    if (deadBody != null && countedPlayers.Add(deadBody.ParentId))
                    {
                        totalPlayers++;
                        numDeadBodies++;
                        // インポスターの死体だった場合
                        if (Utils.GetPlayerById(deadBody.ParentId)?.Is(CustomRoleTypes.Impostor) == true)
                        {
                            numImpostors++;
                        }
                    }
                }
                // 生きてる場合
                else if (!collider.isTrigger)
                {
                    var playerControl = collider.GetComponent<PlayerControl>();
                    if (playerControl.IsAlive() && countedPlayers.Add(playerControl.PlayerId))
                    {
                        totalPlayers++;
                        // インポスターだった場合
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
