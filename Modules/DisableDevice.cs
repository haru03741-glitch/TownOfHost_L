using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Crewmate;

namespace TownOfHostL
{
    //参考元 : https://github.com/ykundesu/SuperNewRoles/blob/master/SuperNewRoles/Mode/SuperHostRoles/BlockTool.cs
    class DisableDevice
    {
        
        public static bool DoDisable
        {
            get
            {
                try
                {
                    if (Main.NormalOptions == null) return false;

                    var map = GameMap.Base;
                    bool byMap =
                        (map == MapNames.Skeld && (Options.DisableDevices_Skeld?.GetBool() ?? false)) ||
                        (map == MapNames.MiraHQ && (Options.DisableDevices_MiraHQ?.GetBool() ?? false)) ||
                        (map == MapNames.Polus && (Options.DisableDevices_Polus?.GetBool() ?? false)) ||
                        (map == MapNames.Airship && (Options.DisableDevices_Airship?.GetBool() ?? false)) ||
                        (map == MapNames.Fungle && (Options.DisableDevices_Fungle?.GetBool() ?? false));

                    return byMap || IsPoorEnableSafe() || Modules.DeviceTimer.IsActive;
                }
                catch (Exception ex)
                {
                    Logger.Warn($"DoDisable getter failed: {ex.Message}", "DisableDevice");
                    return false;
                }
            }
        }

        private static readonly List<byte> DesyncComms = new();
        private static readonly Dictionary<byte, float> LastCommsSent = new();
        private static int frame = 0;

        // 前の試合で装置の前にいたまま終わった人の印を、次の試合 (番号を使い回す) へ持ち越さない
        [Attributes.GameModuleInitializer]
        public static void Init()
        {
            DesyncComms.Clear();
            LastCommsSent.Clear();
        }
        // スケルドの位置は反転前の船で測った物。使う時は Pos で今のマップの位置にする
        public static readonly Dictionary<string, Vector2> DevicePos = new()
        {
            ["SkeldAdmin"] = new(3.48f, -8.62f),
            ["SkeldCamera"] = new(-13.06f, -2.45f),
            ["MiraHQAdmin"] = new(21.02f, 19.09f),
            ["MiraHQDoorLog"] = new(16.22f, 5.82f),
            ["PolusLeftAdmin"] = new(22.80f, -21.52f),
            ["PolusRightAdmin"] = new(24.66f, -21.52f),
            ["PolusCamera"] = new(2.96f, -12.74f),
            ["PolusVital"] = new(26.70f, -15.94f),
            ["AirshipCockpitAdmin"] = new(-22.32f, 0.91f),
            ["AirshipRecordsAdmin"] = new(19.89f, 12.60f),
            ["AirshipCamera"] = new(8.10f, -9.63f),
            ["AirshipVital"] = new(25.24f, -7.94f),
            ["FungleVital"] = new(-2.765f, -9.819f),
            ["FungleTelescope"] = new(6.3f, 0.9f)
        };

        /// <summary>装置の位置 (反転スケルドでは鏡に映した位置)</summary>
        public static Vector2 Pos(string name) => GameMap.Fix(DevicePos[name]);

        public static float UsableDistance()
        {
            if (Main.NormalOptions == null) return 0f;

            return GameMap.Base switch
            {
                MapNames.Skeld => 1.8f,
                MapNames.MiraHQ => 2.4f,
                MapNames.Polus => 1.8f,
                MapNames.Airship => 1.8f,
                MapNames.Fungle => 1.8f,
                _ => 0.0f
            };
        }

