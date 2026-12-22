using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TownOfHostL.Attributes;

namespace TownOfHostL
{
    static class VentSelect
    {
        public static List<byte> PlayerIdList = new();

        public static Dictionary<byte, float> StandbyTimer = new();
        public static Dictionary<byte, byte> SelectTarget = new();
        public static Dictionary<byte, Action> SelectedAction = new();
        public static Dictionary<byte, int> NowSelectNumber = new();

        [GameModuleInitializer]
        public static void Init()
        {
            PlayerIdList = new();
            StandbyTimer = new();
            SelectTarget = new();
            SelectedAction = new();
            NowSelectNumber = new();
        }

        public static void OnFixedUpdate(PlayerControl player)
        {
            if (!GameStates.IsInTask)
            {
                StandbyTimer.Clear();
                SelectTarget.Clear();
                NowSelectNumber.Clear();
                SelectedAction.Clear();
                return;
            }

            var playerId = player.PlayerId;
            if (!StandbyTimer.ContainsKey(playerId)) return;

            StandbyTimer[playerId] -= Time.fixedDeltaTime;
            if (StandbyTimer[playerId] <= 0)   //ガードプレイヤー確定、処理開始
            {
                Logger.Info($"{Main.AllPlayerNames[playerId]} DoVentSelect", "VentSelect");
                SelectedAction[playerId]();

                player.RpcProtectedMurderPlayer(); //設定完了のパリン

                StandbyTimer.Remove(playerId);
                SelectTarget.Remove(playerId);
                NowSelectNumber.Remove(playerId);
                SelectedAction.Remove(playerId);

                Utils.NotifyRoles(SpecifySeer: player);
            }
        }
    }
}