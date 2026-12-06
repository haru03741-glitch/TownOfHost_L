using System;
using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using HarmonyLib;
using Hazel;
using Il2CppInterop.Runtime.InteropTypes.Arrays;

using TownOfHostL.Attributes;
using TownOfHostL.Modules;
using TownOfHostL.Roles;
using TownOfHostL.Roles.Core;
using static TownOfHostL.Translator;

using TownOfHostL.Core.Modes;

namespace TownOfHostL;



[HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.CoStartGame))]
class ChangeRoleSettings
{
    public static void Postfix(AmongUsClient __instance)
    {
        try
        {
            Logger.Info("CoStartGame invoked: starting game initialization", "ChangeRoleSettings");

            if (GameOptionsManager.Instance == null)
            {
                Logger.Error("CRITICAL: GameOptionsManager.Instance が null です", "ChangeRoleSettings");
                AmongUsClient.Instance.ExitGame(DisconnectReasons.ExitGame);
                return;
            }

            if (GameOptionsManager.Instance.CurrentGameOptions == null)
            {
                Logger.Error("CRITICAL: CurrentGameOptions が null です", "ChangeRoleSettings");
                AmongUsClient.Instance.ExitGame(DisconnectReasons.ExitGame);
                return;
            }

            Logger.Info($"GameOptions 初期化確認: OK", "ChangeRoleSettings");
            Logger.Info($"NormalOptions: {GameOptionsManager.Instance.currentNormalGameOptions != null}", "ChangeRoleSettings");
            // 下の書き換えを部屋の設定の器へ入れない (秒読みを通らずに始まった時はここで写しへ差し替える)
            RoomOptions.Enter();

            Main.NormalOptions.roleOptions.SetRoleRate(RoleTypes.Shapeshifter, 0, 0);
            Main.NormalOptions.roleOptions.SetRoleRate(RoleTypes.Phantom, 0, 0);
            Main.NormalOptions.roleOptions.SetRoleRate(RoleTypes.Engineer, 0, 0);
            Main.NormalOptions.roleOptions.SetRoleRate(RoleTypes.Scientist, 0, 0);
            Main.NormalOptions.roleOptions.SetRoleRate(RoleTypes.Tracker, 0, 0);
            Main.NormalOptions.roleOptions.SetRoleRate(RoleTypes.Noisemaker, 0, 0);
            Main.NormalOptions.roleOptions.SetRoleRate(RoleTypes.GuardianAngel, 0, 0);
            Main.NormalOptions.roleOptions.SetRoleRate(RoleTypes.Viper, 0, 0);
            Main.NormalOptions.roleOptions.SetRoleRate(RoleTypes.Detective, 0, 0);
            Main.NormalOptions.roleOptions.SetRoleRate(RoleTypes.Judge, 0, 0);
            // インフルエンサーは死んだ時に本編が配る幽霊役職。率が残っていると幽霊化の送り分けを通らず、canOverride=false で届く
            Main.NormalOptions.roleOptions.SetRoleRate(RoleTypes.SpiritGuide, 0, 0);

            if (ModeCatalog.IsCatchCat) Main.NormalOptions.NumImpostors = 1;
            // 人数ごとのタスク数 (この試合の間だけ。部屋の設定は書き換えない)
            TownOfHostL.Roles.PlayerCountTasks.Apply();

            Main.AllPlayerKillCooldown = new Dictionary<byte, float>();

            Main.SKMadmateNowCount = 0;

            Main.AfterMeetingDeathPlayers = new();
            Main.clientIdList = new();

            Main.CheckShapeshift = new();
            Main.ShapeshiftTarget = new();

            Main.ShowRoleInfoAtMeeting = new();

            ReportDeadBodyPatch.CannotReportList = new();
            ReportDeadBodyPatch.CannotReportByDeadBodyList = new();
            ReportDeadBodyPatch.DontReportMarkList = new();
            MeetingHudPatch.RevengeTargetPlayer = new();
            Options.UsedButtonCount = 0;

            RoomOptions.Capture();

            if (Main.RealOptionsData == null)
            {
                Logger.Error("CRITICAL: RealOptionsData の初期化に失敗しました", "ChangeRoleSettings");
                AmongUsClient.Instance.ExitGame(DisconnectReasons.ExitGame);
                return;
            }

            Logger.Info($"RealOptionsData 初期化: OK", "ChangeRoleSettings");
            Logger.Info($"RealOptionsData.NumLongTasks: {Main.RealOptionsData.GetInt(Int32OptionNames.NumLongTasks)}", "ChangeRoleSettings");
            Logger.Info($"RealOptionsData.NumShortTasks: {Main.RealOptionsData.GetInt(Int32OptionNames.NumShortTasks)}", "ChangeRoleSettings");

            Main.introDestroyed = false;
            Main.IntroEndTime = DateTime.MinValue;
            Main.IsSetRoleFinished = false;

            HudManagerCoShowIntroPatch.Cancel = true;


            SelectRolesPatch.roleAssigned = false;
            RpcSetTasksPatch.taskIds.Clear();
            // 前の試合が途中で閉じて減らし損ねた分を残さない (残ると会議中の PlayerInfo の送信保留が効かない)
            GameDataSerializePatch.SerializeMessageCount = 0;
            // 前の試合が開始の待ちの途中で閉じると、PlayerInfo の送りの止めが立ったまま残る。
            // 本編のかくれんぼは下ろす処理 (ShowIntroForVanilla) を通らないので、残ると試合の間ずっと PlayerInfo が送られない
            GameDataSerializePatch.DontTouch = false;

            if (ModeCatalog.Current.UsesStandardRoles)
            {
                _ = new LateTask(() =>
                {
                    GameDataSerializePatch.SerializeMessageCount++;
                    try
                    {
                        bool IsSend = false;
                        var stream = MessageWriter.Get(SendOption.Reliable);
                        stream.StartMessage(5);
                        stream.Write(AmongUsClient.Instance.GameId);
                        foreach (var data in GameData.Instance.AllPlayers)
                        {
                            if (data.PlayerId == 0) continue;
                            if (IsSend)
                            {
                                stream = MessageWriter.Get(SendOption.Reliable);
                                stream.StartMessage(5);
                                stream.Write(AmongUsClient.Instance.GameId);
                                IsSend = false;
                            }
                            data.Disconnected = true;
                            stream.StartMessage(1);
                            stream.WritePacked(data.NetId);
                            data.Serialize(stream, false);
                            stream.EndMessage();
                            if (stream.Length > 800)
                            {
                                IsSend = true;
                                stream.EndMessage();
                                AmongUsClient.Instance.SendOrDisconnect(stream);
                                stream.Recycle();
                            }
                        }
                        if (!IsSend)
                        {
                            stream.EndMessage();
                            AmongUsClient.Instance.SendOrDisconnect(stream);
                            stream.Recycle();
                        }
                    }
                    finally
                    {
                        GameDataSerializePatch.SerializeMessageCount--;
                    }

                    GameDataSerializePatch.DontTouch = true;
                    foreach (var data in GameData.Instance.AllPlayers)
                        data.Disconnected = false;
                }, 0.5f, "CoGameIntroWeight");
            }

            RandomSpawn.CustomNetworkTransformPatch.FirstTP = new();

            Main.DefaultCrewmateVision = Main.RealOptionsData.GetFloat(FloatOptionNames.CrewLightMod);
            Main.DefaultImpostorVision = Main.RealOptionsData.GetFloat(FloatOptionNames.ImpostorLightMod);

            // 下で覚える本当の名前に、ロビーの目印を混ぜない
            Modules.DevTag.RemoveAll();

            Main.LastNotifyNames = new();
            Main.PlayerColors = new();
            Main.AllPlayerNames = new();

            var invalidColor = Main.AllPlayerControls.Where(p => p.Data.DefaultOutfit.ColorId < 0 || Palette.PlayerColors.Length <= p.Data.DefaultOutfit.ColorId);
            if (invalidColor.Any())
            {
                var msg = Translator.GetString("Error.InvalidColor");
                Logger.SendInGame(msg);
                msg += "\n" + string.Join(",", invalidColor.Select(p => $"{p.name}({p.Data.DefaultOutfit.ColorId})"));
                Utils.SendMessageAutoSplit(msg, true);
                Logger.Error(msg, "CoStartGame");
            }

            GameModuleInitializerAttribute.InitializeAll();

            foreach (var target in Main.AllPlayerControls)
            {
                foreach (var seer in Main.AllPlayerControls)
                {
                    var pair = (target.PlayerId, seer.PlayerId);
                    // target.name はホストの手元の表示 (前の試合の役職名入りのこともある)。本当の名前で覚える
                    Main.LastNotifyNames[pair] = target.Data?.PlayerName ?? target.name;
                }
            }

            foreach (var pc in Main.AllPlayerControls)
            {
                var colorId = pc.Data.DefaultOutfit.ColorId;
                if (AmongUsClient.Instance.AmHost)
                {
                    if (Options.GetNameChangeModes() == NameChange.Color)
                    {
                        if (pc.Is(CustomRoles.Rainbow)) pc.RpcSetName(GetString("RainbowColor"));
                        else pc.RpcSetName(Palette.GetColorName(colorId));
                    }
                }
                PlayerState.Create(pc.PlayerId);
                if (!Main.AllPlayerNames.ContainsKey(pc.PlayerId))
                    Main.AllPlayerNames[pc.PlayerId] = pc?.Data?.PlayerName;
                Main.PlayerColors[pc.PlayerId] = Palette.PlayerColors[colorId];
                ReportDeadBodyPatch.WaitReport[pc.PlayerId] = new();
                pc.cosmetics.nameText.text = pc.name;

                RandomSpawn.CustomNetworkTransformPatch.FirstTP.Add(pc.PlayerId, true);
                var outfit = pc.Data.DefaultOutfit;
                Camouflage.PlayerSkins[pc.PlayerId] = new NetworkedPlayerInfo.PlayerOutfit().Set(outfit.PlayerName, outfit.ColorId, outfit.HatId, outfit.SkinId, outfit.VisorId, outfit.PetId, outfit.NamePlateId);
                Main.clientIdList.Add(pc.GetClientId());

                if (Options.ShowRoleInfoAtFirstMeeting.GetBool())
                {
                    Main.ShowRoleInfoAtMeeting.Add(pc.PlayerId);
                }
            }

            Main.VisibleTasksCount = true;

            IRandom.SetInstanceById(Options.RoleAssigningAlgorithm.GetValue());

            MeetingStates.FirstMeeting = true;
            GameStates.AlreadyDied = false;

            Logger.Info("ChangeRoleSettings 完了", "ChangeRoleSettings");
        }
        catch (System.Exception ex)
        {
            Logger.Error($"ChangeRoleSettings で例外が発生しました: {ex.Message}", "ChangeRoleSettings");
            Logger.Exception(ex, "ChangeRoleSettings");
            AmongUsClient.Instance.ExitGame(DisconnectReasons.ExitGame);
        }
    }
}