        /// <summary>機器の無効化の除外の条件 (陣営・タスクを終えたクルー・誰かが死んだ後) に当たる。客の判定とホストの手元の判定で同じ物を使う</summary>
        public static bool IgnoredByConditions(PlayerControl pc)
            => ((Options.DisableDevicesIgnoreImpostors?.GetBool() ?? false) && pc.Is(CustomRoleTypes.Impostor))
            || ((Options.DisableDevicesIgnoreMadmates?.GetBool() ?? false) && pc.Is(CustomRoleTypes.Madmate))
            || ((Options.DisableDevicesIgnoreNeutrals?.GetBool() ?? false) && pc.Is(CustomRoleTypes.Neutral))
            || HamoDevices.CrewIgnored(pc)
            || ((Options.DisableDevicesIgnoreAfterAnyoneDied?.GetBool() ?? false) && GameStates.AlreadyDied);

        public static bool IsInfoPoor(PlayerControl pc)
        {
            // 抜けた直後の破棄済みの PlayerControl でも止まらないように
            try { return Core.PlayerTraits.IsInfoPoor(pc); }
            catch { return false; }
        }

        public static bool IsPoorEnableSafe()
        {
            if (Roles.Ghost.DemonicCrusher.Active) return true;
            try
            {
                var list = Main.AllAlivePlayerControls; // 型名で直接参照
                if (list == null) return false;
                foreach (var pc in list)
                {
                    if (IsInfoPoor(pc)) return true;
                }
                return false;
            }
            catch
            {
                return false;
            }
        }

        public static bool IsPoorEnable() => IsPoorEnableSafe();

