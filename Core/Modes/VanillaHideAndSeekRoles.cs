using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using AmongUs.GameOptions;
using HarmonyLib;
using TownOfHostL.Roles.Core;

using static TownOfHostL.Translator;

namespace TownOfHostL.Core.Modes;

[PatchBundle(PatchBundles.VanillaHideAndSeek)]
public static class VanillaHideAndSeekRoles
{
    private static readonly (CustomRoles Role, string HatId)[] Roles =
    [
        (CustomRoles.HASFox, "hat_claws_foxOrange"),
        (CustomRoles.HASTroll, "hat_clown_purple"),
        (CustomRoles.HASPortalMaker, "hat_pk05_Wizardhat"),
        (CustomRoles.HASMimic, null),
    ];
    private const float PetInterval = 0.2f;
    private const string PortalMakerPet = "pet_UFO";

    private const float MarkDelay = 8f;
    private const float AnnounceDelay = 2.5f;
    private const float ResultKeepSeconds = 120f;

    private static readonly Dictionary<byte, CustomRoles> assigned = new();
    private static readonly Dictionary<byte, string> originalHats = new();
    private static readonly Dictionary<byte, string> originalPets = new();
    private static string pendingResult;
    private static float resultUntil;

    private static void Assign()
    {
        assigned.Clear();
        originalHats.Clear();
        originalPets.Clear();
        pendingResult = null;
        VanillaHnsPortalMaker.Reset();
        VanillaHnsIntroNotice.Reset();
        var hiders = Players.All
            .Where(pc => pc.Data != null && pc.Data.Role != null && !pc.Data.Role.IsImpostor && !VanillaHnsMatch.IsGM(pc) && VanillaHnsSeekerPick.WasDealt(pc.PlayerId))
            .ToList();
        var rand = IRandom.Instance;
        foreach (var (role, _) in Roles)
        {
            int count = Math.Min(role.GetCount(), hiders.Count);
            if (count <= 0 || rand.Next(100) >= role.GetChance()) continue;
            for (int i = 0; i < count; i++)
            {
                var pc = hiders[rand.Next(hiders.Count)];
                hiders.Remove(pc);
                assigned[pc.PlayerId] = role;
            }
        }
        _ = new LateTask(() =>
        {
            if (!AmongUsClient.Instance.IsGameStarted) return;
            int n = 0;
            foreach (var pc in Players.All)
            {
                bool seeker = VanillaHnsRoleSwap.IsSeeker(pc);
                if (!((VanillaHnsFury.Enabled && seeker) || VanillaHnsDash.CanDash(pc) || (seeker && pc.Data.Role.Role == AmongUs.GameOptions.RoleTypes.Phantom))) continue;
                var target = pc;
                _ = new LateTask(() => EnsurePet(target), PetInterval * n++, "VanillaHideAndSeekRoles.EnsurePet");
            }
        }, MarkDelay, "VanillaHideAndSeekRoles.SeekerPet");
        if (assigned.Count == 0) return;
        Logger.Info("割り当て: " + string.Join(", ", assigned.Select(p => $"{Players.ById(p.Key)?.Data?.PlayerName}={p.Value.Key()}")), "VanillaHideAndSeekRoles");
        VanillaHnsIntroNotice.Send(assigned);
        _ = new LateTask(Mark, MarkDelay, "VanillaHideAndSeekRoles.Mark");
    }

    private static void Mark()
    {
        foreach (var (id, role) in assigned)
        {
            var pc = Players.ById(id);
            if (pc == null || pc.Data == null || pc.Data.Disconnected) continue;
            if (Roles.First(r => r.Role == role).HatId is { } hat)
            {
                originalHats[id] = pc.Data.DefaultOutfit.HatId;
                SetHat(pc, hat);
            }
            if (role is CustomRoles.HASPortalMaker or CustomRoles.HASMimic) EnsurePet(pc);
        }
    }

    internal static void EnsurePet(PlayerControl pc)
    {
        if (!pc || pc.Data == null || pc.Data.Disconnected) return;
        var petId = pc.Data.DefaultOutfit.PetId;
        if (!string.IsNullOrEmpty(petId) && petId != "pet_EmptyPet") return;
        originalPets.TryAdd(pc.PlayerId, petId);
        SetPet(pc, PortalMakerPet);
    }

    private const byte CosmeticSequenceSkip = 16;

    private static void SetHat(PlayerControl pc, string hatId)
    {
        var outfit = pc.Data.DefaultOutfit;
        byte seq = (byte)(outfit.HatSequenceId + CosmeticSequenceSkip);
        SendCosmetic(pc, RpcCalls.SetHatStr, hatId, seq);
        pc.SetHat(hatId, outfit.ColorId);
        outfit.HatSequenceId = seq;
    }

