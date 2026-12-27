using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TownOfHostL.Roles.Core;

using static TownOfHostL.Translator;

namespace TownOfHostL.Core.Modes;

[PatchBundle(PatchBundles.VanillaHideAndSeek)]
public static class VanillaHnsIntroNotice
{
    private static readonly List<(PlayerControl Seeker, int ClientId)> sent = new();
    private static string hostLine;
    private const float RestoreDelay = 10f;
    private const float SendDelay = 0.4f;

    private static string Line(CustomRoles role)
        => $" <size=50%>{string.Format(GetString("VanillaHns.YouAre"), $"<color={Utils.GetRoleColorCode(role)}>{GetString(role.ToString())}</color>")}</size>";

    public static void Reset()
    {
        sent.Clear();
        hostLine = null;
    }

    public static void Send(IReadOnlyDictionary<byte, CustomRoles> assigned)
    {
        sent.Clear();
        hostLine = null;
        if (VanillaHnsHiddenSeeker.SeekerNames.Any())
        {
            SendHidden(assigned);
            return;
        }
        var seekers = Players.All.Where(pc => pc.Data is { Role: not null, Disconnected: false } && pc.Data.Role.IsImpostor).ToList();
        foreach (var (id, role) in assigned)
        {
            var pc = Players.ById(id);
            if (pc == null || pc.Data == null || pc.Data.Disconnected) continue;
            if (pc.AmOwner) { hostLine = Line(role); continue; }
            foreach (var seeker in seekers) sent.Add((seeker, pc.OwnerId));
        }
        if (sent.Count == 0) return;
        var lines = assigned.ToDictionary(p => p.Key, p => Line(p.Value));
        void SendNames()
        {
            if (VanillaHnsRoleSwap.IntroDataDelay is > 0f and var wait)
            {
                _ = new LateTask(SendNames, wait, "VanillaHnsIntroNotice.Wait");
                return;
            }
            foreach (var (seeker, clientId) in sent)
            {
                try
                {
                    var holder = Players.All.FirstOrDefault(p => p.OwnerId == clientId);
                    if (seeker && seeker.Data != null && holder && lines.TryGetValue(holder.PlayerId, out var line))
                        SendData(seeker.Data, clientId, seeker.Data.PlayerName + line);
                }
                catch (System.Exception ex) { Logger.Exception(ex, "VanillaHnsIntroNotice"); }
            }
        }
        _ = new LateTask(SendNames, SendDelay, "VanillaHnsIntroNotice.Send");
        _ = new LateTask(Restore, RestoreDelay, "VanillaHnsIntroNotice.Restore", outlivesSession: true);
    }

    private const float HiddenShowDelay = 7f;
    private const float HiddenShowSeconds = 12f;

    private static void SendHidden(IReadOnlyDictionary<byte, CustomRoles> assigned)
    {
        foreach (var (id, role) in assigned)
        {
            var pc = Players.ById(id);
            if (pc == null || pc.Data == null || pc.Data.Disconnected) continue;
            if (pc.AmOwner) { hostLine = Line(role); continue; }
            var line = Line(role);
            _ = new LateTask(() =>
            {
                if (!AmongUsClient.Instance.IsGameStarted || !pc || pc.Data == null || pc.Data.Disconnected) return;
                SendOwnName(pc, pc.Data.PlayerName + "\n" + line);
            }, HiddenShowDelay, "VanillaHnsIntroNotice.Hidden");
            _ = new LateTask(() =>
            {
                if (!pc || pc.Data == null || pc.Data.Disconnected) return;
                SendOwnName(pc, pc.Data.PlayerName);
            }, HiddenShowDelay + HiddenShowSeconds, "VanillaHnsIntroNotice.HiddenRestore", outlivesSession: true);
        }
    }

    private static readonly Dictionary<byte, int> ownNotice = new();
    private static readonly HashSet<byte> showing = new();

