using System;
using System.Linq;
using AmongUs.GameOptions;
using HarmonyLib;
using UnityEngine;

using TownOfHostL.Roles.Core;
using static TownOfHostL.Translator;

using TownOfHostL.Core.Modes;
using TownOfHostL.Roles.AddOns;

namespace TownOfHostL;

[HarmonyPatch(typeof(IntroCutscene), nameof(IntroCutscene.CoBegin))]
[PatchBundle(PatchBundles.Standard)]
class SetUpRoleTextCoBeginPatch
{
    public static void Postfix(IntroCutscene __instance, ref Il2CppSystem.Collections.IEnumerator __result)
    {
        var patcher = new CoroutinPatcher(__result);
        patcher.AddPrefix(typeof(IntroCutscene), nameof(IntroCutscene.ShowRole), () => SetUpRoleTextPatch.Apply(__instance));
        __result = patcher.EnumerateWithPatch();
    }
}

class SetUpRoleTextPatch
{
    public static void Apply(IntroCutscene __instance)
    {
        if (!GameStates.IsModHost && !Modules.Net.ModClientSync.ViewReady) return;
        Modules.IntroFx.OnShowRole(__instance);
        if (!Modules.IntroFx.UseMrp) PlayerControl.LocalPlayer.GetRoleClass()?.OnShowRole(__instance);
        _ = new LateTask(() =>
        {
            CustomRoles role = PlayerControl.LocalPlayer.GetRoleClass()?.DisplayedRole ?? PlayerControl.LocalPlayer.GetScreenRole();

            if (!role.IsVanilla())
            {
                __instance.YouAreText.color = Utils.GetRoleColor(role);
                __instance.RoleText.text = Utils.GetRoleName(role);
                __instance.RoleText.color = Utils.GetRoleColor(role);
                __instance.RoleBlurbText.color = Utils.GetRoleColor(role);
                __instance.RoleBlurbText.text = PlayerControl.LocalPlayer.GetRoleInfo();
                if (TownOfHostL.Roles.AddOns.Common.Guesser.ShouldWarn(PlayerControl.LocalPlayer))
                    __instance.RoleBlurbText.text += "\n<size=75%><color=#ff5555>" + GetString("SaruWarningText") + "</color></size>";
            }
            else if (role.IsVanilla())
            {
                __instance.YouAreText.color = Utils.GetRoleColor(role);
                __instance.RoleText.color = Utils.GetRoleColor(role);
                __instance.RoleBlurbText.color = Utils.GetRoleColor(role);
            }

            foreach (var subRole in PlayerState.GetByPlayerId(PlayerControl.LocalPlayer.PlayerId).SubRoles)
            {
                if ((AddOnList.Get(subRole)?.StandsFor ?? CustomRoles.NotAssigned) != CustomRoles.NotAssigned) continue;
                __instance.RoleBlurbText.text += "\n" + Utils.ColorString(Utils.GetRoleColor(subRole), GetString($"{subRole.Key()}Info"));
            }
            __instance.RoleText.text = RoleText.GetRoleNameText(PlayerControl.LocalPlayer.PlayerId, showSubRole: false);

        }, 0.01f, "Override Role Text");
    }
}