    internal static void SetPet(PlayerControl pc, string petId)
    {
        var outfit = pc.Data.DefaultOutfit;
        byte seq = (byte)(outfit.PetSequenceId + CosmeticSequenceSkip);
        SendCosmetic(pc, RpcCalls.SetPetStr, petId, seq);
        pc.SetPet(petId, outfit.ColorId);
        outfit.PetSequenceId = seq;
    }

    private static void SendCosmetic(PlayerControl pc, RpcCalls call, string id, byte seq)
    {
        var writer = AmongUsClient.Instance.StartRpcImmediately(pc.NetId, (byte)call, Hazel.SendOption.Reliable);
        writer.Write(id);
        writer.Write(seq);
        AmongUsClient.Instance.FinishRpcImmediately(writer);
    }

    public static CustomRoles RoleOf(byte playerId) => assigned.TryGetValue(playerId, out var role) ? role : CustomRoles.NotAssigned;

    public static string Headline { get; private set; } = "";

    internal static bool SeekersWon(GameOverReason reason)
        => GameManager.Instance
            ? GameManager.Instance.DidImpostorsWin(reason)
            : reason is GameOverReason.HideAndSeek_ImpostorsByKills or GameOverReason.CrewmateDisconnect;

    private static byte? CaughtTroll()
    {
        foreach (var (id, role) in assigned)
            if (role == CustomRoles.HASTroll && Players.ById(id)?.Data is { IsDead: true, Disconnected: false }) return id;
        return null;
    }

    internal static bool Won(PlayerControl pc, bool seekersWon)
    {
        if (!pc || pc.Data == null || pc.Data.Disconnected || pc.Data.Role == null) return false;
        if (CaughtTroll() is { } troll)
        {
            Headline = string.Format(GetString("VanillaHns.TrollWin"), Players.ById(troll)?.Data?.PlayerName);
            return pc.PlayerId == troll;
        }
        Headline = GetString(seekersWon ? "VanillaHns.SeekersWin" : "VanillaHns.HidersWin");
        if (pc.Data.Role.IsImpostor == seekersWon) return true;
        return RoleOf(pc.PlayerId) == CustomRoles.HASFox && VanillaHnsFreeze.IsFreeHider(pc);
    }

    private static void Judge(GameOverReason reason)
    {
        var hiddenSeekers = VanillaHnsHiddenSeeker.SeekerNames.ToList();
        var lastSeekers = VanillaHnsRoleSwap.Active && VanillaHnsCatch.Tag
            ? Players.All.Where(VanillaHnsRoleSwap.IsSeeker).Select(pc => pc.Data.PlayerName).ToList() : new List<string>();
        if (assigned.Count == 0 && hiddenSeekers.Count == 0 && lastSeekers.Count == 0) return;
        bool seekersWon = SeekersWon(reason);
        var sb = new StringBuilder();
        foreach (var (id, role) in assigned)
            sb.Append(GetString(role.Key())).Append(": ").Append(Players.ById(id)?.Data?.PlayerName ?? "?").Append('\n');
        if (VanillaHnsGameEnd.Aborted)
        {
            sb.Append(GetString("VanillaHns.Aborted"));
        }
        else if (CaughtTroll() is { } troll)
        {
            sb.Append(string.Format(GetString("VanillaHns.TrollWin"), Players.ById(troll)?.Data?.PlayerName));
        }
        else
        {
            sb.Append(GetString(seekersWon ? "VanillaHns.SeekersWin" : "VanillaHns.HidersWin"));
            var foxes = assigned.Where(p => p.Value == CustomRoles.HASFox && Players.ById(p.Key) is { } pc && VanillaHnsFreeze.IsFreeHider(pc))
                .Select(p => Players.ById(p.Key).Data.PlayerName).ToList();
            if (foxes.Count > 0) sb.Append('\n').Append(string.Format(GetString("VanillaHns.FoxAlsoWin"), string.Join(", ", foxes)));
        }
        if (lastSeekers.Count > 0) sb.Append('\n').Append(string.Format(GetString("VanillaHns.LastSeeker"), string.Join(", ", lastSeekers)));
        else if (hiddenSeekers.Count > 0) sb.Append('\n').Append(string.Format(GetString("VanillaHns.SeekerWas"), string.Join(", ", hiddenSeekers)));
        pendingResult = Truncate(sb.ToString(), MaxResultBytes);
        resultUntil = UnityEngine.Time.realtimeSinceStartup + ResultKeepSeconds;
        Logger.Info($"結果 ({reason}): {pendingResult.Replace("\n", " / ")}", "VanillaHideAndSeekRoles");
    }

