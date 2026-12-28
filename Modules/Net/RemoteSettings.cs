using System;
using System.Collections.Generic;
using System.Linq;
using Hazel;
using HarmonyLib;
using TownOfHostL.Core.Modes;
using TownOfHostL.SettingsUI;
using UnityEngine;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules.Net;

public static class RemoteSettings
{
    private const string Tag = nameof(RemoteSettings);
    private const int PairsPerMessage = 100, MaxVanillaBytes = 700;
    private const float SendEvery = 0.3f;

    private static bool granted;
    private static readonly Dictionary<long, int> changes = new();
    private static float nextSend;

    public static bool Allowed => granted && ModClientSync.IsLinked && OptionItem.HasRemoteValues && LobbyBehaviour.Instance && !GameStates.InMatch;

    public static readonly List<string> HostPresets = new();
    private static readonly Dictionary<string, string> hostDescs = new();
    public static string DescOf(string name) => hostDescs.GetValueOrDefault(name, "");
    public static bool MayPreset { get; private set; }
    public static bool MayVote { get; private set; }
    public static string AskedPreset { get; private set; }

    private static readonly HashSet<string> powers = new();
    private static readonly Dictionary<int, string> toldPowers = new();
    public static bool HasPower(string command) => powers.Contains(command) && ModClientSync.IsLinked;
    public static bool HasPowers => powers.Count > 0 && ModClientSync.IsLinked;

    public static void SendCommand(string text)
    {
        if (HasPowers) Send(w => { w.Write((byte)5); w.Write(text); });
    }

    public static void SendPreset(string name)
    {
        if (!Allowed || !MayPreset) return;
        AskedPreset = name;
        Send(w => { w.Write((byte)3); w.Write(name); });
    }

    public static void SendPresetVote(List<string> names)
    {
        if (!Allowed || !MayVote) return;
        Send(w => { w.Write((byte)4); w.Write((byte)names.Count); foreach (var n in names) w.Write(n); });
    }

    public static void Reset()
    {
        CloseMenu();
        granted = MayPreset = MayVote = false;
        HostPresets.Clear();
        AskedPreset = null;
        changes.Clear();
        told.Clear();
        refusedAt.Clear();
        powers.Clear();
        toldPowers.Clear();
        PickedMap = null;
    }

    public static void Change(OptionItem item, int value)
    {
        if (!Allowed || item.GetValue() == value || SettingCommand.HostOnly(item.Key)) return;
        OptionItem.SetRemoteValue(item.Index, value);
        changes[item.Id] = value;
        if (nextSend < Time.realtimeSinceStartup) nextSend = Time.realtimeSinceStartup + SendEvery;
        if (!SettingsPages.Batching) SettingsPages.RefreshAllSafe();
    }

    public static void SendVanilla()
    {
        var options = GameOptionsManager.Instance?.CurrentGameOptions;
        if (!Allowed || options == null) return;
        byte[] bytes = GameOptionsManager.Instance.gameOptionsFactory.ToBytes(options, AprilFoolsMode.IsAprilFoolsModeToggledOn);
        if (bytes == null || bytes.Length > MaxVanillaBytes) return;
        byte map = PickedMap ?? byte.MaxValue;
        PickedMap = null;
        Send(w => { w.Write((byte)1); w.Write(map); w.WriteBytesAndSize(bytes); });
    }

    public static byte? PickedMap;

    public static bool SendMode(AmongUs.GameOptions.GameModes mode)
    {
        SendVanilla();
        VanillaGame.Dirty = false;
        Send(w => { w.Write((byte)2); w.Write((byte)mode); });
        nextSend = Time.realtimeSinceStartup + 2.5f;
        return true;
    }

    private static void Send(Action<MessageWriter> write)
    {
        var client = AmongUsClient.Instance;
        var w = client.StartRpcImmediately(PlayerControl.LocalPlayer.NetId, (byte)CustomRPC.SettingsEdit, SendOption.Reliable, client.HostId);
        write(w);
        client.FinishRpcImmediately(w);
    }

    private static void ClientTick()
    {
        if (changes.Count > 0 && Time.realtimeSinceStartup >= nextSend)
        {
            if (!Allowed) { changes.Clear(); return; }
            nextSend = Time.realtimeSinceStartup + SendEvery;
            var part = changes.Take(PairsPerMessage).ToArray();
            foreach (var (id, _) in part) changes.Remove(id);
            Send(w =>
            {
                w.Write((byte)0);
                w.WritePacked(part.Length);
                foreach (var (id, value) in part) { OptionItem.WriteId(w, id); w.WritePacked(value); }
            });
        }
        ShowEditButton();
    }