[HarmonyPatch(typeof(IntroCutscene), nameof(IntroCutscene.CoBegin))]
[PatchBundle(PatchBundles.EveryMode)]
class CoBeginPatch
{
    static string lastSettingsDump;
    public static void Prefix()
    {
        if (VanillaHnsMeeting.Replaying) return;
        if (AmongUsClient.Instance.AmHost is false)
        {
            foreach (var pc in Main.AllPlayerControls)
            {
                var colorId = pc.Data.DefaultOutfit.ColorId;
                if (!Main.AllPlayerNames.ContainsKey(pc.PlayerId))
                    Main.AllPlayerNames[pc.PlayerId] = pc?.Data?.PlayerName;
                Main.PlayerColors[pc.PlayerId] = Palette.PlayerColors[colorId];
                pc.cosmetics.nameText.text = pc.name;
            }
        }

        if (!PatchBundleSet.StandardLive) VanillaHnsMatch.ReadRoles();

        var logger = Logger.Handler("Info");
        logger.Info("------------名前表示------------");
        foreach (var pc in Main.AllPlayerControls)
        {
            logger.Info($"{(pc.AmOwner ? "[*]" : ""),-3}{pc.PlayerId,-2}:{pc.name.PadRightV2(20)}:{pc.cosmetics.nameText.text}({Palette.ColorNames[pc.Data.DefaultOutfit.ColorId].ToString().Replace("Color", "")})");
            pc.cosmetics.nameText.text = pc.name;
        }
        logger.Info("----------役職割り当て----------");
        foreach (var pc in Main.AllPlayerControls)
        {
            logger.Info($"{(pc.AmOwner ? "[*]" : ""),-3}{pc.PlayerId,-2}:{pc?.Data?.PlayerName?.PadRightV2(20)}:{pc.GetAllRoleName().RemoveHtmlTags()}");
        }
        logger.Info("--------------環境--------------");
        foreach (var pc in Main.AllPlayerControls)
        {
            try
            {
                var text = pc.AmOwner ? "[*]" : "   ";
                text += $"{pc.PlayerId,-2}:{pc.Data?.PlayerName?.PadRightV2(20)}:{pc.GetClient()?.PlatformData?.Platform.ToString()?.Replace("Standalone", ""),-11}";
                if (Main.playerVersion.TryGetValue(pc.PlayerId, out PlayerVersion pv))
                    text += $":Mod({pv.forkId}/{pv.version}:{pv.tag})";
                else text += ":Vanilla";
                logger.Info(text);
            }
            catch (Exception ex)
            {
                Logger.Exception(ex, "Platform");
            }
        }
        var settings = new System.Text.StringBuilder();
        settings.Append("------------基本設定------------\n");
        foreach (var t in GameOptionsManager.Instance.CurrentGameOptions.ToHudString(GameData.Instance ? GameData.Instance.PlayerCount : 10).Split("\r\n").Skip(1))
            settings.Append(t).Append('\n');
        settings.Append("------------詳細設定------------\n");
        foreach (var o in OptionItem.AllOptions)
            if (o.IsShown() && (o.Parent == null ? !o.GetString().Equals("0%") : o.Parent.GetBool()))
                settings.Append(o.Parent == null ? o.Name.PadRightV2(40) : $"┗ {o.Name}".PadRightV2(41)).Append(':').Append(o.GetString().RemoveHtmlTags()).Append('\n');
        var dump = settings.ToString().TrimEnd('\n');
        logger.Info(dump == lastSettingsDump ? "------------設定------------ 前の試合と同じ" : dump);
        lastSettingsDump = dump;
        logger.Info("-------------その他-------------");
        logger.Info($"プレイヤー数: {Main.AllPlayerControls.Count()}人");

        Main.AllPlayerControls.Do(x => PlayerState.GetByPlayerId(x.PlayerId).InitTask(x));
        GameData.Instance.RecomputeTaskCounts();
        TaskState.InitialTotalTasks = GameData.Instance.TotalTasks;

        if (AmongUsClient.Instance.AmHost is false)
        {
            Utils.NotifyRoles();
        }

        GameStates.InGame = true;
    }
}

[HarmonyPatch(typeof(IntroCutscene), nameof(IntroCutscene.BeginCrewmate))]
[PatchBundle(PatchBundles.Standard)]
class BeginCrewmatePatch
{
    public static void Prefix(IntroCutscene __instance, ref Il2CppSystem.Collections.Generic.List<PlayerControl> teamToDisplay)
    {
        if (PlayerControl.LocalPlayer.Is(CustomRoleTypes.Neutral) || PlayerControl.LocalPlayer.GetScreenRole().IsMadmate() || (PlayerControl.LocalPlayer.IsLoneImpostor() && !PlayerControl.LocalPlayer.IsUnaware())
            || PlayerControl.LocalPlayer.GetScreenRole().IsCCLeaderRoles()
            || PlayerControl.LocalPlayer.GetScreenRole() == CustomRoles.GM)
        {
            var soloTeam = new Il2CppSystem.Collections.Generic.List<PlayerControl>();
            soloTeam.Add(PlayerControl.LocalPlayer);
            Modules.IntroMates.AddTo(soloTeam);
            teamToDisplay = soloTeam;
        }
        else if (AmongUsClient.Instance.AmHost && !SuddenDeath.Active && PlayerControl.LocalPlayer.GetScreenRole().GetCustomRoleTypes() == CustomRoleTypes.Impostor)
        {
            var team = new Il2CppSystem.Collections.Generic.List<PlayerControl>();
            team.Add(PlayerControl.LocalPlayer);
            foreach (var pc in Main.AllPlayerControls)
                if (Modules.IntroMates.ImpostorPair(PlayerControl.LocalPlayer, pc)) team.Add(pc);
            teamToDisplay = team;
        }
    }

