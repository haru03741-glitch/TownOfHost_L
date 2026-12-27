using Hazel;
using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using UnityEngine;

using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using TownOfHostL.Roles.Crewmate;

namespace TownOfHostL.Roles.Neutral
{
    public sealed class BakeCat : PortedRole, IAdditionalWinner, IKiller, ISchrodingerCatOwner
    {
        public static readonly SimpleRoleInfo RoleInfo =
            SimpleRoleInfo.Create(
                typeof(BakeCat),
                player => new BakeCat(player),
                CustomRoles.BakeCat,
                () => RoleTypes.Crewmate,
                CustomRoleTypes.Neutral,
                (int)Options.offsetId.Hamo + 50200,
                SetupOptionItem,
                "bk",
                "#ededc7",
                true,
                countType: CountTypes.Crew
            );
        public BakeCat(PlayerControl player)
        : base(
            RoleInfo,
            player,
            () => HasTask.ForRecompute
        )
        {
            IsMisidentify = OptionMisidentify.GetBool();
            CanKill = false;
            Killer = null;
        }
        public bool CanKill;
        private static OptionItem OptionKillCooldown;
        public static OptionItem OptionCanVent;
        public static OptionItem OptionCanUseSabotage;
        public static OptionItem OptionHasImpostorVision;
        public static OptionItem OptionDieKiller;
        public static OptionItem OptionDieKillerTIme;
        private static OptionItem OptionMisidentify; static bool IsMisidentify;
        static OptionItem OptionShowRoleNameToKiller;
        static OptionItem OptionShowRoleNameToKillerTeam;
        static OptionItem OptionCountChenge;
        static OptionItem OptionCanSeeKillableTeammate;
        PlayerControl Killer;
        byte KillerId = byte.MaxValue;
        readonly HashSet<byte> RoleNameSeerIds = [];
        /// <summary>
        /// 自分をキルしてきた人のロール
        /// </summary>
        private ISchrodingerCatOwner owner = null;
        private SchrodingerCat.TeamType _team = SchrodingerCat.TeamType.None;
        public SchrodingerCat.TeamType SchrodingerCatChangeTo => Team;

        /// <summary>
        /// 現在の所属陣営<br/>
        /// 変更する際は特段の事情がない限り<see cref="RpcSetTeam"/>を使ってください
        /// </summary>
        public SchrodingerCat.TeamType Team
        {
            get => _team;
            private set
            {
                logger.Info($"{Player.GetRealName()}の陣営を{value}に変更");

                _team = value;
            }
        }
        public override bool? KillsAsNeutral => Team != SchrodingerCat.TeamType.None;
        public Color DisplayRoleColor => GetCatColor(Team);
        private static LogHandler logger = Logger.Handler(nameof(BakeCat));
        enum Op
        {
            BakeCatDieKiller,
            BakeCatDieKillerTime,
            BakeCatShowRoleNameToKiller,
            BakeCatShowRoleNameToKillerTeam,
            BakeCatCountChenge,
            SchrodingerCatCanSeeKillableTeammate
            , BakeCatMisidentify
        }
        public static void SetupOptionItem()
        {
            OptionKillCooldown = FloatOptionItem.Create(RoleInfo, GeneralOption.KillCooldown, new(0f, 180f, 0.5f), 30f, false)
                .SetValueFormat(OptionFormat.Seconds);
            OptionCanVent = BooleanOptionItem.Create(RoleInfo, GeneralOption.CanVent, true, false);
            OptionCanUseSabotage = BooleanOptionItem.Create(RoleInfo, GeneralOption.CanUseSabotage, false, false);
            OptionHasImpostorVision = BooleanOptionItem.Create(RoleInfo, GeneralOption.ImpostorVision, true, false);
            OptionDieKiller = BooleanOptionItem.Create(RoleInfo, Op.BakeCatDieKiller, true, false);
            OptionDieKillerTIme = FloatOptionItem.Create(RoleInfo, Op.BakeCatDieKillerTime, new(0, 180, 1), 1, false, OptionDieKiller).SetValueFormat(OptionFormat.Seconds);
            OptionCountChenge = BooleanOptionItem.Create(RoleInfo, Op.BakeCatCountChenge, false, false);
            OptionCanSeeKillableTeammate = BooleanOptionItem.Create(RoleInfo, Op.SchrodingerCatCanSeeKillableTeammate, false, false);
            OptionShowRoleNameToKiller = BooleanOptionItem.Create(RoleInfo, Op.BakeCatShowRoleNameToKiller, true, false);
            OptionShowRoleNameToKillerTeam = BooleanOptionItem.Create(RoleInfo, Op.BakeCatShowRoleNameToKillerTeam, false, false, OptionShowRoleNameToKiller);
            OptionMisidentify = BooleanOptionItem.Create(RoleInfo, Op.BakeCatMisidentify, true, false);
        }
        public override void ApplyGameOptions(IGameOptions opt)
        {
            opt.SetVision(OptionHasImpostorVision.GetBool() && Team != SchrodingerCat.TeamType.None);
        }
        void IKiller.OnCheckMurderAsKiller(MurderInfo info)
        {
            if (info.AttemptKiller.PlayerId == Player.PlayerId) return;

            // 親分はキル出来ないようにする
            if (info.AttemptTarget.PlayerId == (Killer?.PlayerId ?? byte.MaxValue))
            {
                info.DoKill = false;
            }
        }
        public override bool OnCheckMurderAsTarget(MurderInfo info)
        {
            var killer = info.AttemptKiller;

            //自殺ならスルー
            if (info.IsSuicide) return true;
            if (!MagicalGirl.TryGetEffectiveRole<ISchrodingerCatOwner>(killer, out _)) return true;

            if (killer.Is(CustomRoles.GrimReaper) || killer.Is(CustomRoles.BakeCat))
                return true;
            else if (Team == SchrodingerCat.TeamType.None)
            {
                info.CanKill = false;
                ChangeTeamOnKill(killer);
                return false;
            }
            return true;
        }