[HarmonyPatch(typeof(RoleManager), nameof(RoleManager.SelectRoles))]
class SelectRolesPatch
{

    public static List<byte> Disconnected = new();

    public static bool roleAssigned = false;


    public static bool Prefix()
    {
        try
        {
            return PrefixCore();
        }
        catch (Exception ex)
        {
            // 割り当ての途中で例外を外へ出すと、勝敗判定が用意されないまま試合が始まり、二度と終わらなくなる。
            // 送信の差し替えを止め、廃村にして次の判定で試合を終わらせる。
            Logger.Error($"役職の割り当てに失敗したため廃村にします: {ex.Message}", "SelectRoles");
            Logger.Exception(ex, "SelectRoles");
            RpcSetRoleReplacer.doReplace = false;
            GameEndChecker.SetPredicateToNormal();
            CustomWinnerHolder.ResetAndSetWinner(CustomWinner.Draw);
            return false;
        }
    }

    private static bool PrefixCore()
    {
        if (!AmongUsClient.Instance.AmHost) return true;

        var mode = ModeCatalog.Current;
        if (!mode.UsesStandardRoles)
        {
            mode.SelectRoles();
            return false;
        }


        Dictionary<byte, CustomRpcSender> senders = new();
        foreach (var pc in Main.AllPlayerControls)
        {
            senders[pc.PlayerId] = new CustomRpcSender($"{pc.name}'s SetRole Sender", SendOption.None, false)
                .StartMessage(pc.GetClientId());
        }
        RpcSetRoleReplacer.StartReplace(senders);
        // 接続の引けない人 (開始の間に抜けた人) 宛ての送信器は宛先が -1 (全員宛て) になり、
        // その人の画面の役職の見え方 (インポスターの仲間など) が全員に届くので送らない
        foreach (var pc in Main.AllPlayerControls)
            if (pc.GetClientId() < 0) RpcSetRoleReplacer.OverriddenSenderList.Add(senders[pc.PlayerId]);

        RoleAssignManager.SelectAssignRoles();

        var assignRoleList = RoleAssignManager.GetAssignRoleList();
        SelectRoles.AddToAssignRoleList(assignRoleList);
        List<PlayerControl> UnassignedPlayers = new(Main.AllPlayerControls);
        // ホストが GM の時は、前もって配る役職 (共鳴者などの組の役職) もホストに当てない
        if (Options.EnableGM.GetBool()) UnassignedPlayers.RemoveAll(x => x == PlayerControl.LocalPlayer);
        var rand = IRandom.Instance;


        foreach (var customRole in assignRoleList)
        {
            if (UnassignedPlayers.Count == 0) break;

            if (customRole > CustomRoles.StartAddon) continue;

            var roleInfo = CustomRoleManager.GetRoleInfo(customRole);
            if (roleInfo != null && roleInfo.IsDesyncImpostor) continue;

            var selectedPlayer = SelectRoles.PickPlayer(customRole, UnassignedPlayers, rand);
            if (selectedPlayer == null) continue;
            UnassignedPlayers.Remove(selectedPlayer);

            PlayerState.GetByPlayerId(selectedPlayer.PlayerId).SetMainRole(customRole, true);
            Logger.Info($"役職設定(pre-assign): {selectedPlayer?.Data?.PlayerName} = {customRole}", "AssignRoles");
        }


        List<PlayerControl> AllPlayers = new();
        foreach (var pc in Main.AllPlayerControls)
        {
            var state = PlayerState.GetByPlayerId(pc.PlayerId);
            if (state != null && state.GetNowMainRole() != CustomRoles.NotAssigned)
                continue;
            AllPlayers.Add(pc);
        }

        // GM割り当て
        if (Options.EnableGM.GetBool())
        {
            AllPlayers.RemoveAll(x => x == PlayerControl.LocalPlayer);
            PlayerControl.LocalPlayer.RpcSetRole(RoleTypes.Crewmate);
            PlayerState.GetByPlayerId(PlayerControl.LocalPlayer.PlayerId).SetMainRole(CustomRoles.GM);
            PlayerControl.LocalPlayer.Data.IsDead = true;
        }


        foreach (var customRole in assignRoleList)
        {
            var roleInfo = CustomRoleManager.GetRoleInfo(customRole);
            if (roleInfo == null || !roleInfo.IsDesyncImpostor) continue;
            if (AllPlayers.Count == 0) break;

            var player = SelectRoles.PickPlayer(customRole, AllPlayers, rand);
            if (player == null) continue;
            AllPlayers.Remove(player);
            PlayerState.GetByPlayerId(player.PlayerId).SetMainRole(customRole);
            Logger.Info($"役職設定(desync): {player?.Data?.PlayerName} = {customRole}", "AssignRoles");

            var othersRole = player.PlayerId == PlayerControl.LocalPlayer.PlayerId ? RoleTypes.Crewmate : RoleTypes.Scientist;

            RpcSetRoleReplacer.OverriddenSenderList.Add(senders[player.PlayerId]);
            player.StartCoroutine(player.CoSetRole(othersRole, false));
            player.Data.IsDead = true;
        }

        {
            Il2CppSystem.Collections.Generic.List<NetworkedPlayerInfo> playerInfos = new();
            foreach (NetworkedPlayerInfo data in GameData.Instance.AllPlayers)
            {
                if (data.Object != null && !data.IsDead && !Disconnected.Contains(data.PlayerId))
                {
                    var state = PlayerState.GetByPlayerId(data.PlayerId);
                    if (state != null && state.GetNowMainRole() != CustomRoles.NotAssigned)
                        continue;
                    playerInfos.Add(data);
                }
            }

            if (playerInfos.Count > 0)
            {
                IGameOptions currentGameOptions = GameOptionsManager.Instance.CurrentGameOptions;
                int adjustedNumImpostors = GameOptionsManager.Instance.CurrentGameOptions.GetAdjustedNumImpostors(playerInfos.Count);

                if (CustomRoles.jO.IsPresent())
                    adjustedNumImpostors--;


                int alreadyAssignedImpostors = Main.AllPlayerControls.Count(pc =>
                {
                    var role = PlayerState.GetByPlayerId(pc.PlayerId)?.GetNowMainRole() ?? CustomRoles.NotAssigned;
                    return role != CustomRoles.NotAssigned && role.IsImpostor();
                });
                adjustedNumImpostors = Math.Max(0, adjustedNumImpostors - alreadyAssignedImpostors);
                adjustedNumImpostors = SuddenDeath.AdjustImpostorCount(adjustedNumImpostors, playerInfos.Count);

                Logger.Info($"NomalAssign playerInfos: {playerInfos.Count}, impostor: {adjustedNumImpostors}", "AssignRoles");

                GameManager.Instance.LogicRoleSelection.AssignRolesForTeam(
                    playerInfos, currentGameOptions, RoleTeamTypes.Impostor,
                    adjustedNumImpostors, new Il2CppSystem.Nullable<RoleTypes>(RoleTypes.Impostor));
                GameManager.Instance.LogicRoleSelection.AssignRolesForTeam(
                    playerInfos, currentGameOptions, RoleTeamTypes.Crewmate,
                    int.MaxValue, new Il2CppSystem.Nullable<RoleTypes>(RoleTypes.Crewmate));
            }
            else
            {
                Logger.Info("NomalAssign playerInfos: 0 → スキップ", "AssignRoles");
            }
        }

        SelectRoles.Clear();
        AssignCustomRolesPostProcess(senders);

        return false;
    }


