using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using static TownOfHostL.Translator;
using TownOfHostL.Roles.Core;

namespace TownOfHostL.Modules;

/// <remarks>
/// 検出の流れは TownOfHost-hamo (rar006/TownOfHost-hamo@f7b00a9e Modules/AfkDetector.cs) を、
/// 警告の猶予・結果の選択・足止め中を除く条件は EndlessHostRoles (Modules/AFKDetector.cs) を元にした。
/// </remarks>
public static class AfkDetector
{
    public static OptionItem Enabled;
    public static OptionItem Seconds;
    public static OptionItem KickInLobby;
    public static OptionItem Consequence;
    public static OptionItem Tag;
    public static OptionItem TagSeconds;

    enum Result { Notify, Kick, Suicide }
    static readonly string[] results = { "AfkResult.Notify", "AfkResult.Kick", "AfkResult.Suicide" };

    const float WarningSeconds = 15f;
    const string TagText = "<size=75%><color=#ffcc55>[AFK]</color></size>";
    const string LobbyTag = "\r\n" + TagText;

    public static void SetupCustomOption()
    {
        Enabled = StringOptionItem.Create("AfkDetect", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false)
            .SetColor(new Color32(0, 255, 165, 255))
            .SetGameMode(CustomGameMode.All)
            .SetAnyMode();
        Seconds = IntegerOptionItem.Create("AfkDetectSeconds", new(30, 600, 10), 120, TabGroup.ModMainSettings, false).SetParent(Enabled)
            .SetValueFormat(OptionFormat.Seconds)
            .SetGameMode(CustomGameMode.All);
        KickInLobby = StringOptionItem.Create("AfkKickInLobby", new string[] { "ColoredOff", "ColoredOn" }, 0, TabGroup.ModMainSettings, false).SetParent(Enabled)
            .SetGameMode(CustomGameMode.All);
        Consequence = StringOptionItem.Create("AfkConsequence", results, 0, TabGroup.ModMainSettings, false).SetParent(Enabled)
            .SetGameMode(CustomGameMode.All);
        Tag = StringOptionItem.Create("AfkTag", new string[] { "ColoredOff", "ColoredOn" }, 1, TabGroup.ModMainSettings, false)
            .SetColor(new Color32(255, 204, 85, 255))
            .SetGameMode(CustomGameMode.All)
            .SetAnyMode();
        TagSeconds = IntegerOptionItem.Create("AfkTagSeconds", new(10, 300, 5), 60, TabGroup.ModMainSettings, false).SetParent(Tag)
            .SetValueFormat(OptionFormat.Seconds)
            .SetGameMode(CustomGameMode.All);
    }

    sealed class Track
    {
        public Vector2 Position;
        public float StillSince;
        public float WarnedAt = -1f;
        public bool Done;
        public bool Tagged;
    }
    static readonly Dictionary<byte, Track> tracks = new();
    static float checkTimer;
    static bool wasCounting;

    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
    [HarmonyPatch(typeof(HudManager), nameof(HudManager.Update))]
    static class HudUpdatePatch
    {
        public static void Postfix()
        {
            if (AmongUsClient.Instance == null || !AmongUsClient.Instance.AmHost || Enabled == null || !(Enabled.GetBool() || Tag.GetBool()))
            {
                if (tracks.Count > 0)
                {
                    tracks.Clear();
                    if (GameStates.IsInTask) Utils.NotifyRoles(ForceLoop: true);
                }
                return;
            }
            var counting = GameStates.IsLobby
                // かくれんぼは動かずに隠れるのが遊びなので、試合中は数えない
                || (TownOfHostL.Core.Modes.PatchBundleSet.StandardLive && GameStates.IsInTask && !GameStates.Intro && !GameStates.IsMeeting && ExileController.Instance == null);
            if (!counting) { wasCounting = false; return; }
            if (!wasCounting) { tracks.Clear(); wasCounting = true; }

            checkTimer += Time.deltaTime;
            if (checkTimer < 1f) return;
            checkTimer = 0f;
            try { Check(); }
            catch (System.Exception ex) { Logger.Exception(ex, nameof(AfkDetector)); }
        }
    }

