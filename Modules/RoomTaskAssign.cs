

using System.Collections.Generic;

using System.Linq;

using HarmonyLib;

using Hazel;

using TownOfHostL.Roles.AddOns.Crewmate;

using TownOfHostL.Roles.Core;

using TownOfHostL.Roles.Core.Interfaces;

using UnityEngine;



namespace TownOfHostL;



public class RoomTaskAssign

{

    public static Dictionary<byte, RoomTaskAssign> AllRoomTasker = new();

    public byte playerid; public PlayerState Mystate;

    public float timer;

    public int completeroom;

    public SystemTypes? TaskRoom;

    public PlainShipRoom TaskPSR;

    public Vector2 RoomArrow;
    private readonly Core.OwnerMark mark = Core.OwnerMark.Letter("◆", "#ffd54a");



    public RoomTaskAssign(byte playerid)

    {

        this.playerid = playerid;

        timer = 0;

        completeroom = 0;

        TaskRoom = null;

        TaskPSR = null;

        RoomArrow = new Vector2(50, 50);

        Mystate = PlayerState.GetByPlayerId(playerid);

    }



    /// <summary>タスクターンの毎 fixed update で、プレイヤーごとに呼ぶ</summary>
    public static void OnFixedUpdate(PlayerControl player)
    {
        if (AllRoomTasker.Count == 0 || !AllRoomTasker.TryGetValue(player.PlayerId, out var tasker)) return;
        try
        {
            tasker.fixupdate();
            tasker.UpdateMark(player);
        }
        catch (System.Exception ex) { Logger.Exception(ex, nameof(RoomTaskAssign)); }
    }

    // 行き先の印。矢印と同じ所に、本人の画面にだけ出す
    private void UpdateMark(PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost) return;
        bool show = TaskRoom.HasValue && player.IsAlive() && (player.GetRoleClass() as IRoomTasker)?.IsAssignRoomTask() == true;
        mark.Set(player, show ? RoomArrow : null);
    }

    public static void OnStartMeetingAll()
    {
        foreach (var tasker in AllRoomTasker.Values) tasker.OnStartMeeting();
    }

    public void fixupdate()

    {

        if (!AmongUsClient.Instance.AmHost) return;

        if ((Utils.GetPlayerById(playerid)?.GetRoleClass() as IRoomTasker)?.IsAssignRoomTask() is not true) return;



        //TaskRoomがnullの場合、再設定する

        if (!TaskRoom.HasValue)

        {

            ChengeRoom();

        }

        else //ある場合

        {

            if (Mystate.HasSpawned) timer += Time.fixedDeltaTime;

            if (timer <= 0.1f) return; //変わってすぐは処理しない...



            var player = Utils.GetPlayerById(playerid);

            var nowroom = player.GetPlainShipRoom(true);

            if (nowroom == null) return;



            if (TaskRoom == nowroom.RoomId)

            {

                if (timer > 0.5f)

                {

                    Logger.Info($"{TaskRoom}に{player.name}が来たよ", "RoomTaskAssign");

                    TaskRoom = null;

                    TaskPSR = null;

                    completeroom++;

                    timer = 0;

                    RPC.PlaySound(playerid, Sounds.TaskComplete);



                    (player?.GetRoleClass() as IRoomTasker)?.OnComplete(completeroom);
                    GameData.Instance.RecomputeTaskCounts();



                    var ret = true;

                    ret &= Workhorse.OnCompleteTask(player);

                    if (ret)

                    {

                        var taskstate = player.GetPlayerTaskState();

                        if (taskstate.CompletedTasksCount < taskstate.AllTasksCount || !Utils.HasTasks(player.Data))

                        { }

                        else Utils.AddGameLog("Task", string.Format(Translator.GetString("Taskfin"), player.ColoredName()));

                    }

                }

                else

                    Logger.Info($"{TaskRoom}にはもう既にいたから変更するよ", "RoomTaskAssign");

                ChengeRoom();

            }

        }

    }

    void ChengeRoom()

    {

        if ((Utils.GetPlayerById(playerid)?.GetRoleClass() as IRoomTasker)?.IsAssignRoomTask() is not true) return;

        List<PlainShipRoom> rooms = new();

        ShipStatus.Instance.AllRooms.Where(room => room?.RoomId is not null and not SystemTypes.Hallway && room?.RoomId != TaskRoom).Do(r => rooms.Add(r));



        var rand = IRandom.Instance;

        TaskPSR = rooms[rand.Next(0, rooms.Count)];

        if (RoomArrow != Vector2.zero) GetArrow.Remove(playerid, RoomArrow);



        RoomArrow = TaskPSR.transform.position;

        if (GameMap.IsAirship)//矢印が変なところにある場所の応急手当。

        {

            switch (TaskPSR.RoomId)

            {

                case SystemTypes.Brig: RoomArrow = new Vector2(-0.7f, 8.5f); break;

                case SystemTypes.VaultRoom: RoomArrow = new Vector2(-8.9f, 12.2f); break;

                case SystemTypes.Ventilation: RoomArrow = new Vector2(27, -1); break;

            }

        }

        GetArrow.Add(playerid, RoomArrow);

        TaskRoom = TaskPSR.RoomId;



        (Utils.GetPlayerById(playerid)?.GetRoleClass() as IRoomTasker)?.ChangeRoom(TaskPSR);



        Logger.Info($"NextTask : {TaskRoom}", "Walker");

        _ = new LateTask(() => Utils.NotifyRoles(SpecifySeer: Utils.GetPlayerById(playerid)), 0.3f, "RoomTaskAssign_ChangeRoom");

    }







    public string GetLowerText(PlayerControl seer, string colorcode = "#ffffff")

    {

        if (TaskRoom == null || (Utils.GetPlayerById(playerid)?.GetRoleClass() as IRoomTasker)?.IsAssignRoomTask() is not true) return "";

        return $"<{colorcode}>{GetArrow.GetArrows(seer, [RoomArrow])}" +

            $"{string.Format(Translator.GetString("FoxRoomMission"), $"<color=#cccccc><b>{Translator.GetString($"{TaskRoom}")}<b></color>")}</color>";

    }



    public void OnStartMeeting()

    {

        timer = 0;

        TaskRoom = null;

        TaskPSR = null;

        GetArrow.Remove(playerid, RoomArrow);

        RoomArrow = Vector2.zero;

    }

}