    private static void AssignCustomRolesPostProcess(Dictionary<byte, CustomRpcSender> senders)
    {
        if (!AmongUsClient.Instance.AmHost) return;


        List<PlayerControl> Crewmates = new();
        List<PlayerControl> Impostors = new();
        List<PlayerControl> Scientists = new();
        List<PlayerControl> Engineers = new();
        List<PlayerControl> Trackers = new();
        List<PlayerControl> Noisemakers = new();
        List<PlayerControl> Detectives = new();
        List<PlayerControl> Judges = new();
        List<PlayerControl> GuardianAngels = new();
        List<PlayerControl> Shapeshifters = new();
        List<PlayerControl> Phantoms = new();
        List<PlayerControl> Vipers = new();


        var storedRoles = new System.Collections.Generic.Dictionary<byte, RoleTypes>();
        if (RpcSetRoleReplacer.StoragedData != null)
        {
            foreach (var pair in RpcSetRoleReplacer.StoragedData)
                storedRoles[pair.Item1.PlayerId] = pair.Item2;
        }

        foreach (var pc in Main.AllPlayerControls)
        {
            pc.Data.IsDead = false;
            var state = PlayerState.GetByPlayerId(pc.PlayerId);
            if (state.GetNowMainRole() != CustomRoles.NotAssigned) continue;

            var assignedRoleType = storedRoles.TryGetValue(pc.PlayerId, out var rt) ? rt : pc.Data.Role.Role;

            var role = CustomRoles.NotAssigned;
            switch (assignedRoleType)
            {
                case RoleTypes.Crewmate: Crewmates.Add(pc); role = CustomRoles.Crewmate; break;
                case RoleTypes.Impostor: Impostors.Add(pc); role = CustomRoles.Impostor; break;
                case RoleTypes.Scientist: Scientists.Add(pc); role = CustomRoles.Scientist; break;
                case RoleTypes.Engineer: Engineers.Add(pc); role = CustomRoles.Engineer; break;
                case RoleTypes.Tracker: Trackers.Add(pc); role = CustomRoles.Tracker; break;
                case RoleTypes.Noisemaker: Noisemakers.Add(pc); role = CustomRoles.Noisemaker; break;
                case RoleTypes.Detective: Detectives.Add(pc); role = CustomRoles.Detective; break;
                case RoleTypes.Judge: Judges.Add(pc); role = CustomRoles.Judge; break;
                case RoleTypes.GuardianAngel: GuardianAngels.Add(pc); role = CustomRoles.GuardianAngel; break;
                case RoleTypes.Shapeshifter: Shapeshifters.Add(pc); role = CustomRoles.Shapeshifter; break;
                case RoleTypes.Phantom: Phantoms.Add(pc); role = CustomRoles.Phantom; break;
                case RoleTypes.Viper: Vipers.Add(pc); role = CustomRoles.Viper; break;
                default:
                    Logger.SendInGame(string.Format(GetString("Error.InvalidRoleAssignment"), pc?.Data?.PlayerName));
                    break;
            }
            if (role != CustomRoles.NotAssigned)
                state.SetMainRole(role);
        }


        RpcSetRoleReplacer.Release();
        senders?.Do(kvp =>
        {
            var s = kvp.Value;
            if (s.CurrentState == CustomRpcSender.State.Ready)
                s.SendMessage();
            else
                s.stream.Recycle();
        });

        RpcSetRoleReplacer.senders = null;
        RpcSetRoleReplacer.OverriddenSenderList = null;
        RpcSetRoleReplacer.StoragedData = null;
        roleAssigned = false;
        Disconnected.Clear();


        foreach (var role in CustomRolesHelper.AllStandardRoles)
        {
            if (role.IsVanilla()) continue;

            var specificList = role.GetRoleTypes() switch
            {
                RoleTypes.Impostor => Impostors,
                RoleTypes.Shapeshifter => Shapeshifters,
                RoleTypes.Phantom => Phantoms,
                RoleTypes.Viper => Vipers,
                RoleTypes.Scientist => Scientists,
                RoleTypes.Engineer => Engineers,
                RoleTypes.Tracker => Trackers,
                RoleTypes.Noisemaker => Noisemakers,
                RoleTypes.Detective => Detectives,
                RoleTypes.Judge => Judges,
                RoleTypes.GuardianAngel => GuardianAngels,
                _ => Crewmates,
            };
            var baseRoleList = specificList.Count > 0 ? specificList
                : (role.GetCustomRoleTypes() == CustomRoleTypes.Impostor ? Impostors : Crewmates);
            AssignCustomRolesFromList(role, baseRoleList);
        }

        // Random-Addon
        List<PlayerControl> allPlayersbySub = new();
        foreach (var pc in Main.AllPlayerControls)
        {
            if (!pc.GetCustomRole().IsSpectator() && !pc.Is(CustomRoles.GM)) allPlayersbySub.Add(pc);
        }
        // ラバーズは 2 人で 1 組。出るかどうかは配る前の抽選 (RoleAssignManager の属性の抽選・確率どおり) で決まっている。相手がいない時は配らない
        if (!CustomRoles.PlatonicLover.IsEnable() && CustomRoles.Lovers.IsPresent() && allPlayersbySub.Count >= 2)
            AssignCustomSubRolesFromList(CustomRoles.Lovers, allPlayersbySub, 2);
        // 属性のゲッサーは陣営ごとの人数で配る (hamo と同じ)
        TownOfHostL.Roles.AddOns.Common.Guesser.Assign(allPlayersbySub);
        foreach (var info in TownOfHostL.Roles.AddOns.AddOnList.All)
        {
            if (info.AssignAtRandom) AssignCustomSubRolesDuplicatable(info.Role, allPlayersbySub);
        }

        // 役職ごとに付ける属性
        RoleAddAddons.GrantAll();

        SuddenDeath.BeforeCreateInstance();
        CustomRoleManager.CreateInstance();
        // 役職の能力で付けられる人が決まる属性 (ロッカー・機械音痴など) は、役職のクラスを作った後に配る
        TownOfHostL.Roles.AddOns.Common.LAddOnAssign.AssignAll(allPlayersbySub);
        foreach (var pc in Main.AllPlayerControls)
        {
            HudManager.Instance.SetHudActive(true);
            pc.ResetKillCooldown();

            // DirectAssign-Addon (属性の設定を持たない役職 (一部のマッドメイトなど) は付けない)
            var mainRole = pc.GetCustomRole();
            if (mainRole != CustomRoles.GM && mainRole.IsAddAddOn()
                && ((Options.AddOnBuffAssign.TryGetValue(mainRole, out var buffAssign) && buffAssign.GetBool())
                    || (Options.AddOnDebuffAssign.TryGetValue(mainRole, out var debuffAssign) && debuffAssign.GetBool())))
            {
                foreach (var Addon in CustomRolesHelper.AllAddOnRoles)
                {
                    if (Options.AddOnRoleOptions.TryGetValue((pc.GetCustomRole(), Addon), out var option) && option.GetBool())
                        pc.RpcSetCustomRole(Addon);
                }
            }

            foreach (var seer in Main.AllPlayerControls)
            {
                if (seer == pc) continue;
                // 役職の色を全員に見せる役職 (RoleBase.ShowsRoleColorToAll) は、MOD の客にも色を送っておく
                if (pc.GetCustomRole().IsSpectator()
                    || (pc.GetRoleClass()?.ShowsRoleColorToAll(false) ?? false))
                    NameColorManager.Add(seer.PlayerId, pc.PlayerId, pc.GetRoleColorCode());
            }
        }

        GameEndChecker.SetPredicateToNormal();
        SkinChangeMode.ChangeSkin();
        HamoModes.AfterStandardAssign();

        GameOptionsSender.AllSenders.Clear();
        foreach (var pc in Main.AllPlayerControls)
        {
            if (!pc.AmOwner)
                GameOptionsSender.AllSenders.Add(new PlayerGameOptionsSender(pc));
        }
        foreach (var pc in Main.AllPlayerControls)
        {
            if (pc.AmOwner)
                GameOptionsSender.AllSenders.Add(new PlayerGameOptionsSender(pc));
        }

        Utils.CountAlivePlayers(true);
        Utils.SyncAllSettings();
        SetColorPatch.IsAntiGlitchDisabled = false;

        // 同じ版の TOHL を入れた客へ、イントロより先に全員の役職を送る
        Modules.Net.ModClientSync.SendRoles();

        if (ModeCatalog.Current.UsesStandardRoles)
            StandardIntroHelper.ShowIntroForVanilla();
    }