    public static void Postfix(IntroCutscene __instance, ref Il2CppSystem.Collections.Generic.List<PlayerControl> teamToDisplay)
    {
        CustomRoles role = PlayerControl.LocalPlayer.GetScreenRole();

        if (role.GetRoleInfo()?.IntroSound is AudioClip introSound)
        {
            PlayerControl.LocalPlayer.Data.Role.IntroSound = introSound;
        }

        var pc = PlayerControl.LocalPlayer;
        if (teamToDisplay.Contains(pc) is false) teamToDisplay.Add(pc);

        int? knownImpostors = TownOfHostL.Roles.RoleAssignManager.KnownImpostorCount(TownOfHostL.Roles.PlayerCountComposition.CountedPlayers);
        int numImpostors = knownImpostors ?? 0;

        var crewTitle = role.GetCustomRoleTypes() switch { CustomRoleTypes.Crewmate => "Intro.CrewTitle", CustomRoleTypes.Impostor => "Intro.ImpostorTitle", _ => null };
        if (crewTitle != null && IsChanged(crewTitle, EditLang)) __instance.TeamTitle.text = GetString(crewTitle, EditLang);

        if (!Options.ChangeIntro.GetBool())
        {
            switch (role.GetCustomRoleTypes())
            {
                case CustomRoleTypes.Neutral:
                    __instance.TeamTitle.text = GetString("Neutral");
                    __instance.TeamTitle.color = Color.gray;
                    __instance.ImpostorText.gameObject.SetActive(true);
                    __instance.ImpostorText.text = GetString("NeutralInfo");
                    __instance.BackgroundBar.material.color = Color.gray;
                    StartFadeIntro(__instance, Color.gray, Utils.GetRoleColor(role));
                    break;

                case CustomRoleTypes.Madmate:
                    __instance.TeamTitle.text = GetString("Madmate");
                    __instance.TeamTitle.color = Utils.GetRoleColor(CustomRoles.Madmate);
                    __instance.ImpostorText.gameObject.SetActive(true);
                    __instance.ImpostorText.text = GetString("MadmateInfo");
                    StartFadeIntro(__instance, Palette.CrewmateBlue, Palette.ImpostorRed);
                    RoleBehaviour impostorRoleMad = null;
                    foreach (var r in RoleManager.Instance.AllRoles)
                    {
                        if (r.Role == RoleTypes.Impostor)
                        {
                            impostorRoleMad = r;
                            break;
                        }
                    }
                    if (impostorRoleMad != null)
                        PlayerControl.LocalPlayer.Data.Role.IntroSound = impostorRoleMad.IntroSound;
                    break;
            }

            var roleInfo = role.GetRoleInfo();
            if (roleInfo?.IntroTeam is CustomRoles team)
            {
                __instance.TeamTitle.text = Utils.GetRoleName(team);
                __instance.TeamTitle.color = Utils.GetRoleColor(team);
                __instance.ImpostorText.gameObject.SetActive(true);
                __instance.ImpostorText.text = Modules.RoleMoves.IsTeamRole(team) ? GetString("CraftTeam.Intro") : GetString($"Team{team.Key()}");
                __instance.BackgroundBar.material.color = Utils.GetRoleColor(team);
            }
            if (roleInfo?.IntroShowsImpostorCount == true)
            {
                __instance.ImpostorText.gameObject.SetActive(true);
                SetImpostorCountText(__instance, knownImpostors);
            }
        }
        else
        {
            switch (role.GetCustomRoleTypes())
            {
                case CustomRoleTypes.Neutral:
                    __instance.TeamTitle.text = Utils.GetRoleName(role);
                    __instance.TeamTitle.color = Utils.GetRoleColor(role);
                    __instance.ImpostorText.gameObject.SetActive(true);
                    __instance.ImpostorText.text = role.GetRoleInfo()?.IntroTeam is CustomRoles team
                        ? Modules.RoleMoves.IsTeamRole(team) ? string.Format(GetString("CraftTeam.IntroOf"), Utils.GetRoleName(team)) : GetString($"Team{team.Key()}")
                        : GetString("NeutralInfo");
                    __instance.BackgroundBar.material.color = Utils.GetRoleColor(role);
                    break;

                case CustomRoleTypes.Madmate:
                    __instance.TeamTitle.text = GetString("Madmate");
                    __instance.TeamTitle.color = Utils.GetRoleColor(CustomRoles.Madmate);
                    __instance.ImpostorText.gameObject.SetActive(true);
                    __instance.ImpostorText.text = GetString("TeamImpostor");
                    StartFadeIntro(__instance, Palette.CrewmateBlue, Palette.ImpostorRed);
                    break;
            }
        }

        switch (role)
        {
            case var r when r.IsLoneImpostor():
                __instance.TeamTitle.text = GetString("Impostor");
                __instance.TeamTitle.color = Palette.ImpostorRed;
                __instance.ImpostorText.gameObject.SetActive(false);
                __instance.BackgroundBar.material.color = Palette.ImpostorRed;
                break;

            case var r when r.IsCrewmate() && r.GetRoleInfo()?.IntroAsCrewmate == true:
                __instance.BackgroundBar.material.color = Palette.CrewmateBlue;
                SetImpostorCountText(__instance, knownImpostors);
                break;

            case var r when r.GetCustomRoleTypes() == CustomRoleTypes.Crewmate && r.GetRoleInfo()?.IntroTeam == null:
                SetImpostorCountText(__instance, knownImpostors);
                break;

            case CustomRoles.GM:
                __instance.TeamTitle.text = "GM";
                __instance.TeamTitle.color = Utils.GetRoleColor(role);
                __instance.BackgroundBar.material.color = Utils.GetRoleColor(role);
                __instance.ImpostorText.gameObject.SetActive(false);
                StartFadeIntro(__instance, Color.gray, Utils.GetRoleColor(role));
                break;

            case var r when r.IsSpectator():
                __instance.TeamTitle.text = Utils.GetRoleName(role);
                __instance.TeamTitle.color = Utils.GetRoleColor(role);
                __instance.BackgroundBar.material.color = Utils.GetRoleColor(role);
                __instance.ImpostorText.gameObject.SetActive(false);
                break;
        }

        if (ModeCatalog.IsCatchCat)
        {
            if (role.IsCCLeaderRoles())
            {
                __instance.TeamTitle.text = GetString("CCLeaderIntro");
                __instance.TeamTitle.color = Color.red;
                __instance.ImpostorText.gameObject.SetActive(true);
                __instance.ImpostorText.text = GetString("CCLeaderIntro2");
                __instance.BackgroundBar.material.color = Color.red;
                __instance.RoleBlurbText.text = GetString("CCLeaderIntro2");

                RoleBehaviour impostorRole = null;
                foreach (var r in RoleManager.Instance.AllRoles)
                {
                    if (r.Role == RoleTypes.Impostor)
                    {
                        impostorRole = r;
                        break;
                    }
                }
                if (impostorRole != null)
                    PlayerControl.LocalPlayer.Data.Role.IntroSound = impostorRole.IntroSound;
            }
            else
            {
                __instance.TeamTitle.text = GetString("CCNoCatIntro");
                __instance.TeamTitle.color = Utils.GetRoleColor(role);
                __instance.ImpostorText.gameObject.SetActive(true);
                __instance.ImpostorText.text = GetString("CCNoCatIntro2");
                __instance.BackgroundBar.material.color = Color.white;
                __instance.RoleBlurbText.text = GetString("CCNoCatIntro2");

                RoleBehaviour crewmateRole = null;
                foreach (var r in RoleManager.Instance.AllRoles)
                {
                    if (r.Role == RoleTypes.Crewmate)
                    {
                        crewmateRole = r;
                        break;
                    }
                }
                if (crewmateRole != null)
                    PlayerControl.LocalPlayer.Data.Role.IntroSound = crewmateRole.IntroSound;
            }
        }

        if (Input.GetKey(KeyCode.RightShift))
        {
            __instance.TeamTitle.text = Main.ModName;
            __instance.ImpostorText.gameObject.SetActive(true);
            __instance.ImpostorText.text = "https://github.com/haru03741-glitch/TownOfHost_L" +
                "\r\nOut Now on Github";
            __instance.TeamTitle.color = Color.cyan;
            StartFadeIntro(__instance, Color.cyan, Color.yellow);
        }
        if (Input.GetKey(KeyCode.RightControl))
        {
            __instance.TeamTitle.text = "Discord Server";
            __instance.ImpostorText.gameObject.SetActive(true);
            __instance.ImpostorText.text = "https://discord.gg/Bv8XRBvCXW";
            __instance.TeamTitle.color = Color.magenta;
            StartFadeIntro(__instance, Color.magenta, Color.magenta);
        }
    }