    public static bool IsPending(long id) => changes.ContainsKey(id);

    private static IntPtr hooked;
    private static bool opened;

    private static void CloseMenu()
    {
        changes.Clear();
        var menu = GameSettingMenu.Instance;
        if (opened && menu)
        {
            GameSettingMenuPatch.ForceClose(menu);
            Logger.Info("設定を変えられなくなったので、設定画面を閉じた", Tag);
        }
        opened = false;
    }

    private static void ShowEditButton()
    {
        if (opened && !Allowed) CloseMenu();
        var gsm = GameStartManager.InstanceExists ? GameStartManager.Instance : null;
        if (!gsm || !gsm.HostInfoPanelButtons || !gsm.ClientInfoPanelButtons || !gsm.EditButton) return;
        bool on = Allowed;
        if (!on && hooked != gsm.Pointer) return;
        if (gsm.HostInfoPanelButtons.activeSelf != on) gsm.HostInfoPanelButtons.SetActive(on);
        if (gsm.ClientInfoPanelButtons.activeSelf == on) gsm.ClientInfoPanelButtons.SetActive(!on);
        if (!on || hooked == gsm.Pointer) return;
        hooked = gsm.Pointer;
        gsm.EditButton.OnClick = new();
        gsm.EditButton.OnClick.AddListener((Action)Open);
    }

    public static void Open()
    {
        if (!Allowed || GameSettingMenu.Instance || !PlayerControl.LocalPlayer) return;
        TownOfHostL.Core.VanillaHideAndSeek.AddClientBundle(PatchBundles.Settings);
        var gsm = GameStartManager.Instance;
        PlayerControl.LocalPlayer.NetTransform.Halt();
        var menu = UnityEngine.Object.Instantiate(gsm.PlayerOptionsMenu, Camera.main.transform);
        menu.transform.localPosition = gsm.GameOptionsPosition;
        opened = true;
        if (gsm.LobbyInfoPane) gsm.LobbyInfoPane.DeactivatePane();
    }

    private static void ReceiveGrant(MessageReader reader)
    {
        if (reader.ReadBoolean())
        {
            powers.Clear();
            for (int left = reader.ReadByte(); left > 0; left--) powers.Add(reader.ReadString());
            return;
        }
        bool now = reader.ReadBoolean();
        bool more = now && reader.BytesRemaining > 3;
        bool may = more && reader.ReadBoolean(), mayVote = more && reader.ReadBoolean(), first = !more || reader.ReadBoolean();
        if (first) { HostPresets.Clear(); hostDescs.Clear(); }
        (MayPreset, MayVote) = (may, mayVote);
        if (more)
            for (int left = reader.ReadByte(); left > 0; left--)
            {
                var name = reader.ReadString();
                HostPresets.Add(name);
                hostDescs[name] = reader.ReadString();
            }
        SettingsPages.RefreshAllSafe();
        if (now == granted) return;
        granted = now;
        Logger.Info($"部屋の設定を変え{(now ? "られるようになった" : "られなくなった")}", Tag);
        if (!now)
        {
            if (changes.Count > 0) PackNotice.AskResend();
            CloseMenu();
        }
        HostNote.Post(GetString(now ? "RemoteSettings.Granted" : "RemoteSettings.Revoked"));
        Logger.SendInGame(GetString(now ? "RemoteSettings.GrantedShort" : "RemoteSettings.Revoked"));
    }

    private static readonly Dictionary<int, string> told = new();
    private const int MaxNames = 60;
    private static List<string> names = new();
    private static int namesState;

    public static void ForgetNames() => namesState = 0;

    private static bool Can(PlayerControl pc, string command) => ChatCommandTable.Find(command) is { } c && !c.StoppedFor(pc);

    private static string GrantOf(PlayerControl pc)
    {
        if (!May(pc)) return "";
        bool preset = Can(pc, "/preset"), vote = Can(pc, "/pv");
        return $"{(preset ? 1 : 0)}{(vote ? 1 : 0)}{(preset || vote ? string.Join("\n", names) : "")}";
    }
    private static float nextCheck;
    public static void CheckSoon() => nextCheck = 0f;
    public static void Forget(int clientId)
    {
        told.Remove(clientId);
        toldPowers.Remove(clientId);
    }