    internal static void ShowOwn(PlayerControl pc, string text, float seconds)
    {
        if (!pc || pc.Data == null || pc.Data.Disconnected) return;
        int token = ownNotice[pc.PlayerId] = ownNotice.GetValueOrDefault(pc.PlayerId) + 1;
        showing.Add(pc.PlayerId);
        PutOwn(pc, text + "\n" + pc.Data.PlayerName);
        _ = new LateTask(() =>
        {
            if (pc && pc.Data != null && !pc.Data.Disconnected && ownNotice.GetValueOrDefault(pc.PlayerId) == token) ClearOwn(pc);
        }, seconds, "VanillaHnsIntroNotice.Own", outlivesSession: true);
    }

    [HarmonyPatch(typeof(GameManager), nameof(GameManager.RpcEndGame))]
    private static class GameEndPatch
    {
        public static void Prefix()
        {
            if (!AmongUsClient.Instance.AmHost) return;
            foreach (var id in showing.ToArray()) ClearOwn(Players.ById(id));
            showing.Clear();
        }
    }

    internal static void ClearOwn(PlayerControl pc)
    {
        if (!pc || pc.Data == null || pc.Data.Disconnected) return;
        ownNotice[pc.PlayerId] = ownNotice.GetValueOrDefault(pc.PlayerId) + 1;
        showing.Remove(pc.PlayerId);
        PutOwn(pc, pc.Data.PlayerName);
    }

    private static void PutOwn(PlayerControl pc, string name)
    {
        if (pc.AmOwner) pc.cosmetics.nameText.text = name;
        else SendOwnName(pc, name);
    }

    private static void SendOwnName(PlayerControl pc, string name)
    {
        var client = AmongUsClient.Instance;
        int clientId = pc.GetClientId();
        if (client == null || !client.AmHost || clientId < 0 || pc.Data == null) return;
        var writer = client.StartRpcImmediately(pc.NetId, (byte)RpcCalls.SetName, Hazel.SendOption.Reliable, clientId);
        writer.Write(pc.Data.NetId);
        writer.Write(name);
        writer.Write(false);
        client.FinishRpcImmediately(writer);
    }

    private static void SendData(NetworkedPlayerInfo data, int clientId, string name)
    {
        var client = AmongUsClient.Instance;
        if (client == null || !client.AmHost || data == null || client.GetClient(clientId) == null) return;
        var outfit = data.DefaultOutfit;
        string original = outfit.PlayerName;
        var msg = Hazel.MessageWriter.Get(Hazel.SendOption.Reliable);
        try
        {
            msg.StartMessage(6);
            msg.Write(client.GameId);
            msg.WritePacked(clientId);
            msg.StartMessage(1);
            msg.WritePacked(data.NetId);
            if (name != null) outfit.PlayerName = name;
            try { data.Serialize(msg, false); }
            finally { outfit.PlayerName = original; }
            msg.EndMessage();
            msg.EndMessage();
            client.SendOrDisconnect(msg);
        }
        finally
        {
            msg.Recycle();
        }
    }

    private static void Restore()
    {
        foreach (var (seeker, clientId) in sent)
        {
            try
            {
                if (seeker && seeker.Data != null && !seeker.Data.Disconnected) SendData(seeker.Data, clientId, null);
            }
            catch (System.Exception ex) { Logger.Exception(ex, "VanillaHnsIntroNotice"); }
        }
        sent.Clear();
        hostLine = null;
    }

    private static IntroCutscene intro;

    [HarmonyPatch(typeof(IntroCutscene), nameof(IntroCutscene.CoBegin))]
    private static class BeginPatch
    {
        public static void Prefix(IntroCutscene __instance) => intro = __instance;
    }

    [HarmonyPatch(typeof(HudManager), nameof(HudManager.Update))]
    private static class HostPatch
    {
        public static void Postfix()
        {
            if (hostLine == null || !intro) return;
            if (!intro.ImpostorName || !intro.ImpostorName.gameObject.activeInHierarchy) return;
            var text = intro.ImpostorName.text;
            if (string.IsNullOrEmpty(text) || text.EndsWith(hostLine)) return;
            intro.ImpostorName.text = text + hostLine;
        }
    }

    [HarmonyPatch]
    private static class EndPatch
    {
        static System.Reflection.MethodBase TargetMethod() => TownOfHostL.Platform.IntroEndTarget.Method;
        public static void Postfix()
        {
            intro = null;
            if (!AmongUsClient.Instance.AmHost) return;
            Restore();
        }
    }
}