    private const int MaxResultBytes = 800;

    private static string Truncate(string text, int maxBytes)
    {
        if (Encoding.UTF8.GetByteCount(text) <= maxBytes) return text;
        const string ellipsis = "…";
        int budget = maxBytes - Encoding.UTF8.GetByteCount(ellipsis);
        int len = 0, bytes = 0;
        while (len < text.Length)
        {
            int step = char.IsHighSurrogate(text[len]) && len + 1 < text.Length ? 2 : 1;
            int b = Encoding.UTF8.GetByteCount(text.AsSpan(len, step));
            if (bytes + b > budget) break;
            bytes += b;
            len += step;
        }
        return text[..len] + ellipsis;
    }

    private static void OnLobby()
    {
        foreach (var (id, hat) in originalHats)
        {
            var pc = Players.ById(id);
            if (pc != null && pc.Data != null && !pc.Data.Disconnected) SetHat(pc, hat);
        }
        originalHats.Clear();
        int restored = 0;
        foreach (var (id, pet) in originalPets)
        {
            var pc = Players.ById(id);
            if (pc == null || pc.Data == null || pc.Data.Disconnected) continue;
            _ = new LateTask(() =>
            {
                if (pc && pc.Data != null && !pc.Data.Disconnected) SetPet(pc, pet ?? "");
            }, PetInterval * restored++, "VanillaHideAndSeekRoles.RestorePet", outlivesSession: true);
        }
        originalPets.Clear();
        assigned.Clear();
        VanillaHnsPortalMaker.Reset();
        VanillaHnsGameEnd.Reset();
        if (pendingResult == null) return;
        if (UnityEngine.Time.realtimeSinceStartup > resultUntil) { pendingResult = null; return; }
        var hostText = pendingResult;
        _ = new LateTask(() =>
        {
            if (HudManager.InstanceExists && PlayerControl.LocalPlayer)
                TownOfHostL.Modules.HostNote.Post(hostText);
        }, AnnounceDelay, "VanillaHideAndSeekRoles.AnnounceHost", outlivesSession: true);
    }

    private static void OnPlayerJoined(int clientId)
    {
        if (pendingResult == null) return;
        if (UnityEngine.Time.realtimeSinceStartup > resultUntil) { pendingResult = null; return; }
        var text = pendingResult;
        _ = new LateTask(() => SendChatTo(clientId, text), AnnounceDelay, "VanillaHideAndSeekRoles.Announce", outlivesSession: true);
    }

    internal static void SendChatTo(int clientId, string text)
    {
        var client = AmongUsClient.Instance;
        if (client == null || !client.AmHost || !PlayerControl.LocalPlayer || client.GetClient(clientId) == null) return;
        var writer = client.StartRpcImmediately(PlayerControl.LocalPlayer.NetId, (byte)RpcCalls.SendChat, Hazel.SendOption.Reliable, clientId);
        writer.Write(Truncate(text, MaxResultBytes));
        client.FinishRpcImmediately(writer);
    }

    [HarmonyPatch(typeof(RoleManager), nameof(RoleManager.SelectRoles))]
    private static class AssignPatch
    {
        public static void Postfix()
        {
            if (!AmongUsClient.Instance.AmHost) return;
            try { Assign(); }
            catch (Exception ex) { Logger.Exception(ex, "VanillaHideAndSeekRoles"); }
        }
    }

    [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.OnGameEnd))]
    private static class EndPatch
    {
        public static void Postfix([HarmonyArgument(0)] EndGameResult endGameResult)
        {
            if (!AmongUsClient.Instance.AmHost) return;
            try { Judge(endGameResult.GameOverReason); }
            catch (Exception ex) { Logger.Exception(ex, "VanillaHideAndSeekRoles"); }
        }
    }

    [HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.OnPlayerJoined))]
    private static class JoinPatch
    {
        public static void Postfix([HarmonyArgument(0)] InnerNet.ClientData data)
        {
            if (!AmongUsClient.Instance.AmHost || data == null) return;
            try { OnPlayerJoined(data.Id); }
            catch (Exception ex) { Logger.Exception(ex, "VanillaHideAndSeekRoles"); }
        }
    }

    [HarmonyPatch(typeof(LobbyBehaviour), nameof(LobbyBehaviour.Start))]
    private static class LobbyPatch
    {
        public static void Postfix()
        {
            if (!AmongUsClient.Instance.AmHost) return;
            try { OnLobby(); }
            catch (Exception ex) { Logger.Exception(ex, "VanillaHideAndSeekRoles"); }
        }
    }
}