        /// <summary>
        /// キルしてきた人に応じて陣営の状態を変える
        /// </summary>
        public void ChangeTeamOnKill(PlayerControl killer)
        {
            killer.RpcProtectedMurderPlayer(Player);
            Killer = killer;
            if (MagicalGirl.TryGetEffectiveRole<ISchrodingerCatOwner>(killer, out var catOwner))
            {
                catOwner.OnBakeCatKill(this);
                var newTeam = (SchrodingerCat.TeamType)catOwner.SchrodingerCatChangeTo;
                SetRoleNameSeers(killer, newTeam);
                RpcSetTeam(newTeam);
                owner = catOwner;

                if (AmongUsClient.Instance.AmHost)
                {
                    Player.RpcSetRoleDesync(RoleTypes.Impostor, Player.GetClientId());
                    foreach (var pc in Main.AllPlayerControls)
                    {
                        if (pc == PlayerControl.LocalPlayer)
                        {
                            Player.RpcSetRoleDesync(Player.IsAlive() ? RoleTypes.Crewmate : RoleTypes.CrewmateGhost, Player.GetClientId());
                            if (Player != pc) pc.RpcSetRoleDesync(pc.IsAlive() ? RoleTypes.Scientist : RoleTypes.CrewmateGhost, Player.GetClientId());
                        }
                        else
                        {
                            Player.RpcSetRoleDesync(pc == Player ? (Player.IsAlive() ? RoleTypes.Impostor : RoleTypes.ImpostorGhost) : (Player.IsAlive() ? RoleTypes.Crewmate : RoleTypes.CrewmateGhost), pc.GetClientId());
                            if (Player != pc) pc.RpcSetRoleDesync(pc.IsAlive() ? RoleTypes.Scientist : RoleTypes.CrewmateGhost, Player.GetClientId());
                        }
                    }
                }
                After(() =>
                {
                    Player.SetKillCooldown(OptionKillCooldown.GetFloat(), ForceProtect: true);
                    CanKill = true;
                    SendRoleInfoNextMeeting(Player.PlayerId);

                    if (OptionCountChenge.GetBool())
                    {
                        MyState.SetCountType(killer.GetCustomRole().GetRoleInfo()?.CountType ?? CountTypes.Crew);
                        if (OptionDieKiller.GetBool())//死ぬならカウントが増えないようにキラーのカウントをクルーにしてやる
                            PlayerState.GetByPlayerId(killer.PlayerId).SetCountType(CountTypes.Crew);
                    }
                }, 0.3f, "ResetKillCooldown");
                if (OptionDieKiller.GetBool())
                    _ = new LateTask(() =>
                    {
                        if (!killer.IsAlive() || GameStates.CalledMeeting) return;
                        Kill.Suicide(killer);
                    }, OptionDieKillerTIme.GetFloat(), "BakeCatKillerDie");
            }
            else
            {
                logger.Warn($"未知のキル役職からのキル: {killer.GetNameWithRole().RemoveHtmlTags()}");
                return;
            }

            RevealNameColors(killer);

            Utils.NotifyRoles(ForceLoop: true);
            Utils.MarkEveryoneDirtySettings();

            if (PlayerControl.LocalPlayer.PlayerId == Player.PlayerId)
            {
                PlayerControl.LocalPlayer.Data.Role.AffectedByLightAffectors = false;
            }
        }
        public override void OnReportDeadBody(PlayerControl repo, NetworkedPlayerInfo sitai)
        {
            if (OptionDieKiller.GetBool())
            {
                if (Killer?.IsAlive() is not true) return;
                Kill.Suicide(Killer);
            }
        }
        public override RoleTypes? AfterMeetingRole => CanKill ? RoleTypes.Impostor : RoleTypes.Crewmate;