        public static void FixedUpdate()
        {
            frame = frame == 3 ? 0 : ++frame;
            if (frame != 0) return;

            // 止めていた装置が使えるようになった人の画面は、止めが全部外れた後もここで戻す
            if (!DoDisable && DesyncComms.Count == 0) return;

            var allPlayers = Main.AllPlayerControls; // 型名で直接参照
            if (allPlayers == null) return;

            foreach (var pc in allPlayers)
            {
                bool crushed = Roles.Ghost.DemonicCrusher.Active;
                bool PcIsPoor = crushed || IsInfoPoor(pc);

                try
                {
                    bool doComms = false;
                    Vector2 PlayerPos = pc.GetTruePosition();
                    bool ignore = !crushed && IgnoredByConditions(pc);

                    // 使える時間の上限 (ホストも数える。ホストの画面は DeviceTimer が閉じる)
                    bool timeUp = !ignore && Modules.DeviceTimer.Track(pc, PlayerPos);
                    if (pc == PlayerControl.LocalPlayer/*pc.IsModClient()*/) continue;

                    if (pc.IsAlive() && !Utils.IsActive(SystemTypes.Comms))
                    {
                        doComms |= timeUp;
                        switch (GameMap.Base)
                        {
                            case MapNames.Skeld:
                                if ((Options.DisableAdmin_Skeld?.GetBool() ?? false) || PcIsPoor)
                                    doComms |= Vector2.Distance(PlayerPos, Pos("SkeldAdmin")) <= UsableDistance();
                                if ((Options.DisableCamera_Skeld?.GetBool() ?? false) || PcIsPoor)
                                    doComms |= Vector2.Distance(PlayerPos, Pos("SkeldCamera")) <= UsableDistance();
                                break;
                            case MapNames.MiraHQ:
                                if ((Options.DisableAdmin_MiraHQ?.GetBool() ?? false) || PcIsPoor)
                                    doComms |= Vector2.Distance(PlayerPos, Pos("MiraHQAdmin")) <= UsableDistance();
                                if ((Options.DisableDoorLog_MiraHQ?.GetBool() ?? false) || PcIsPoor)
                                    doComms |= Vector2.Distance(PlayerPos, Pos("MiraHQDoorLog")) <= UsableDistance();
                                break;
                            case MapNames.Polus:
                                if ((Options.DisableAdmin_Polus?.GetBool() ?? false) || PcIsPoor)
                                {
                                    doComms |= Vector2.Distance(PlayerPos, Pos("PolusLeftAdmin")) <= UsableDistance();
                                    doComms |= Vector2.Distance(PlayerPos, Pos("PolusRightAdmin")) <= UsableDistance();
                                }
                                if ((Options.DisableCamera_Polus?.GetBool() ?? false) || PcIsPoor)
                                    doComms |= Vector2.Distance(PlayerPos, Pos("PolusCamera")) <= UsableDistance();
                                if ((Options.DisableVital_Polus?.GetBool() ?? false) || PcIsPoor)
                                    doComms |= Vector2.Distance(PlayerPos, Pos("PolusVital")) <= UsableDistance();
                                break;
                            case MapNames.Airship:
                                if ((Options.DisableCockpitAdmin_Airship?.GetBool() ?? false) || PcIsPoor)
                                    doComms |= Vector2.Distance(PlayerPos, Pos("AirshipCockpitAdmin")) <= UsableDistance();
                                if ((Options.DisableRecordsAdmin_Airship?.GetBool() ?? false) || PcIsPoor)
                                    doComms |= Vector2.Distance(PlayerPos, Pos("AirshipRecordsAdmin")) <= UsableDistance();
                                if ((Options.DisableCamera_Airship?.GetBool() ?? false) || PcIsPoor)
                                    doComms |= Vector2.Distance(PlayerPos, Pos("AirshipCamera")) <= UsableDistance();
                                if ((Options.DisableVital_Airship?.GetBool() ?? false) || PcIsPoor)
                                    doComms |= Vector2.Distance(PlayerPos, Pos("AirshipVital")) <= UsableDistance();
                                break;
                            case MapNames.Fungle:
                                if ((Options.DisableVital_Fungle?.GetBool() ?? false) || PcIsPoor)
                                    doComms |= Vector2.Distance(PlayerPos, Pos("FungleVital")) <= UsableDistance();
                                break;
                        }
                    }
                    doComms &= !ignore;
                    if (pc.IsAlive() && !Utils.IsActive(SystemTypes.Comms)) doComms |= HamoDevices.NearRecords(PlayerPos);
                    if (doComms && !pc.inVent && GameStates.IsInTask)
                    {
                        // 入った時に送り、居続ける間は 1 秒ごとの再送だけにする (4 フレームごとに送ると同種 Reliable の連射になる)
                        bool entered = !DesyncComms.Contains(pc.PlayerId);
                        if (entered)
                            DesyncComms.Add(pc.PlayerId);

                        if (entered || !LastCommsSent.TryGetValue(pc.PlayerId, out var last) || Time.time - last >= 1f)
                        {
                            LastCommsSent[pc.PlayerId] = Time.time;
                            pc.RpcDesyncUpdateSystem(SystemTypes.Comms, 128);
                        }
                    }
                    else if (!Utils.IsActive(SystemTypes.Comms) && DesyncComms.Contains(pc.PlayerId))
                    {
                        DesyncComms.Remove(pc.PlayerId);
                        pc.RpcDesyncUpdateSystem(SystemTypes.Comms, 16);

                        if (GameMap.Base is MapNames.MiraHQ or MapNames.Fungle)
                            pc.RpcDesyncUpdateSystem(SystemTypes.Comms, 17);
                    }
                }
                catch (Exception ex)
                {
                    Logger.Exception(ex, "DisableDevice");
                }
            }
        }
    }