    public static bool AssignDesyncRole(CustomRoles role, List<PlayerControl> AllPlayers, ref int assignedNum, RoleTypes BaseRole, RoleTypes hostBaseRole = RoleTypes.Crewmate)
    {
        assignedNum = 0;
        if (!role.IsPresent()) return false;

        var hostId = PlayerControl.LocalPlayer.PlayerId;
        var rand = IRandom.Instance;

        for (var i = 0; i < role.GetRealCount(); i++)
        {
            if (AllPlayers.Count <= 0) break;
            var player = AllPlayers[rand.Next(0, AllPlayers.Count)];
            AllPlayers.Remove(player);
            PlayerState.GetByPlayerId(player.PlayerId).SetMainRole(role);
            Logger.Info("役職設定(desync):" + player?.Data?.PlayerName + " = " + role.ToString(), "AssignRoles");

            var selfRole = player.PlayerId == hostId ? (BaseRole is RoleTypes.Shapeshifter or RoleTypes.Phantom ? BaseRole : hostBaseRole) : BaseRole;
            var othersRole = player.PlayerId == hostId ? RoleTypes.Crewmate : RoleTypes.Scientist;

            if (player.PlayerId == hostId)
                RpcSetRoleReplacer.RpcSetRoleDirect(player, selfRole, player);
            else
                player.StartCoroutine(player.CoSetRole(othersRole, false));

            player.Data.IsDead = true;
            assignedNum++;
        }
        return assignedNum > 0;
    }