        private void SetRoleNameSeers(PlayerControl killer, SchrodingerCat.TeamType team)
        {
            RoleNameSeerIds.Clear();
            KillerId = killer?.PlayerId ?? byte.MaxValue;

            if (!OptionShowRoleNameToKiller.GetBool() || killer == null)
            {
                return;
            }

            RoleNameSeerIds.Add(killer.PlayerId);

            if (!OptionShowRoleNameToKillerTeam.GetBool())
            {
                return;
            }

            foreach (var member in Main.AllPlayerControls.Where(member => IsRoleNameRevealTeamMember(member, team)))
            {
                RoleNameSeerIds.Add(member.PlayerId);
            }
        }

        private static bool IsRoleNameRevealTeamMember(PlayerControl player, SchrodingerCat.TeamType team)
        {
            if (player == null || player.Data?.Disconnected == true)
            {
                return false;
            }

            return team switch
            {
                SchrodingerCat.TeamType.Mad => player.Is(CustomRoleTypes.Impostor) || player.Is(CustomRoleTypes.Madmate) || player.Is(CustomRoles.WolfBoy),
                SchrodingerCat.TeamType.Crew => player.Is(CountTypes.Crew),
                SchrodingerCat.TeamType.Jackal => player.Is(CountTypes.Jackal) || player.Is(CustomRoles.Jackaldoll),
                SchrodingerCat.TeamType.Egoist => player.Is(CustomRoles.Egoist),
                SchrodingerCat.TeamType.CountKiller => player.Is(CustomRoles.CountKiller),
                SchrodingerCat.TeamType.Remotekiller => player.Is(CountTypes.Remotekiller),
                SchrodingerCat.TeamType.DoppelGanger => player.Is(CustomRoles.DoppelGanger),
                SchrodingerCat.TeamType.MilkyWay => player.Is(CountTypes.MilkyWay),
                SchrodingerCat.TeamType.Betrayer => player.Is(CustomRoles.MadBetrayer) || player.Is(CountTypes.MadBetrayer),
                SchrodingerCat.TeamType.Frust => player.Is(CustomRoles.Frust),
                SchrodingerCat.TeamType.Vanity => player.Is(CustomRoles.Vanity),
                SchrodingerCat.TeamType.Pavlov => player.Is(CountTypes.Pavlov),
                SchrodingerCat.TeamType.Opportunist => player.Is(CustomRoles.Opportunist),
                SchrodingerCat.TeamType.DarkHide => player.Is(CustomRoles.DarkHide),
                _ => false,
            };
        }

