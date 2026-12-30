using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using UnityEngine;

using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using Hazel;

namespace TownOfHostL.Roles.Crewmate
{
    public sealed class NiceLogger : PortedRole, IKiller, IUsePhantomButton
    {
        public static readonly SimpleRoleInfo RoleInfo =
            SimpleRoleInfo.Create(
                typeof(NiceLogger),
                player => new NiceLogger(player),
                CustomRoles.NiceLogger,
                () => RoleTypes.Phantom,
                CustomRoleTypes.Crewmate,
                (int)Options.offsetId.Hamo + 33500,
                SetupOptionItem,
                "NL",
                "#4a5c59",
                true
            );
        public NiceLogger(PlayerControl player)
        : base(
            RoleInfo,
            player
        )
        {
            Holdings.SubscribeShared(CustomRoleManager.OnFixedUpdateOthers, OnFixedUpdateOthers);
        }
        static OptionItem OptionCoolTime;
        bool Taskmode;
        float Cooltime;
        string SetRoom;
        Vector2 LogPos;
        Dictionary<int, PlayerControl> Log = new();
        static HashSet<NiceLogger> NiceLoggers = new();
        int l1count;
        List<int> n1count;
        enum Option
        {
            NiceLoggerCoolTime
        }
        public override void Add()
        {
            Taskmode = false;
            LogPos = new(999f, 999f);
            Log.Clear();
            Cooltime = 0f;
            SetRoom = "";
            l1count = 0;
            n1count = new();

            NiceLoggers.Add(this);
        }
        public override void OnDestroy() => NiceLoggers.Remove(this);
        private static void SetupOptionItem()
        {
            OptionCoolTime = FloatOptionItem.Create(RoleInfo, Option.NiceLoggerCoolTime, new(0.5f, 60f, 0.5f), 3f, false).SetValueFormat(OptionFormat.Seconds);
        }
        public bool CanUseImpostorVentButton() => false;
        public bool CanUseSabotageButton() => false;
        public bool CanUseKillButton() => false;
        public override bool CanUseAbilityButton() => !Taskmode;
        public float CalculateKillCooldown() => 0f;
        public override void ApplyGameOptions(IGameOptions opt)
        {
            opt.SetVision(false);
            AURoleOptions.PhantomCooldown = 0.0001f;
        }
        public void OnClick(ref bool AdjustKillCooldown, ref bool? ResetCooldown)
        {
            AdjustKillCooldown = false;
            ResetCooldown = null;
            Dictionary<OpenableDoor, float> Distance = new();
            Vector2 position = Player.transform.position;
            foreach (var door in ShipStatus.Instance.AllDoors)
            {
                Distance.Add(door, Vector2.Distance(position, door.transform.position));
            }

            var logdoor = Distance.OrderByDescending(x => x.Value).LastOrDefault();

            LogPos = logdoor.Key.transform.position;
            Cooltime = 0;
            SetRoom = GetString($"{logdoor.Key.Room}");
            n1count.Add(logdoor.Key.Id);

            if (AmongUsClient.Instance.AmHost)
            {
                foreach (var pc in Main.AllPlayerControls)
                {
                    Player.RpcSetRoleDesync(RoleTypes.Crewmate, pc.GetClientId());
                }
                Taskmode = true;
            }
            After(() => Utils.NotifyRoles(SpecifySeer: Player), 0.2f, $"NiceLogger Set : {SetRoom} ");
        }
        public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
        {
            seen ??= seer;

            if (seen != seer) return "";
            if (isForMeeting) return "";

            if (Taskmode) return "";
            if (!Player.IsAlive()) return "";

            var setinfo = "";
            if (!isForHud) setinfo = "<size=50%>";
            return setinfo + GetString("NiceLoggerLower") + (setinfo == "" ? "" : "</size>");
        }
        public override void OnStartMeeting()
        {
            if (!AmongUsClient.Instance.AmHost) return;
            if (Player.IsAlive() && LogPos != new Vector2(999f, 999f))
            {
                foreach (var pc in Main.AllPlayerControls)
                    Player.RpcSetRoleDesync(RoleTypes.Crewmate, pc.GetClientId());

                string Send = "<size=70%>";
                if (Log.Count != 0)
                    foreach (var log in Log.Values)
                    {
                        Send += string.Format(GetString("NiceLoggerAbility"), log.ColoredName(), SetRoom);
                    }
                else Send += string.Format(GetString("NiceLoggerAbility2"), SetRoom);

                After(() => Utils.SendMessage(Send, Player.PlayerId, Utils.ColorString(Utils.GetRoleColor(CustomRoles.NiceLogger), GetString("NiceLoggerTitle"))), 4f, "NiceLoggerSned");
                RoleHooks.MeetingStartMessages.Add((Player.PlayerId, Send, Utils.ColorString(Utils.GetRoleColor(CustomRoles.NiceLogger), GetString("NiceLoggerTitle"))));
            }
        }
        public override void AfterMeetingTasks()
        {
            Log.Clear();
            LogPos = new(999f, 999f);
            Taskmode = !Player.IsAlive();
        }

        public override RoleTypes? AfterMeetingRole => RoleTypes.Phantom;
        public override bool CanTask() => Taskmode;
        public override void OnFixedUpdate(PlayerControl player)
        {
            if (!player.IsAlive())
            {
                if (Taskmode is false) Taskmode = true;
                return;
            }
            if (!AmongUsClient.Instance.AmHost) return;
            Cooltime += Time.fixedDeltaTime;
        }
        public static void OnFixedUpdateOthers(PlayerControl player)
        {
            if (!AmongUsClient.Instance.AmHost) return;
            if (!player.IsAlive()) return;

            foreach (var logger in NiceLoggers)
            {
                if (!logger.Taskmode) continue;
                if (logger.LogPos.x == 999f) continue;

                var playerpos = player.transform.position;
                float targetDistance = Vector2.Distance(logger.LogPos, playerpos);
                if (targetDistance <= 0.5f && player.BodyCanMove())
                {
                    if (OptionCoolTime.GetFloat() <= logger.Cooltime)
                    {
                        logger.Log.Add(logger.Log.Count, player);
                        logger.Cooltime = 0f;
                        logger.l1count++;
                    }
                }
            }
        }
        public override string GetAbilityButtonText() => GetString("NiceLogger_Ability");

        public override void CheckWinner(GameOverReason reason)
        {
        }
    }
}
