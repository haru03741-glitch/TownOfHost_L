using System;
using System.Collections.Generic;
using AmongUs.GameOptions;
using TownOfHostL.Attributes;
using TownOfHostL.Roles.Core;
using UnityEngine;

namespace TownOfHostL.Modules;

public static class IntroTeamLabel
{
    private const float HoldSeconds = 7f;
    private const string FontName = "NotoSansJP-Regular SDF";
    private const float MaxLineWidth = 34f;

    private static readonly Dictionary<byte, string> labels = new();
    private static int generation;

    [GameModuleInitializer]
    public static void Init()
    {
        labels.Clear();
        generation++;
    }

    public static bool Holds(PlayerControl player, PlayerControl seer)
        => labels.Count > 0 && player.PlayerId == seer.PlayerId && labels.ContainsKey(seer.PlayerId)
            && !GameStates.IsLobby && !MeetingHud.Instance;

    public static string LabelOf(byte playerId) => labels[playerId];

    public static void Begin(PlayerControl pc, RoleTypes shownRole)
    {
        if (SuddenDeath.Active)
        {
            if (pc.AmOwner || pc.IsModClient()) return;
            Hold(pc, ComposeSudden(pc));
            byte id = pc.PlayerId;
            int gen = generation;
            _ = new LateTask(() =>
            {
                if (gen == generation && labels.ContainsKey(id) && Utils.GetPlayerById(id) is { } late && !IntroRolePage.HoldsNames(id))
                    late.RpcSetNamePrivate(NameNow(late), true, late, force: true);
            }, 1.2f, "IntroTeamLabel.Sudden");
            return;
        }
        if (Options.CurrentGameMode != CustomGameMode.Standard || pc.AmOwner || pc.IsModClient()) return;
        if (!RoleView.IsKillerRole(shownRole)) return;
        var role = pc.GetRoleClass()?.DisplayedRole ?? pc.GetScreenRole();
        bool mad = pc.GetScreenRole().IsMadmate() && role.IsMadmate();
        if (!mad && (!pc.GetScreenRole().IsNeutral() || !role.IsNeutral() || role.IsImpostor())) return;

        Hold(pc, Compose(pc, role));
    }

    private static void Hold(PlayerControl pc, string label)
    {
        labels[pc.PlayerId] = label;
        pc.RpcSetNamePrivate(NameNow(pc), true, pc, force: true);
        Logger.Info($"{pc.PlayerId} へイントロの文を送る ({label.Length} 字)", nameof(IntroTeamLabel));
        EndAt(pc.PlayerId, Time.realtimeSinceStartup + HoldSeconds, generation);
    }

    public static void OnLateDataSent()
    {
        if (labels.Count == 0) return;
        ResendAll();
        int gen = generation;
        _ = new LateTask(() =>
        {
            if (gen == generation) ResendAll();
        }, 0.3f, "IntroTeamLabel.Resend");
    }

    private static void ResendAll()
    {
        foreach (var id in new List<byte>(labels.Keys))
        {
            var pc = Utils.GetPlayerById(id);
            if (pc != null && pc.Data != null && !pc.Data.Disconnected && !IntroRolePage.HoldsNames(id))
                pc.RpcSetNamePrivate(NameNow(pc), true, pc, force: true);
        }
    }

    private static void EndAt(byte id, float time, int gen)
    {
        _ = new LateTask(() =>
        {
            if (gen != generation) return;
            if (Time.realtimeSinceStartup < time) EndAt(id, time, gen);
            else End(id);
        }, Mathf.Clamp(time - Time.realtimeSinceStartup, 0f, 0.1f), "");
    }

    private static void End(byte id)
    {
        if (!labels.Remove(id) || !GameStates.IsInGame) return;
        var pc = Utils.GetPlayerById(id);
        if (pc == null || pc.Data == null || pc.Data.Disconnected) return;
        if (IntroRolePage.HoldsNames(id)) return;
        pc.RpcSetNamePrivate(NameNow(pc), true, pc, force: true);
    }

    private static string NameNow(PlayerControl pc)
        => Main.LastNotifyNames.TryGetValue((pc.PlayerId, pc.PlayerId), out var name) && !string.IsNullOrEmpty(name) ? name : PlainName(pc);

    private static string PlainName(PlayerControl pc)
        => Main.AllPlayerNames.TryGetValue(pc.PlayerId, out var plain) ? plain : pc.Data.PlayerName;

    private static string Compose(PlayerControl pc, CustomRoles role)
    {
        string color = IntroRolePage.Readable(Utils.GetRoleColor(role));
        return PlainName(pc).RemoveHtmlTags()
            + $"<line-height=0><br><font=\"{FontName}\">"
            + Line(Translator.GetString("IntroTeamLabel.Not"), 140, 16.3f, "#fff")
            + Line(Translator.GetString(role.IsMadmate() ? "Madmate" : "IntroTeamLabel.Neutral"), 330, 12.4f, color)
            + (role == CustomRoles.Madmate ? "" : Line(Utils.GetRoleName(role), 110, -1.6f, color));
    }

    private static string ComposeSudden(PlayerControl pc)
    {
        string color = "#" + TownOfHostL.Platform.HtmlColor.ToRgb(SuddenDeath.ModeColor);
        return PlainName(pc).RemoveHtmlTags()
            + $"<line-height=0><br><font=\"{FontName}\">"
            + Line(Translator.GetString("IntroTeamLabel.Not"), 140, 16.3f, "#fff")
            + Line(Translator.GetString("Intro.SuddenTitle"), 330, 12.4f, color)
            + Line(Translator.GetString("SuddenDeathIntro"), 110, -1.6f, color);
    }

    private static string Line(string text, int size, float raise, string color)
    {
        float width = 0f;
        foreach (char c in text.RemoveHtmlTags()) width += c < 0x250 ? 0.6f : 1f;
        if (width * size / 100f > MaxLineWidth) size = (int)(MaxLineWidth * 100f / width);
        return FormattableString.Invariant($"<voffset={raise:0.##}em><size={size}%><color={color}>{text}</color></size></voffset><br>");
    }
}