        private bool CanSeeRoleName(PlayerControl seer)
        {
            return Team != SchrodingerCat.TeamType.None
                && OptionShowRoleNameToKiller.GetBool()
                && seer != null
                && RoleNameSeerIds.Contains(seer.PlayerId);
        }

        private void RevealNameColors(PlayerControl killer)
        {
            if (OptionCanSeeKillableTeammate.GetBool())
            {
                var killerRoleId = killer.GetCustomRole();
                var killerTeam = Main.AllPlayerControls.Where(player => (_team is SchrodingerCat.TeamType.Mad && (player.Is(CustomRoleTypes.Impostor) || player.Is(CustomRoles.WolfBoy))) || player.Is(killerRoleId));
                foreach (var member in killerTeam)
                {
                    if (member.GetCustomRole().IsMadmate()) continue;
                    var rolecolor = RoleInfo.RoleColorCode;
                    if (member.Is(CustomRoles.WolfBoy))
                    {
                        rolecolor = WolfBoy.Shurenekodotti.GetBool() ? Utils.GetRoleColorCode(CustomRoles.Impostor) : "#ffffff";
                    }
                    NameColorManager.Add(member.PlayerId, Player.PlayerId, rolecolor);
                    NameColorManager.Add(Player.PlayerId, member.PlayerId);
                }
            }
            else
            {
                var rolecolor = RoleInfo.RoleColorCode;
                if (killer.Is(CustomRoles.WolfBoy))
                {
                    rolecolor = WolfBoy.Shurenekodotti.GetBool() ? Utils.GetRoleColorCode(CustomRoles.Impostor) : "#ffffff";
                }
                NameColorManager.Add(killer.PlayerId, Player.PlayerId, rolecolor);
                NameColorManager.Add(Player.PlayerId, killer.PlayerId);
            }

            Utils.AddGameLog($"BakeNeko", Player.ColoredName() + ":  " + string.Format(GetString("SchrodingerCat.Ch"), killer.ColoredName() + $"(<b>{RoleText.GetRoleNameText(killer.PlayerId, showSubRole: false)}</b>)"));
        }
        public override CustomRoles Misidentify() => Team == SchrodingerCat.TeamType.None && IsMisidentify ? CustomRoles.Crewmate : CustomRoles.NotAssigned;
        public override CustomRoles TellResults(PlayerControl player) => Team == SchrodingerCat.TeamType.None ? CustomRoles.Crewmate : CustomRoles.NotAssigned;
        public override void OverrideShowMainRoleText(ref Color roleColor, ref string roleText)
        {
            // 陣営変化前なら上書き不要
            if (Team == SchrodingerCat.TeamType.None)
            {
                return;
            }
            roleColor = DisplayRoleColor;
        }
        protected override void RoleNameAsSeen(PlayerControl seer, ref bool enabled, ref Color roleColor, ref string roleText, ref bool addon)
        {
            if (CanSeeRoleName(seer))
            {
                enabled = true;
                roleColor = DisplayRoleColor;
                roleText = GetString(nameof(CustomRoles.BakeCat));
                addon = false;
                return;
            }

            if (seer.IsAlive() is false && Team == SchrodingerCat.TeamType.None && IsMisidentify)
            {
                roleText += $"{Utils.GetRoleColorAndName(CustomRoles.BakeCat)}";
            }
        }
        public bool CheckWin(ref CustomRoles winnerRole)
        {
            bool? won = Team switch
            {
                SchrodingerCat.TeamType.None => CustomWinnerHolder.winners.Contains(CustomWinner.Crewmate),
                SchrodingerCat.TeamType.Mad => CustomWinnerHolder.winners.Contains(CustomWinner.Impostor),
                SchrodingerCat.TeamType.Crew => CustomWinnerHolder.winners.Contains(CustomWinner.Crewmate),
                SchrodingerCat.TeamType.Jackal => CustomWinnerHolder.winners.Contains(CustomWinner.Jackal),
                SchrodingerCat.TeamType.Egoist => CustomWinnerHolder.winners.Contains(CustomWinner.Egoist),
                SchrodingerCat.TeamType.CountKiller => CustomWinnerHolder.winners.Contains(CustomWinner.CountKiller),
                SchrodingerCat.TeamType.Remotekiller => CustomWinnerHolder.winners.Contains(CustomWinner.Remotekiller),
                SchrodingerCat.TeamType.DoppelGanger => CustomWinnerHolder.winners.Contains(CustomWinner.DoppelGanger),
                SchrodingerCat.TeamType.MilkyWay => CustomWinnerHolder.winners.Contains(CustomWinner.MilkyWay),
                SchrodingerCat.TeamType.Betrayer => CustomWinnerHolder.winners.Contains(CustomWinner.MadBetrayer),
                SchrodingerCat.TeamType.Frust => CustomWinnerHolder.winners.Contains(CustomWinner.Frust),
                SchrodingerCat.TeamType.Vanity => CustomWinnerHolder.winners.Contains(CustomWinner.Vanity),
                SchrodingerCat.TeamType.Pavlov => CustomWinnerHolder.winners.Contains(CustomWinner.Pavlov),
                SchrodingerCat.TeamType.DarkHide => CustomWinnerHolder.winners.Contains(CustomWinner.DarkHide),
                _ => null,
            };
            if (!won.HasValue)
            {
                logger.Warn($"不明な猫の勝利チェック: {Team}");
                return false;
            }
            if (won.Value && Team is not SchrodingerCat.TeamType.Crew and not SchrodingerCat.TeamType.None)
            {
            }
            if (won.Value && Team is not SchrodingerCat.TeamType.None && (Killer?.IsAlive() is false))
            {
            }
            return won.Value;
        }
        public void RpcSetTeam(SchrodingerCat.TeamType team)
        {
            Team = team;

            if (team == SchrodingerCat.TeamType.Mad)
            {
            }

        }
        public static Color GetCatColor(SchrodingerCat.TeamType catType)
        {
            Color? color = catType switch
            {
                SchrodingerCat.TeamType.None => RoleInfo.RoleColor,
                SchrodingerCat.TeamType.Mad => Utils.GetRoleColor(CustomRoles.Madmate),
                SchrodingerCat.TeamType.Crew => Utils.GetRoleColor(CustomRoles.Crewmate),
                SchrodingerCat.TeamType.Jackal => Utils.GetRoleColor(CustomRoles.Jackal),
                SchrodingerCat.TeamType.Egoist => Utils.GetRoleColor(CustomRoles.Egoist),
                SchrodingerCat.TeamType.Remotekiller => Utils.GetRoleColor(CustomRoles.Remotekiller),
                SchrodingerCat.TeamType.CountKiller => Utils.GetRoleColor(CustomRoles.CountKiller),
                SchrodingerCat.TeamType.DoppelGanger => Utils.GetRoleColor(CustomRoles.DoppelGanger),
                SchrodingerCat.TeamType.MilkyWay => StringHelper.CodeColor(Vega.TeamColor),
                SchrodingerCat.TeamType.Betrayer => Utils.GetRoleColor(CustomRoles.MadBetrayer),
                SchrodingerCat.TeamType.Frust => Utils.GetRoleColor(CustomRoles.Frust),
                SchrodingerCat.TeamType.Vanity => Utils.GetRoleColor(CustomRoles.Vanity),
                SchrodingerCat.TeamType.Pavlov => Utils.GetRoleColor(CustomRoles.PavlovDog),
                SchrodingerCat.TeamType.Opportunist => Utils.GetRoleColor(CustomRoles.Opportunist),
                SchrodingerCat.TeamType.DarkHide => Utils.GetRoleColor(CustomRoles.DarkHide),
                _ => null,
            };
            if (!color.HasValue)
            {
                logger.Warn($"不明な猫に対する色の取得: {catType}");
                return Utils.GetRoleColor(CustomRoles.Crewmate);
            }
            return color.Value;
        }

        public bool CanUseSabotageButton() => OptionCanUseSabotage.GetBool() && Team != SchrodingerCat.TeamType.None;
        public bool CanUseImpostorVentButton() => OptionCanVent.GetBool() && Team != SchrodingerCat.TeamType.None;
        public bool CanUseKillButton() => Team != SchrodingerCat.TeamType.None && CanKill;
        public float CalculateKillCooldown() => OptionKillCooldown.GetFloat();


    }
}