    private static void SetImpostorCountText(IntroCutscene __instance, int? count)
    {
        if (count is not int n || n <= 0)
        {
            __instance.ImpostorText.gameObject.SetActive(false);
            return;
        }
        var tc = DestroyableSingleton<TranslationController>.Instance;
        __instance.ImpostorText.gameObject.SetActive(true);
        __instance.ImpostorText.text = (n == 1 ? tc.GetString(StringNames.NumImpostorsS) : string.Format(tc.GetString(StringNames.NumImpostorsP), n))
            .Replace("[FF1919FF]", "<color=#FF1919FF>").Replace("[]", "</color>");
    }

    private static void StartFadeIntro(IntroCutscene __instance, Color start, Color end)
    {
        const float Step = 0.02f;
        const float Duration = 0.5f;
        void Tick(float elapsed)
        {
            if (__instance == null || elapsed > Duration) return;
            __instance.BackgroundBar.material.color = Color.Lerp(start, end, elapsed / Duration);
            _ = new LateTask(() => Tick(elapsed + Step), Step, "");
        }
        _ = new LateTask(() => Tick(Step), 2f, "");
    }
}

[HarmonyPatch(typeof(IntroCutscene), nameof(IntroCutscene.BeginImpostor))]
[PatchBundle(PatchBundles.Standard)]
class BeginImpostorPatch
{
    public static bool Prefix(IntroCutscene __instance, ref Il2CppSystem.Collections.Generic.List<PlayerControl> yourTeam)
    {
        if (PlayerControl.LocalPlayer.GetScreenRole().GetRoleInfo()?.IntroAsCrewmate == true)
        {
            yourTeam = new Il2CppSystem.Collections.Generic.List<PlayerControl>();
            yourTeam.Add(PlayerControl.LocalPlayer);
            foreach (var pc in Main.AllPlayerControls)
            {
                if (!pc.AmOwner) yourTeam.Add(pc);
            }
            __instance.BeginCrewmate(yourTeam);
            TownOfHostL.Platform.GameApiCompat.SetIntroOverlayColor(__instance, Palette.CrewmateBlue);
            return false;
        }

        var localRole = PlayerControl.LocalPlayer.GetScreenRole();
        if (localRole.GetCustomRoleTypes() == CustomRoleTypes.Impostor || localRole.IsLoneImpostor())
        {
            BeginCrewmatePatch.Prefix(__instance, ref yourTeam);
            return true;
        }

        BeginCrewmatePatch.Prefix(__instance, ref yourTeam);
        return true;
    }

