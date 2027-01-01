using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using HarmonyLib;
using UnityEngine;

using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Templates;
using static TownOfHostL.Translator;
using TownOfHostL.Roles.Neutral;

using TownOfHostL.Core.Modes;

namespace TownOfHostL;

[HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.OnGameEnd))]
[PatchBundle(PatchBundles.EveryMode)]
class EndGamePatch
{
    public static Dictionary<byte, string> SummaryText = new();
    public static string KillLog = "";
    public static void Postfix(AmongUsClient __instance, [HarmonyArgument(0)] ref EndGameResult endGameResult)
    {
        try
        {
            GameStates.InGame = false;

            Logger.Info("-----------ゲーム終了-----------", "Phase");
            if (!AmongUsClient.Instance.AmHost && !GameStates.IsModHost) return;
            bool standard = PatchBundleSet.StandardLive;
            if (!standard) VanillaHnsMatch.SetWinners(endGameResult.GameOverReason);
            SummaryText = new();
            foreach (var id in PlayerState.AllPlayerStates.Keys)
            {
                try { SummaryText[id] = Utils.SummaryTexts(id, false); }
                catch (Exception ex) { SummaryText[id] = $"{id}"; Logger.Exception(ex, "EndGamePatch.SummaryTexts"); }
            }

            Main.ShowChangeMainRole.Clear();
            Modules.MessageStyle.KeepTasks();

            static void Record(Action action, string tag)
            {
                try { action(); }
                catch (Exception ex) { Logger.Exception(ex, tag); }
            }
            Record(() => { Modules.GameLog.Finish(); KillLog = Modules.GameLog.LastText; }, "GameLog.Finish");
            if (AmongUsClient.Instance.AmHost) Record(Modules.JoinGuard.OnGameEnd, "JoinGuard.OnGameEnd");
            Record(Modules.MeetingExtras.OnGameEnd, "MeetingExtras.OnGameEnd");
            Record(CoLog.OnGameEnd, "CoLog.OnGameEnd");
            Record(Modules.PlayerStats.OnGameEnd, "PlayerStats.OnGameEnd");
            var overReason = endGameResult.GameOverReason;
            Record(() => Modules.Net.VcBotLink.OnGameEnd(overReason), "VcBotLink.OnGameEnd");

            if (standard) EndGameResult.CachedWinners = new Il2CppSystem.Collections.Generic.List<CachedPlayerData>();
            Main.winnerList = new();
            foreach (var pc in ResolveWinners())
            {
                if (standard) EndGameResult.CachedWinners.Add(new CachedPlayerData(pc.Data));
                Main.winnerList.Add(pc.PlayerId);
            }

            Main.VisibleTasksCount = false;
            if (AmongUsClient.Instance.AmHost) RoomOptions.Exit("試合の終わり");
            CustomRoleManager.Dispose();

            Logger.Info("■■■■ゲーム結果■■■■", "EndGame");
            List<byte> cloneRoles = new(PlayerState.AllPlayerStates.Keys);
            foreach (var id in Main.winnerList)
            {
                Logger.Info($"★ {SummaryText[id].RemoveColorTags()}", "EndGame");
                cloneRoles.Remove(id);
            }
            foreach (var id in cloneRoles)
            {
                Logger.Info($"　 {SummaryText[id].RemoveColorTags()}", "EndGame");
            }
        }
        catch (Exception ex)
        {
            Logger.Error($"EndGamePatch.Postfix で例外: {ex.Message}", "EndGamePatch");
            Logger.Exception(ex, "EndGamePatch");
            if (AmongUsClient.Instance.AmHost) RoomOptions.Exit("試合の終わり (例外の後)");
            try { CustomRoleManager.Dispose(); }
            catch (Exception e) { Logger.Exception(e, "EndGamePatch.Dispose"); }
        }
    }
    public static List<PlayerControl> ResolveWinners()
    {
        var winner = new List<PlayerControl>();
        foreach (var pc in Main.AllPlayerControls)
        {
            if (CustomWinnerHolder.WinnerIds.Contains(pc.PlayerId)) winner.Add(pc);
        }
        foreach (var team in CustomWinnerHolder.WinnerRoles)
        {
            winner.AddRange(Main.AllPlayerControls.Where(p => p.Is(team) && !winner.Any(x => x.PlayerId == p.PlayerId)));
        }
        foreach (var pc in Main.AllPlayerControls)
        {
            if (CustomWinnerHolder.CantWinPlayerIds.Contains(pc.PlayerId)) winner.RemoveAll(x => x.PlayerId == pc.PlayerId);
        }

        if (CustomWinnerHolder.WinnerTeam != CustomWinner.Draw && CustomWinnerHolder.WinnerTeam != CustomWinner.None)
            winner = ModeCatalog.Current.ResolveOutroWinners(winner);

        if (CustomWinnerHolder.WinnerTeam is not CustomWinner.Draw)
            winner.RemoveAll(pc => pc.GetCustomRole().IsSpectator());
        return winner;
    }
}