    public static void AssignRolesNormal(Dictionary<RoleTypes, int> roleTypesList, int assignedNumImpostors)
    {
        Il2CppSystem.Collections.Generic.List<NetworkedPlayerInfo> playerInfos = new();
        foreach (NetworkedPlayerInfo data in GameData.Instance.AllPlayers)
        {
            if (data.Object != null && !data.IsDead && !Disconnected.Contains(data.PlayerId))
                playerInfos.Add(data);
        }

        IGameOptions currentGameOptions = GameOptionsManager.Instance.CurrentGameOptions;
        int adjustedNumImpostors = GameOptionsManager.Instance.CurrentGameOptions.GetAdjustedNumImpostors(playerInfos.Count);
        adjustedNumImpostors = Math.Max(0, adjustedNumImpostors - assignedNumImpostors);

        Logger.Info($"AssignRolesNormal playerInfos: {playerInfos.Count}, impostor: {adjustedNumImpostors}", "AssignRoles");

        GameManager.Instance.LogicRoleSelection.AssignRolesForTeam(
            playerInfos, currentGameOptions, RoleTeamTypes.Impostor,
            adjustedNumImpostors, new Il2CppSystem.Nullable<RoleTypes>(RoleTypes.Impostor));
        GameManager.Instance.LogicRoleSelection.AssignRolesForTeam(
            playerInfos, currentGameOptions, RoleTeamTypes.Crewmate,
            int.MaxValue, new Il2CppSystem.Nullable<RoleTypes>(RoleTypes.Crewmate));
    }


    public static Dictionary<RoleTypes, List<PlayerControl>> GetRoleTypePlayers()
    {
        Dictionary<RoleTypes, List<PlayerControl>> roleTypePlayers = new();
        foreach (var roleType in new RoleTypes[] {
            RoleTypes.Crewmate, RoleTypes.Scientist, RoleTypes.Engineer,
            RoleTypes.Tracker, RoleTypes.Noisemaker, RoleTypes.GuardianAngel,
            RoleTypes.Impostor, RoleTypes.Shapeshifter, RoleTypes.Phantom,
            RoleTypes.Viper, RoleTypes.Detective, RoleTypes.Judge })
        {
            roleTypePlayers.Add(roleType, new());
        }

        foreach (var pc in Main.AllPlayerControls)
        {
            pc.Data.IsDead = false;
            var state = PlayerState.GetByPlayerId(pc.PlayerId);
            if (state.GetNowMainRole() != CustomRoles.NotAssigned) continue;

            var roleType = pc.Data.Role.Role;
            if (!roleTypePlayers.TryGetValue(roleType, out var list))
            {
                Logger.SendInGame(string.Format(GetString("Error.InvalidRoleAssignment"), pc?.Data?.PlayerName));
                continue;
            }
            list.Add(pc);

            var defaultRole = roleType switch
            {
                RoleTypes.Crewmate => CustomRoles.Crewmate,
                RoleTypes.Scientist => CustomRoles.Scientist,
                RoleTypes.Engineer => CustomRoles.Engineer,
                RoleTypes.Tracker => CustomRoles.Tracker,
                RoleTypes.Noisemaker => CustomRoles.Noisemaker,
                RoleTypes.GuardianAngel => CustomRoles.GuardianAngel,
                RoleTypes.Impostor => CustomRoles.Impostor,
                RoleTypes.Shapeshifter => CustomRoles.Shapeshifter,
                RoleTypes.Phantom => CustomRoles.Phantom,
                RoleTypes.Viper => CustomRoles.Viper,
                RoleTypes.Detective => CustomRoles.Detective,
                RoleTypes.Judge => CustomRoles.Judge,
                _ => CustomRoles.NotAssigned,
            };
            if (defaultRole != CustomRoles.NotAssigned)
                state.SetMainRole(defaultRole);
        }

        return roleTypePlayers;
    }

    public static List<PlayerControl> AssignCustomRolesFromList(CustomRoles role, List<PlayerControl> players, int RawCount = -1)
    {
        if (players == null || players.Count <= 0) return null;
        var rand = IRandom.Instance;
        var count = Math.Clamp(RawCount, 0, players.Count);
        if (RawCount == -1)
        {
            var alreadyAssigned = Main.AllPlayerControls.Count(pc => pc.Is(role));
            count = Math.Clamp(role.GetRealCount() - alreadyAssigned, 0, players.Count);
        }
        if (count <= 0) return null;
        List<PlayerControl> AssignedPlayers = new();
        for (var i = 0; i < count; i++)
        {
            var player = players[rand.Next(0, players.Count)];
            AssignedPlayers.Add(player);
            players.Remove(player);
            PlayerState.GetByPlayerId(player.PlayerId).SetMainRole(role, true);
            Logger.Info("役職設定:" + player?.Data?.PlayerName + " = " + role.ToString(), "AssignRoles");
        }
        return AssignedPlayers;
    }


    private static void AssignCustomSubRolesDuplicatable(CustomRoles role, List<PlayerControl> allPlayersbySub)
    {
        if (allPlayersbySub == null || allPlayersbySub.Count <= 0) return;
        // 配る数は、配る前の抽選 (RoleAssignManager の属性の抽選) で 1 つずつ確率を引いて決まった数。
        // ここでもう一度確率を引き直すと (前は当たるまで何回も引いていた)、10% でもほとんど配られてしまう
        var count = role.GetRealCount();
        if (count <= 0) return;

        var rand = IRandom.Instance;
        int assigned = 0;
        var unassigned = allPlayersbySub.Where(pc => !pc.GetCustomSubRoles().Contains(role)).ToList();

        while (assigned < count)
        {

            if (unassigned.Count == 0) unassigned = new List<PlayerControl>(allPlayersbySub);
            if (unassigned.Count == 0) break;

            var player = unassigned[rand.Next(0, unassigned.Count)];
            unassigned.Remove(player);
            PlayerState.GetByPlayerId(player.PlayerId).SetSubRole(role);
            Logger.Info("属性設定:" + player?.Data?.PlayerName + " = " + player.GetCustomRole().ToString() + " + " + role.ToString(), "AssignSubRoles");
            assigned++;
        }
    }

    private static List<PlayerControl> AssignCustomSubRolesFromList(CustomRoles role, List<PlayerControl> allPlayersbySub, int RawCount = -1)
    {
        if (allPlayersbySub == null || allPlayersbySub.Count <= 0) return null;
        var rand = IRandom.Instance;
        var count = Math.Clamp(RawCount, 0, allPlayersbySub.Count);
        if (RawCount == -1) count = Math.Clamp(role.GetCount(), 0, allPlayersbySub.Count);
        if (count <= 0) return null;
        List<PlayerControl> AssignedPlayers = new();

        for (var i = 0; i < count; i++)
        {
            var player = allPlayersbySub[rand.Next(0, allPlayersbySub.Count)];
            AssignedPlayers.Add(player);
            allPlayersbySub.Remove(player);
            PlayerState.GetByPlayerId(player.PlayerId).SetSubRole(role);
            Logger.Info("属性設定:" + player?.Data?.PlayerName + " = " + player.GetCustomRole().ToString() + " + " + role.ToString(), "AssignSubRoles");
        }
        return AssignedPlayers;
    }
}