    internal static bool May(PlayerControl pc)
        => pc && !pc.AmOwner && Moderators.Is(pc) && ChatCommandTable.Find("/cs") is { } cs && !cs.StoppedFor(pc);

    private static void HostTick()
    {
        if (Time.realtimeSinceStartup < nextCheck) return;
        nextCheck = Time.realtimeSinceStartup + 1f;
        if (!ModClientSync.HasPeers) { told.Clear(); toldPowers.Clear(); return; }
        if (PresetStore.State() is var state && state != namesState) { namesState = state; names = PresetStore.Names().Take(MaxNames).Select(n => n + "\t" + PresetCommand.ShortDesc(n).Replace('\t', ' ')).ToList(); }
        foreach (var pc in PlayerControl.AllPlayerControls)
        {
            if (!pc || pc.AmOwner) continue;
            if (!ModClientSync.IsPeer(pc.OwnerId)) { Forget(pc.OwnerId); continue; }
            SendPowers(pc);
            if (!GameStates.IsLobby) continue;
            string may = GrantOf(pc);
            if (told.TryGetValue(pc.OwnerId, out var last) && last == may) continue;
            SendGrant(pc.OwnerId, may);
        }
    }

    private static void SendPowers(PlayerControl pc)
    {
        string now = Moderators.Is(pc) ? string.Join(" ", ChatCommandTable.PowersOf(pc)) : "";
        if (toldPowers.GetValueOrDefault(pc.OwnerId, "") == now) return;
        toldPowers[pc.OwnerId] = now;
        var list = now.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var w = AmongUsClient.Instance.StartRpcImmediately(PlayerControl.LocalPlayer.NetId, (byte)CustomRPC.SettingsEdit, SendOption.Reliable, pc.OwnerId);
        w.Write(true);
        w.Write((byte)list.Length);
        foreach (var name in list) w.Write(name);
        AmongUsClient.Instance.FinishRpcImmediately(w);
    }

    private static void SendGrant(int clientId, string may)
    {
        told[clientId] = may;
        var list = may.Length > 2 ? may[2..].Split('\n') : Array.Empty<string>();
        int at = 0;
        do
        {
            int from = at, size = 0;
            while (at < list.Length && (at == from || size + list[at].Length * 3 < 700)) size += list[at++].Length * 3;
            var w = AmongUsClient.Instance.StartRpcImmediately(PlayerControl.LocalPlayer.NetId, (byte)CustomRPC.SettingsEdit, SendOption.Reliable, clientId);
            w.Write(false);
            w.Write(may.Length > 0);
            if (may.Length > 0)
            {
                w.Write(may[0] == '1');
                w.Write(may[1] == '1');
                w.Write(from == 0);
                w.Write((byte)(at - from));
                for (int i = from; i < at; i++)
                {
                    var part = list[i].Split('\t', 2);
                    w.Write(part[0]);
                    w.Write(part.Length > 1 ? part[1] : "");
                }
            }
            AmongUsClient.Instance.FinishRpcImmediately(w);
        } while (at < list.Length);
    }

    private static readonly Dictionary<int, float> refusedAt = new();