    public static void Postfix(IntroCutscene __instance, ref Il2CppSystem.Collections.Generic.List<PlayerControl> yourTeam)
    {
        var role = PlayerControl.LocalPlayer.GetScreenRole();
        if (role.GetCustomRoleTypes() != CustomRoleTypes.Impostor && !role.IsLoneImpostor())
        {
            BeginCrewmatePatch.Postfix(__instance, ref yourTeam);
        }
    }
}

[HarmonyPatch]
[PatchBundle(PatchBundles.EveryMode)]
class IntroCutsceneDestroyPatch
{
    private static void SpawnRandomly(System.Collections.Generic.IEnumerable<PlayerControl> players, bool firstFixed)
    {
        switch (GameMap.Base)
        {
            case MapNames.Skeld:
                if (Options.RandomSpawn_Skeld.GetBool() && !(firstFixed && Options.FirstFixedSpawn_Skeld.GetBool()))
                    players.Do(new RandomSpawn.SkeldSpawnMap().RandomTeleport);
                break;
            case MapNames.MiraHQ:
                if (Options.RandomSpawn_MiraHQ.GetBool() && !(firstFixed && Options.FirstFixedSpawn_MiraHQ.GetBool()))
                    players.Do(new RandomSpawn.MiraHQSpawnMap().RandomTeleport);
                break;
            case MapNames.Polus:
                if (Options.RandomSpawn_Polus.GetBool() && !(firstFixed && Options.FirstFixedSpawn_Polus.GetBool()))
                    players.Do(new RandomSpawn.PolusSpawnMap().RandomTeleport);
                break;
            case MapNames.Fungle:
                if (Options.RandomSpawn_Fungle.GetBool() && !(firstFixed && Options.FirstFixedSpawn_Fungle.GetBool()))
                    players.Do(new RandomSpawn.FungleSpawnMap().RandomTeleport);
                break;
        }
    }