[HarmonyPatch(typeof(PlayerControl), nameof(PlayerControl.RpcSetRole)), HarmonyPriority(Priority.High)]
public class RpcSetRoleReplacer
{
    public static bool doReplace = false;
    public static Dictionary<byte, CustomRpcSender> senders;
    public static List<(PlayerControl, RoleTypes)> StoragedData = new();

    public static List<CustomRpcSender> OverriddenSenderList;


    public static bool DoReplace() => doReplace;


    public static void RpcSetRoleDirect(PlayerControl target, RoleTypes role, PlayerControl sendTo)
    {
        if (target == null || sendTo == null) return;
        if (sendTo.LacksClient("SetRoleDirect")) return;
        var writer = AmongUsClient.Instance.StartRpcImmediately(target.NetId, (byte)RpcCalls.SetRole, SendOption.Reliable, sendTo.GetClientId());
        writer.Write((ushort)role);
        writer.Write(true);
        AmongUsClient.Instance.FinishRpcImmediately(writer);
        RoleView.Note(sendTo, target, role, transient: true);
    }

    public static bool Prefix(PlayerControl __instance, [HarmonyArgument(0)] RoleTypes roleType)
    {
        if (doReplace && senders != null)
        {
            StoragedData.Add((__instance, roleType));
            return false;
        }
        else return true;
    }


    public static void Release()
    {

        if (ModeCatalog.Current.UsesStandardRoles)
        {
            foreach (var pair in StoragedData)
                pair.Item1.StartCoroutine(pair.Item1.CoSetRole(pair.Item2, false));
            doReplace = false;
            return;
        }


        if (senders == null)
        {
            foreach (var pair in StoragedData)
                pair.Item1.StartCoroutine(pair.Item1.CoSetRole(pair.Item2, false));
            doReplace = false;
            return;
        }


        foreach (var pc in Main.AllPlayerControls)
        {
            var playerInfo = GameData.Instance.GetPlayerById(pc.PlayerId);
            if (playerInfo != null && playerInfo.Disconnected)
                SelectRolesPatch.Disconnected.Add(pc.PlayerId);
        }

        foreach (var kvp in senders)
        {
            var sender = kvp.Value;


            if (OverriddenSenderList.Contains(sender)) continue;
            if (sender.CurrentState != CustomRpcSender.State.InRootMessage)
                throw new InvalidOperationException("A CustomRpcSender had Invalid State.");

            foreach (var pair in StoragedData)
            {

                pair.Item1.StartCoroutine(pair.Item1.CoSetRole(pair.Item2, false));

                var targetPc = Main.AllPlayerControls.FirstOrDefault(x => x.PlayerId == kvp.Key);
                if (targetPc == null) continue;

                sender.AutoStartRpc(pair.Item1.NetId, (byte)RpcCalls.SetRole, targetPc.GetClientId())
                    .Write((ushort)pair.Item2)
                    .Write(false)
                    .EndRpc();
                RoleView.Note(targetPc, pair.Item1, pair.Item2, transient: true);
            }
            sender.EndMessage();
        }

        doReplace = false;
    }

    public static void StartReplace(Dictionary<byte, CustomRpcSender> senders)
    {
        RpcSetRoleReplacer.senders = senders;
        StoragedData = new();
        OverriddenSenderList = new();
        doReplace = true;
    }


    public static void StartReplace()
    {
        RpcSetRoleReplacer.senders = null;
        StoragedData = new();
        OverriddenSenderList = new();
        doReplace = true;
    }
}


public static class StandardIntroHelper
{
    public static void ShowIntroForVanilla()
    {
        if (!AmongUsClient.Instance.AmHost) return;

        HudManagerCoShowIntroPatch.Cancel = false;

        GameDataSerializePatch.DontTouch = false;
        GameDataSerializePatch.SerializeMessageCount++;


        var stream = MessageWriter.Get(SendOption.Reliable);
        stream.StartMessage(5);
        stream.Write(AmongUsClient.Instance.GameId);
        {
            var data = PlayerControl.LocalPlayer.Data;
            data.Disconnected = true;
            stream.StartMessage(1);
            stream.WritePacked(data.NetId);
            data.Serialize(stream, false);
            stream.EndMessage();
        }
        stream.StartMessage(2);
        stream.WritePacked(PlayerControl.LocalPlayer.NetId);
        stream.Write((byte)RpcCalls.SetRole); // 画面の表は送った後で、全員の画面のホストを分からないにする (下の Unknown)
        stream.Write((ushort)RoleTypes.Crewmate);
        stream.Write(true);
        stream.EndMessage();

        int i = 0;
        foreach (var data in GameData.Instance.AllPlayers)
        {
            i++;
            data.Disconnected = false;
            if (i > 4) continue;
            var pc = Utils.GetPlayerById(data.PlayerId);
            var isDesync = pc != null && RoleView.IsDesync(pc);
            var originalRole = data.Role?.Role ?? RoleTypes.Crewmate;
            if (isDesync && data.Role != null)
                data.Role.Role = RoleTypes.Crewmate;
            stream.StartMessage(1);
            stream.WritePacked(data.NetId);
            data.Serialize(stream, false);
            stream.EndMessage();
            if (isDesync && data.Role != null)
                data.Role.Role = originalRole;
        }
        stream.EndMessage();
        AmongUsClient.Instance.SendOrDisconnect(stream);
        stream.Recycle();
        RoleView.Unknown(null, PlayerControl.LocalPlayer);



        _ = new LateTask(() =>
        {
            if (!SelectRolesPatch.roleAssigned)
            {
                var sender = MessageWriter.Get(SendOption.Reliable);
                sender.StartMessage(5);
                sender.Write(AmongUsClient.Instance.GameId);
                int idx = 0;
                bool issend = false;
                bool hasData = false;
                foreach (var data in GameData.Instance.AllPlayers)
                {
                    idx++;
                    if (idx > 4)
                    {
                        if (issend)
                        {
                            sender = MessageWriter.Get(SendOption.Reliable);
                            sender.StartMessage(5);
                            sender.Write(AmongUsClient.Instance.GameId);
                            issend = false;
                        }
                        hasData = true;
                        data.Disconnected = false;
                        var pc2 = Utils.GetPlayerById(data.PlayerId);
                        var isDesync2 = pc2 != null && RoleView.IsDesync(pc2);
                        var originalRole2 = data.Role?.Role ?? RoleTypes.Crewmate;
                        if (isDesync2 && data.Role != null)
                            data.Role.Role = RoleTypes.Crewmate;
                        sender.StartMessage(1);
                        sender.WritePacked(data.NetId);
                        data.Serialize(sender, false);
                        sender.EndMessage();
                        if (isDesync2 && data.Role != null)
                            data.Role.Role = originalRole2;
                        if (sender.Length > 800)
                        {
                            issend = true;
                            sender.EndMessage();
                            AmongUsClient.Instance.SendOrDisconnect(sender);
                            sender.Recycle();
                        }
                    }
                }
                // プレイヤー数が4以下の場合このバッチにデータがないため、空パケットを送らない
                if (!issend && hasData)
                {
                    sender.EndMessage();
                    AmongUsClient.Instance.SendOrDisconnect(sender);
                    sender.Recycle();
                }
                else if (!issend)
                {
                    sender.Recycle();
                }
                if (hasData) IntroTeamLabel.OnLateDataSent();


                _ = new LateTask(() =>
                {
                    RpcSetTasksPatch.SkipPatch = true;
                    foreach (var pc in Main.AllPlayerControls)
                    {
                        if (RpcSetTasksPatch.taskIds.TryGetValue(pc.PlayerId, out var taskids))
                            pc.Data.RpcSetTasks(taskids);
                        else
                        {
                            Logger.Error($"{pc?.Data?.PlayerName} => taskIds is null", "AssignTask");
                            pc.Data.RpcSetTasks(new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<byte>(0));
                        }
                    }
                    RpcSetTasksPatch.SkipPatch = false;
                    IntroRolePage.OnTasksSent();
                    foreach (var pc in Main.AllPlayerControls)
                        PlayerState.GetByPlayerId(pc.PlayerId).InitTask(pc);
                    GameData.Instance.RecomputeTaskCounts();
                    TaskState.InitialTotalTasks = GameData.Instance.TotalTasks;
                    Utils.SyncAllSettings();
                    Utils.NotifyRoles();
                }, 3f, "StandardIntro_SetTask");

                SelectRolesPatch.roleAssigned = true;
                // 待つ間に次の試合の開始で 0 に戻っていることがあるので、負にしない
                if (GameDataSerializePatch.SerializeMessageCount > 0) GameDataSerializePatch.SerializeMessageCount--;
            }
        }, 0.75f, "StandardIntro_RestoreDisconnected");

        Intoro();
    }