    private static void ReceiveEdit(PlayerControl pc, MessageReader reader)
    {
        if (!pc || !ModClientSync.IsPeer(pc.OwnerId)) return;
        byte kind = reader.ReadByte();
        if (kind == 5)
        {
            ChatCommands.RunFromPanel(pc, reader.ReadString());
            return;
        }
        if (!May(pc) || !SettingsPages.HostCanEdit())
        {
            Logger.Warn($"{pc.Data?.PlayerName} からの設定の変更を断った", Tag);
            if (refusedAt.TryGetValue(pc.OwnerId, out var at) && Time.realtimeSinceStartup - at < 1f) return;
            refusedAt[pc.OwnerId] = Time.realtimeSinceStartup;
            if (!May(pc)) SendGrant(pc.OwnerId, "");
            ModClientSync.ResendOptions(pc.OwnerId);
            if (GameManager.Instance) GameManager.Instance.LogicOptions.SyncOptions();
            return;
        }
        switch (kind)
        {
            case 1:
                byte map = reader.ReadByte();
                ReceiveVanilla(pc, map, reader.ReadBytesAndSize());
                return;
            case 2:
                var mode = (AmongUs.GameOptions.GameModes)reader.ReadByte();
                if (mode is AmongUs.GameOptions.GameModes.Normal or AmongUs.GameOptions.GameModes.HideNSeek && TownOfHostL.Core.VanillaHideAndSeek.Request(mode)) Announce(pc);
                return;
            case 3:
                var name = reader.ReadString();
                if (Can(pc, "/preset") && PresetStore.Exists(name)) PresetCommand.Use(name, pc);
                return;
            case 4:
                var picks = new List<string>();
                for (int left = Math.Min(reader.ReadByte(), (byte)MaxNames); left > 0; left--) if (reader.ReadString() is var n && PresetStore.Exists(n) && !picks.Contains(n)) picks.Add(n);
                if (Can(pc, "/pv")) LobbyPoll.StartPresetVote(pc, picks);
                return;
        }
        int count = reader.ReadPackedInt32();
        var done = new List<string>();
        bool refused = false;
        SettingsPages.Batch(() =>
        {
            for (int i = 0; i < count && i < PairsPerMessage; i++)
            {
                long id = OptionItem.ReadId(reader);
                int value = reader.ReadPackedInt32();
                var item = OptionItem.OfId(id);
                if (item == null || item is PresetOptionItem or TextOptionItem || SettingCommand.HostOnly(item.Key) || value < 0 || value >= MenuOpt.Of(item).Count) { refused = true; continue; }
                if (item.StoredValue == value) continue;
                item.SetValue(value);
                done.Add($"{item.Key} = {item.GetString()}");
            }
        });
        if (refused) ModClientSync.ResendOptions(pc.OwnerId);
        if (done.Count == 0) return;
        Logger.Info($"{pc.Data?.PlayerName} が設定を変えた: {string.Join("、", done)}", Tag);
        Announce(pc);
    }

    private static void ReceiveVanilla(PlayerControl pc, byte map, byte[] bytes)
    {
        if (bytes == null || bytes.Length > MaxVanillaBytes) return;
        var current = GameOptionsManager.Instance.CurrentGameOptions;
        int max = current.MaxPlayers;
        if (map == byte.MaxValue) map = (byte)GameMap.Current;
        else if (!Streaming.MapVote.Maps.Any(m => m.MapId == map)) { Logger.Warn($"{pc.Data?.PlayerName} が選んだマップ {map} は無いので断った", Tag); ModClientSync.ResendOptions(pc.OwnerId); return; }
        var options = GameOptionsManager.Instance.gameOptionsFactory.FromBytes(bytes);
        if (options == null || options.GameMode != current.GameMode) return;
        options.SetInt(AmongUs.GameOptions.Int32OptionNames.MaxPlayers, max);
        OptionSerializer.LoadVanillaOptions(options);
        DleksMap.SetLobbyMap(GameOptionsManager.Instance.CurrentGameOptions, map);
        VanillaGame.Dirty = true;
        VanillaGame.OnMenuClosed();
        SettingsPages.RefreshAllSafe();
        Logger.Info($"{pc.Data?.PlayerName} が本編の設定を変えた", Tag);
        Announce(pc);
    }

    private static readonly Dictionary<byte, float> announcedAt = new();

    private static void Announce(PlayerControl pc)
    {
        float now = Time.realtimeSinceStartup;
        bool fresh = !announcedAt.TryGetValue(pc.PlayerId, out var last) || now - last > 60f;
        announcedAt[pc.PlayerId] = now;
        if (fresh) HostNote.Post(string.Format(GetString("RemoteSettings.Editing"), pc.GetPlainName()));
    }

    internal static void Receive(PlayerControl from, MessageReader reader)
    {
        try
        {
            var client = AmongUsClient.Instance;
            if (!client || !from) return;
            if (client.AmHost) ReceiveEdit(from, reader);
            else if (from.OwnerId == client.HostId && ModClientSync.IsLinked) ReceiveGrant(reader);
        }
        catch (Exception ex) { Logger.Exception(ex, Tag); }
    }

    [HarmonyPatch(typeof(ModManager), nameof(ModManager.LateUpdate)), PatchBundle(PatchBundles.Core)]
    private static class DrivePatch
    {
        public static void Postfix()
        {
            var client = AmongUsClient.Instance;
            if (!client || !PlayerControl.LocalPlayer) return;
            try
            {
                if (client.AmHost) HostTick();
                else if (granted || changes.Count > 0 || hooked != IntPtr.Zero) ClientTick();
            }
            catch (Exception ex) { Logger.Exception(ex, Tag); }
        }
    }
}