    [HarmonyPatch(typeof(ShipStatus), nameof(ShipStatus.Start))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    public class RemoveDisableDevicesPatch
    {
        public static void Postfix()
        {
            if (!DisableDevice.DoDisable) return;
            UpdateDisableDevices();
        }

        public static void UpdateDisableDevices(bool force = false)
        {
            var player = PlayerControl.LocalPlayer;
            if (player == null) return;

            bool crushed = Roles.Ghost.DemonicCrusher.Active;
            bool PcIsPoor = crushed || DisableDevice.IsInfoPoor(player);

            bool ignore = player.GetCustomRole().IsSpectator() ||
                !player.IsAlive() ||
                (!crushed && DisableDevice.IgnoredByConditions(player));
            bool Off(OptionItem option) => (option?.GetBool() ?? false) || PcIsPoor;

            var admins = GameObject.FindObjectsOfType<MapConsole>(true);
            var consoles = GameObject.FindObjectsOfType<SystemConsole>(true);
            if (admins == null || consoles == null) return;

            switch (GameMap.Base)
            {
                case MapNames.Skeld:
                    if (force || Off(Options.DisableAdmin_Skeld))
                    {
                        if (admins.Length > 0)
                            admins[0].gameObject.GetComponent<CircleCollider2D>().enabled = ignore || !Off(Options.DisableAdmin_Skeld);
                    }
                    if (force || Off(Options.DisableCamera_Skeld))
                        consoles.DoIf(x => x.name == "SurvConsole", x => x.gameObject.GetComponent<PolygonCollider2D>().enabled = ignore || !Off(Options.DisableCamera_Skeld));
                    break;
                case MapNames.MiraHQ:
                    if (force || Off(Options.DisableAdmin_MiraHQ))
                    {
                        if (admins.Length > 0)
                            admins[0].gameObject.GetComponent<CircleCollider2D>().enabled = ignore || !Off(Options.DisableAdmin_MiraHQ);
                    }
                    if (force || Off(Options.DisableDoorLog_MiraHQ))
                        consoles.DoIf(x => x.name == "SurvLogConsole", x => x.gameObject.GetComponent<BoxCollider2D>().enabled = ignore || !Off(Options.DisableDoorLog_MiraHQ));
                    break;
                case MapNames.Polus:
                    if (force || Off(Options.DisableAdmin_Polus))
                        admins.Do(x => x.gameObject.GetComponent<BoxCollider2D>().enabled = ignore || !Off(Options.DisableAdmin_Polus));
                    if (force || Off(Options.DisableCamera_Polus))
                        consoles.DoIf(x => x.name == "Surv_Panel", x => x.gameObject.GetComponent<BoxCollider2D>().enabled = ignore || !Off(Options.DisableCamera_Polus));
                    if (force || Off(Options.DisableVital_Polus))
                        consoles.DoIf(x => x.name == "panel_vitals", x => x.gameObject.GetComponent<BoxCollider2D>().enabled = ignore || !Off(Options.DisableVital_Polus));
                    break;
                case MapNames.Airship:
                    admins.Do(x =>
                    {
                        if ((force || Off(Options.DisableCockpitAdmin_Airship)) && x.name == "panel_cockpit_map")
                            x.gameObject.GetComponent<BoxCollider2D>().enabled = ignore || !Off(Options.DisableCockpitAdmin_Airship);
                        if ((force || Off(Options.DisableRecordsAdmin_Airship)) && x.name == "records_admin_map")
                            x.gameObject.GetComponent<BoxCollider2D>().enabled = ignore && !HamoDevices.ForceRecords || (!Off(Options.DisableRecordsAdmin_Airship) && !HamoDevices.ForceRecords);
                    });
                    if (force || Off(Options.DisableCamera_Airship))
                        consoles.DoIf(x => x.name == "task_cams", x => x.gameObject.GetComponent<BoxCollider2D>().enabled = ignore || !Off(Options.DisableCamera_Airship));
                    if (force || Off(Options.DisableVital_Airship))
                        consoles.DoIf(x => x.name == "panel_vitals", x => x.gameObject.GetComponent<CircleCollider2D>().enabled = ignore || !Off(Options.DisableVital_Airship));
                    break;
                case MapNames.Fungle:
                    if (force || Off(Options.DisableVital_Fungle))
                        consoles.DoIf(x => x.name == "VitalsConsole", x => x.GetComponent<Collider2D>().enabled = ignore || !Off(Options.DisableVital_Fungle));
                    break;
            }
        }
    }
}