    private static void Intoro()
    {

        if (SuddenDeath.Active) SuddenDeath.SendAllViews();
        foreach (var pc in Main.AllPlayerControls)
        {
            if (SuddenDeath.Active) break;
            if (pc.PlayerId == PlayerControl.LocalPlayer.PlayerId) continue;
            if (pc.GetClientId() == -1) continue;

            // 1 人分の例外で、後ろの人の役職の送りとイントロを止めない
            try
            {
                var role = pc.GetCustomRole();
                var roleInfo = role.GetRoleInfo();
                var roleType = role.GetRoleTypes();

                if (roleInfo?.IsDesyncImpostor == true && role.IsCrewmate())
                {
                    if (IntroSelfRole.AppliesTo(pc)) IntroSelfRole.Begin(pc);
                    else
                    {
                        pc.RpcSetRoleDesync(roleInfo.BaseRoleType.Invoke(), pc.GetClientId());
                        IntroSelfRole.HoldForPage(pc);
                    }
                    foreach (var viewer in Main.AllPlayerControls)
                    {
                        if (viewer.PlayerId == pc.PlayerId) continue;
                        if (viewer.GetClientId() == -1) continue;
                        pc.RpcSetRoleDesync(RoleTypes.Crewmate, viewer.GetClientId());
                    }
                    continue;
                }

                if (roleInfo?.IsDesyncImpostor == true || role.IsMadmate()
                    || (role.IsNeutral() && !role.IsImpostor()))
                {
                    if (role.IsCrewmate()) roleType = RoleTypes.Crewmate;
                    else if (role.IsMadmate()) roleType = RoleTypes.Crewmate;
                    else if (role.IsNeutral()) roleType = RoleTypes.Impostor;
                }

                if (IntroSelfRole.AppliesTo(pc)) IntroSelfRole.Begin(pc);
                else
                {
                    pc.RpcSetRoleDesync(roleType, pc.GetClientId());
                    IntroSelfRole.HoldForPage(pc);
                    IntroTeamLabel.Begin(pc, roleType);
                }


                // インポスターの仲間を、本人の画面でインポスターに見せる (基底がファントムの人にも。見せないとキルボタンが仲間を狙う)
                foreach (var seen in Main.AllPlayerControls)
                {
                    if (role.GetCustomRoleTypes() != CustomRoleTypes.Impostor) continue;
                    if (seen.GetCustomRole().GetCustomRoleTypes() != CustomRoleTypes.Impostor) continue;
                    if (role.GetRoleInfo()?.IsDesyncImpostor == true) continue;
                    if (seen.GetCustomRole().GetRoleInfo()?.IsDesyncImpostor == true) continue;

                    if (seen.PlayerId == pc.PlayerId) continue;
                    var capPc = pc;
                    var capSeen = seen;
                    _ = new LateTask(() =>
                        capSeen.RpcSetRoleDesync(RoleTypes.Impostor, capPc.GetClientId()),
                        0.1f, "StandardIntro_ImpSync");
                }
            }
            catch (System.Exception ex) { Logger.Exception(ex, "Intoro"); }
        }


        new LateTask(() =>
        {
            foreach (var pc in Main.AllPlayerControls)
                pc.cosmetics.nameText.text = pc.name;
            PlayerControl.LocalPlayer.StopAllCoroutines();

            var hostCustomRole = PlayerControl.LocalPlayer.GetCustomRole();
            var hostRoleInfo = hostCustomRole.GetRoleInfo();
            var hostRoleType = (hostRoleInfo?.IsDesyncImpostor == true) ? RoleTypes.Crewmate : hostCustomRole.GetRoleTypes();
            if (hostRoleType != RoleTypes.Crewmate)
            {
                PlayerControl.LocalPlayer.SetRoleEx(hostRoleType);
                PlayerControl.LocalPlayer.RpcSetRoleDesync(hostRoleType, PlayerControl.LocalPlayer.GetClientId());
            }


            // 基底がファントムの人を、見る人ごとにファントムとして見せる (消える演出を見せるため)。
            // 全員に送ると、自分の画面でキルを持つ人 (デシンクの役職・イントロの間の第三陣営) にはインポスターの仲間に見えてしまう
            foreach (var pc in Main.AllPlayerControls)
            {
                if (pc.PlayerId == PlayerControl.LocalPlayer.PlayerId) continue;
                if (pc.GetClientId() == -1) continue;
                if (pc.GetCustomRole().GetRoleTypes() != RoleTypes.Phantom) continue;
                foreach (var viewer in Main.AllPlayerControls)
                {
                    int viewerClientId = viewer.GetClientId();
                    if (viewerClientId == -1) continue;
                    // イントロをクルーで見せている人の本人の画面は、イントロの終わりまで替えない
                    if (viewer.PlayerId == pc.PlayerId && IntroSelfRole.ShowsCrew(pc)) continue;
                    pc.RpcSetRoleDesync(PhantomViewAtIntro(pc, viewer), viewerClientId);
                }
            }

            HudManagerCoShowIntroPatch.Cancel = false;
            DestroyableSingleton<HudManager>.Instance.StartCoroutine(
                DestroyableSingleton<HudManager>.Instance.CoShowIntro());
            DestroyableSingleton<HudManager>.Instance.HideGameLoader();
            Utils.NotifyRoles();
            Logger.Info("ShowIntroForVanilla: CoShowIntro 呼び出し完了", "StandardIntro");
        }, 0.2f, "StandardIntro_ShowIntro");


        new LateTask(() =>
        {
            if (SuddenDeath.Active)
            {
                SuddenDeath.SendAllViews();
                return;
            }
            foreach (var pc in Main.AllPlayerControls)
            {
                if (pc.PlayerId == PlayerControl.LocalPlayer.PlayerId) continue;
                if (pc.GetClientId() == -1) continue;

                var role = pc.GetCustomRole();
                var roleInfo = role.GetRoleInfo();
                var roleType = role.GetRoleTypes();

                if (role.GetRoleInfo()?.IsDesyncImpostor == true || role.IsMadmate()
                    || role.IsNeutral())
                {
                    if (role.IsCrewmate()) roleType = RoleTypes.Crewmate;
                    else if (role.IsMadmate()) roleType = RoleTypes.Phantom;
                    else if (role.IsNeutral()) roleType = RoleTypes.Crewmate;
                }


                if (roleInfo?.IsDesyncImpostor == true)
                {
                    // イントロをクルーで見せている人の本当の基底は、イントロの終わりに送る
                    if (!IntroSelfRole.ShowsCrew(pc))
                        pc.RpcSetRoleDesync(roleInfo.BaseRoleType.Invoke(), pc.GetClientId());
                    foreach (var viewer in Main.AllPlayerControls)
                    {
                        if (viewer.PlayerId == pc.PlayerId) continue;
                        if (viewer.GetClientId() == -1) continue;
                        if (viewer.PlayerId == PlayerControl.LocalPlayer.PlayerId) continue;
                        pc.RpcSetRoleDesync(RoleTypes.Crewmate, viewer.GetClientId());
                    }
                    continue;
                }

                var baseRole = roleInfo?.BaseRoleType?.Invoke() ?? roleType;
                pc.RpcSetRoleDesync(baseRole, pc.GetClientId());

                // イントロの間だけキルを持たせた第三陣営は、ここでクルーの形に戻ったので、基底がファントムの人をファントムとして見せ直す
                if (SeesAsKillerAtIntro(pc) && !RoleView.IsKillerRole(baseRole))
                {
                    foreach (var phantom in Main.AllPlayerControls)
                    {
                        if (phantom.PlayerId == pc.PlayerId || phantom.PlayerId == PlayerControl.LocalPlayer.PlayerId) continue;
                        if (phantom.GetCustomRole().GetRoleTypes() != RoleTypes.Phantom) continue;
                        phantom.RpcSetRoleDesync(RoleTypes.Phantom, pc.GetClientId());
                    }
                }
            }
        }, 2.2f, "StandardIntro_PostIntroRoleSync");

        _ = new LateTask(() => SetRole(), 5.5f, "StandardIntro_SetRole");
    }