    static void Check()
    {
        var limit = Seconds.GetInt();
        var now = Time.time;
        var lobby = GameStates.IsLobby;
        var applied = false;
        var detect = Enabled.GetBool();
        var tagAfter = Tag.GetBool() ? Mathf.Max(5, TagSeconds.GetInt()) : float.MaxValue;
        var changed = false;
        foreach (var pc in PlayerControl.AllPlayerControls)
        {
            if (pc == null || pc.Data == null || pc.Data.Disconnected || TownOfHostL.Core.CustomNetObject.Is(pc)) continue;
            if (!lobby && (!pc.IsAlive() || PlayerSpeed.Get(pc.PlayerId) <= 0.0001f))
            {
                if (tracks.Remove(pc.PlayerId, out var gone)) changed |= gone.Tagged;
                continue;
            }
            var pos = pc.GetTruePosition();
            if (!tracks.TryGetValue(pc.PlayerId, out var t))
            {
                tracks[pc.PlayerId] = new Track { Position = pos, StillSince = now };
                continue;
            }
            if (Vector2.Distance(pos, t.Position) > 0.1f)
            {
                if (t.WarnedAt >= 0f && !t.Done) Utils.SendMessage(GetString("AfkRecovered"), pc.PlayerId);
                t.Position = pos;
                t.StillSince = now;
                t.WarnedAt = -1f;
                t.Done = false;
                if (t.Tagged) Logger.Info($"{pc.PlayerId} の [AFK]: False", nameof(AfkDetector));
                changed |= t.Tagged;
                t.Tagged = false;
                continue;
            }
            var tag = now - t.StillSince >= tagAfter;
            if (tag != t.Tagged)
            {
                changed = true;
                t.Tagged = tag;
                Logger.Info($"{pc.PlayerId} の [AFK]: {tag}", nameof(AfkDetector));
            }
            if (!detect || pc.AmOwner || t.Done || now - t.StillSince < limit) continue;

            if (lobby)
            {
                if (applied) continue;
                applied = KickInLobby.GetBool();
                OnAfkInLobby(pc, limit);
                t.Done = true;
                continue;
            }

            var result = (Result)Consequence.GetValue();
            if (result == Result.Notify)
            {
                Utils.SendMessage(string.Format(GetString("AfkNotify"), pc.ColoredName(), limit), PlayerControl.LocalPlayer.PlayerId);
                t.Done = true;
                continue;
            }
            if (t.WarnedAt < 0f)
            {
                t.WarnedAt = now;
                Utils.SendMessage(string.Format(GetString("AfkWarning"), (int)WarningSeconds), pc.PlayerId);
                continue;
            }
            if (now - t.WarnedAt < WarningSeconds || applied) continue;
            applied = true;
            t.Done = true;
            Apply(pc, result, limit);
        }
        if (changed && !lobby) Utils.NotifyRoles(ForceLoop: true);
    }

    static bool IsTagged(byte playerId) => wasCounting && tracks.TryGetValue(playerId, out var t) && t.Tagged;

    public static string NameText(PlayerControl seer, PlayerControl seen, bool isForMeeting)
        => !isForMeeting && seen != null && seer != seen && GameStates.IsInTask && IsTagged(seen.PlayerId) ? TagText : "";

    public static string Decorate(PlayerControl pc, string name)
        => pc != null && name != null && !pc.AmOwner && GameStates.IsLobby && IsTagged(pc.PlayerId) ? name + LobbyTag : name;

    public static string Strip(string name) => name?.Replace(LobbyTag, "");

    public static float StillSeconds(byte playerId)
        => tracks.TryGetValue(playerId, out var t) ? Time.time - t.StillSince : 0f;

    public static void OnPlayerLeft(byte playerId) => tracks.Remove(playerId);

    static void OnAfkInLobby(PlayerControl pc, int limit)
    {
        if (!KickInLobby.GetBool())
        {
            Utils.SendMessage(string.Format(GetString("AfkNotify"), pc.ColoredName(), limit), PlayerControl.LocalPlayer.PlayerId);
            return;
        }
        Logger.Info($"{pc.Data.PlayerName} が {limit} 秒動かないのでロビーからキック", nameof(AfkDetector));
        Utils.SendMessage(string.Format(GetString("AfkKicked"), pc.ColoredName(), limit), PlayerControl.LocalPlayer.PlayerId);
        var clientId = pc.GetClientId();
        if (clientId != -1) AmongUsClient.Instance.KickPlayer(clientId, false);
        tracks.Remove(pc.PlayerId);
    }

    static void Apply(PlayerControl pc, Result result, int limit)
    {
        Logger.Info($"{pc.Data.PlayerName} が放置のため {result}", nameof(AfkDetector));
        switch (result)
        {
            case Result.Kick:
                Utils.SendMessage(string.Format(GetString("AfkKicked"), pc.ColoredName(), limit), PlayerControl.LocalPlayer.PlayerId);
                var clientId = pc.GetClientId();
                if (clientId != -1) AmongUsClient.Instance.KickPlayer(clientId, false);
                break;
            case Result.Suicide:
                if (PlayerState.GetByPlayerId(pc.PlayerId) is { } state) state.DeathReason = CustomDeathReason.Suicide;
                Kill.Suicide(pc);
                Utils.AddGameLog("Afk", string.Format(GetString("AfkSuicideLog"), pc.ColoredName()));
                break;
        }
        tracks.Remove(pc.PlayerId);
    }
}