    static System.Reflection.MethodBase TargetMethod() => TownOfHostL.Platform.IntroEndTarget.Method;
    public static void Postfix()
    {
        if (!GameStates.IsInGame || VanillaHnsMeeting.Replaying) return;

        Main.introDestroyed = true;
        Main.IntroEndTime = DateTime.Now;
        if (!PatchBundleSet.StandardLive)
        {
            if (!AmongUsClient.Instance.AmHost) return;
            VanillaHnsMatch.StartGM();
            Modules.AddonRules.OnGameStart();
            var hiders = Main.AllPlayerControls.Where(pc => pc.Data?.Role != null && !pc.Data.Role.IsImpostor).ToArray();
            SpawnRandomly(hiders, firstFixed: false);
            if (GameMap.IsAirship && Options.RandomSpawn_Airship.GetBool()) hiders.Do(new RandomSpawn.AirshipSpawnMap().RandomTeleport);
            return;
        }
        if (AmongUsClient.Instance.AmHost) Modules.Net.OutfitSync.FlushPending();
        if (AmongUsClient.Instance.AmHost) Modules.IntroSelfRole.OnHostIntroEnd();
        if (AmongUsClient.Instance.AmHost)
        {
            if (!GameMap.IsAirship)
            {
                Main.AllPlayerControls.Do(pc =>
                {
                    if (!Modules.IntroSelfRole.HasOwnCooldowns(pc)) pc.RpcResetAbilityCooldown(channel: ExtendedPlayerControl.IntroCooldownChannel);
                });
                _ = new LateTask(() =>
                {
                    Main.AllPlayerControls.Do(pc =>
                    {
                        if (!Modules.IntroSelfRole.HasOwnCooldowns(pc)) Modules.InitialKillCooldown.Start(pc, 2f, ExtendedPlayerControl.IntroCooldownChannel);
                    });
                }, 2f, "FixKillCooldownTask");
            }

            if (PlayerControl.LocalPlayer.GetScreenRole().IsSpectator())
            {
                PlayerControl.LocalPlayer.RpcExile();
                PlayerState.GetByPlayerId(PlayerControl.LocalPlayer.PlayerId).SetDead(CustomDeathReason.etc);
                _ = new LateTask(() =>
                {
                    var gm = PlayerControl.LocalPlayer;
                    if (gm == null || !GameStates.IsInGame || !gm.GetCustomRole().IsSpectator()) return;
                    if (gm.Data?.Role != null && gm.Data.Role.Role is RoleTypes.CrewmateGhost) return;
                    gm.RpcSetRoleNormal(RoleTypes.CrewmateGhost, canOverrideRole: true);
                }, 1f, "SpectatorGhostRole");
            }

            SpawnRandomly(Main.AllPlayerControls, firstFixed: true);

            var roleInfo = PlayerControl.LocalPlayer.GetScreenRole().GetRoleInfo();
            var amDesyncImpostor = roleInfo?.IsDesyncImpostor == true;
            if (amDesyncImpostor)
            {
                PlayerControl.LocalPlayer.Data.Role.AffectedByLightAffectors = false;
            }

            foreach (var kvp in PlayerState.AllPlayerStates)
            {
                kvp.Value.IsBlackOut = false;
            }

            _ = new LateTask(() =>
            {
                Utils.NotifyRoles(ForceLoop: true);
            }, 1.25f, "NotifyRoles");
        }
        else
        {
            var roleInfo = PlayerControl.LocalPlayer.GetScreenRole().GetRoleInfo();
            var amDesyncImpostor = roleInfo?.IsDesyncImpostor == true;
            if (amDesyncImpostor)
            {
                PlayerControl.LocalPlayer.Data.Role.AffectedByLightAffectors = false;
            }
        }

        Logger.Info("OnDestroy", "IntroCutscene");
    }
}