    /// <summary>
    /// イントロの間、本人の画面でキルを持つ人。デシンクの役職と、イントロを 1 人で見せるために Impostor にしている第三陣営 (上の Intoro)。
    /// </summary>
    private static bool SeesAsKillerAtIntro(PlayerControl viewer)
    {
        if (viewer.PlayerId == PlayerControl.LocalPlayer.PlayerId) return false; // ホストの手元のデシンクはクルーの形 (上の hostRoleType)
        var role = viewer.GetCustomRole();
        return RoleView.IsDesync(viewer) || (role.IsNeutral() && !role.IsImpostor());
    }

    /// <summary>基底がファントムの phantom を、イントロの時に viewer の画面でどう見せるか</summary>
    private static RoleTypes PhantomViewAtIntro(PlayerControl phantom, PlayerControl viewer)
    {
        if (viewer.PlayerId == phantom.PlayerId) return RoleTypes.Phantom;
        var vr = viewer.GetCustomRole();
        if ((vr.IsImpostor() || vr.JoinsImpostorTeam()) && !(vr.GetRoleInfo()?.IsDesyncImpostor ?? false))
        {
            // インポスターの画面でファントムに見えるとインポスターの仲間になる (イントロの相方・赤い名前)。
            // 基底がファントムでもインポスターの組でない人 (妖狐などの第三陣営のデシンク) は、クルーの形で見せる
            var pr = phantom.GetCustomRole();
            bool phantomIsTeammate = (pr.IsImpostor() || pr.JoinsImpostorTeam()) && !(pr.GetRoleInfo()?.IsDesyncImpostor ?? false);
            return phantomIsTeammate ? RoleTypes.Phantom : RoleTypes.Crewmate;
        }
        if (!SeesAsKillerAtIntro(viewer))
            return RoleTypes.Phantom;
        // キルを持つ人の画面では、仲間でなければキルの対象 (Scientist など) にする
        var role = RoleView.Default(phantom, viewer);
        return role == RoleTypes.Impostor ? RoleTypes.Phantom : role;
    }


    public static void SetRole()
    {
        if (!AmongUsClient.Instance.AmHost) return;


        _ = new LateTask(() =>
        {
            HudManagerCoShowIntroPatch.Cancel = false;

            // 初手会議がある時は送り直さない (TownOfHost-K と同じ)。会議明けの配り直し (AfterMeeting_RoleSync) で本当の基底に戻る。
            // この送り直しは客のイントロの終わり際に届き、2026-12-06 には初手会議ありの試合で客の全員がイントロの後に湧けず暗転した
            // イントロの見え方は生きている時の見え方の表に入っているので、送らずに表だけ本当の基底へ書き換える (会議明けに送られる)
            bool deferToMeeting = Options.firstturnmeeting && !SuddenDeath.Active;
            if (deferToMeeting) Logger.Info("初手会議があるので、イントロの後の役職の送り直しを会議明けに回す", "StandardIntro");

            foreach (var pc in Main.AllPlayerControls)
            {
                if (pc.PlayerId == PlayerControl.LocalPlayer.PlayerId && Options.EnableGM.GetBool()) continue;

                var role = pc.GetCustomRole();
                var roleInfo = role.GetRoleInfo();


                if (roleInfo?.IsDesyncImpostor ?? false) continue;
                if (SuddenDeath.Active) continue;
                // まだイントロの続きの人の本当の基底は、その終わりに送る
                if (IntroSelfRole.IsPending(pc)) continue;

                var baseRole = roleInfo?.BaseRoleType?.Invoke() ?? RoleTypes.Crewmate;
                // ホストの手元はイントロに関係ないので今戻す
                if (deferToMeeting && !pc.AmOwner)
                {
                    RoleView.RestoreLiving(pc, pc, baseRole);
                    continue;
                }
                pc.RpcSetRoleDesync(baseRole, pc.GetClientId());
            }
            Main.IsSetRoleFinished = true;
        }, 2.0f, "StandardIntro_SetRoleDelay");
    }
}