[HarmonyPatch(typeof(EndGameManager), nameof(EndGameManager.SetEverythingUp))]
[PatchBundle(PatchBundles.EveryMode)]
class SetEverythingUpPatch
{
    public static string LastWinsText = "";

    public static void Postfix(EndGameManager __instance)
    {
        try
        {
            if (__instance == null) return;
            if (!AmongUsClient.Instance.AmHost && !Main.playerVersion.ContainsKey(0) && !Modules.Net.ModClientSync.EndReady) return;

            var WinnerTextObject = UnityEngine.Object.Instantiate(__instance.WinText.gameObject);
            WinnerTextObject.transform.position = new(__instance.WinText.transform.position.x, __instance.WinText.transform.position.y - 0.5f, __instance.WinText.transform.position.z);
            WinnerTextObject.transform.localScale = new(0.6f, 0.6f, 0.6f);
            var WinnerText = WinnerTextObject.GetComponent<TMPro.TextMeshPro>();
            WinnerText.fontSizeMin = 3f;
            WinnerText.text = "";

            string CustomWinnerText = "";
            string AdditionalWinnerText = "";
            string CustomWinnerColor = Utils.GetRoleColorCode(CustomRoles.Crewmate);

            var winnerRole = (CustomRoles)CustomWinnerHolder.WinnerTeam;
            if (winnerRole >= 0 && !SuddenDeath.IsTeamWinner(CustomWinnerHolder.WinnerTeam))
            {
                CustomWinnerText = Utils.GetRoleName(winnerRole);
                CustomWinnerColor = Utils.GetRoleColorCode(winnerRole);
                if (winnerRole.IsNeutral())
                {
                    __instance.BackgroundBar.material.color = Utils.GetRoleColor(winnerRole);
                }
            }
            if (AmongUsClient.Instance.AmHost && PlayerState.GetByPlayerId(0).GetNowMainRole() is var hostRole && hostRole.IsSpectator())
            {
                __instance.WinText.text = "Game Over";
                __instance.WinText.color = Utils.GetRoleColor(hostRole);
                __instance.BackgroundBar.material.color = Utils.GetRoleColor(hostRole);
            }
            switch (CustomWinnerHolder.WinnerTeam)
            {
                case CustomWinner.Crewmate:
                    CustomWinnerColor = Utils.GetRoleColorCode(CustomRoles.Engineer);
                    break;
                case CustomWinner.Terrorist:
                    __instance.Foreground.material.color = Color.red;
                    break;
                case CustomWinner.Lovers:
                    __instance.BackgroundBar.material.color = Utils.GetRoleColor(CustomRoles.Lovers);
                    break;
                case CustomWinner.Draw:
                    __instance.WinText.text = GetString("ForceEnd");
                    __instance.WinText.color = Color.white;
                    __instance.BackgroundBar.material.color = Color.gray;
                    WinnerText.text = GetString("ForceEndText");
                    WinnerText.color = Color.gray;
                    break;
                case CustomWinner.None:
                    __instance.WinText.text = "";
                    __instance.WinText.color = Color.black;
                    __instance.BackgroundBar.material.color = Color.gray;
                    WinnerText.text = GetString("EveryoneDied");
                    WinnerText.color = Color.gray;
                    break;
            }

            foreach (var addWinnerRole in CustomWinnerHolder.AdditionalWinnerRoles)
            {
                var addWinnerName = Utils.GetRoleName(addWinnerRole);
                AdditionalWinnerText += "＆" + Utils.ColorString(Utils.GetRoleColor(addWinnerRole), addWinnerName);
            }
            if (CustomWinnerHolder.WinnerTeam is not CustomWinner.Draw and not CustomWinner.None)
            {
                string headline = !AmongUsClient.Instance.AmHost ? Modules.Net.ModClientSync.EndHeadline : PatchBundleSet.StandardLive ? "" : VanillaHideAndSeekRoles.Headline;
                if (ModeCatalog.IsCatchCat)
                {
                    if (CustomWinnerHolder.WinnerTeam == CustomWinner.RedL)     WinnerText.text = $"<color={CustomWinnerColor}>{GetString("CCRedWin")}</color>";
                    if (CustomWinnerHolder.WinnerTeam == CustomWinner.BlueL)    WinnerText.text = $"<color={CustomWinnerColor}>{GetString("CCBlueWin")}</color>";
                    if (CustomWinnerHolder.WinnerTeam == CustomWinner.YellowL)  WinnerText.text = $"<color={CustomWinnerColor}>{GetString("CCYellowWin")}</color>";
                }
                else if (headline != "")
                    WinnerText.text = $"<color={CustomWinnerColor}>{headline}</color>";
                else if (SuddenDeath.TryGetTeamWinText(out var teamWinText))
                    WinnerText.text = teamWinText;
                else
                    WinnerText.text = $"<color={CustomWinnerColor}>{CustomWinnerText}{AdditionalWinnerText}{GetString("Win")}</color>";
            }
            LastWinsText = WinnerText.text;
            LastWinsText = LastWinsText.RemoveHtmlTags();
            if (AmongUsClient.Instance.AmHost)
            {
                var toWebhook = Modules.DiscordWebhook.PrepareResult();
                var toVcBot = Modules.Net.VcBotLink.PrepareResult();
                Modules.MatchCard.Make(image =>
                {
                    toWebhook?.Invoke(image);
                    toVcBot?.Invoke(image);
                });
            }

            var Pos = Camera.main?.ViewportToWorldPoint(new Vector3(0f, 1f, Camera.main.nearClipPlane)) ?? Vector3.zero;

            StringBuilder sb = new($"{GetString("RoleSummaryText")}");
            List<byte> cloneRoles = new(PlayerState.AllPlayerStates.Keys);
            foreach (var id in Main.winnerList)
            {
                sb.Append($"\n<color={CustomWinnerColor}>★</color> ").Append(EndGamePatch.SummaryText[id]);
                cloneRoles.Remove(id);
            }
            foreach (var id in cloneRoles)
            {
                sb.Append($"\n　 ").Append(EndGamePatch.SummaryText[id]);
            }
            var RoleSummary = TMPTemplate.Create(
                "RoleSummaryText",
                sb.ToString(),
                Color.white,
                1.25f,
                TMPro.TextAlignmentOptions.TopLeft,
                setActive: true);
            if (RoleSummary != null && __instance.Navigation != null && __instance.Navigation.ExitButton != null)
                RoleSummary.transform.position = new Vector3(__instance.Navigation.ExitButton.transform.position.x + -0.05f, Pos.y - 0.13f, -15f);
            if (RoleSummary != null) RoleSummary.transform.localScale = new Vector3(1f, 1f, 1f);
        }
        catch (Exception ex)
        {
            Logger.Error($"SetEverythingUpPatch.Postfix で例外: {ex.Message}", "SetEverythingUpPatch");
            Logger.Exception(ex, "SetEverythingUpPatch");
        }
    }
}