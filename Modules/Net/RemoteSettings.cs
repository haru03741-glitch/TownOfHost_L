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

/// <summary>
/// モデレーターが、自分の PC の設定画面からホストの部屋の設定を変える (同じ版の TOHL と同じ役職パックを入れている人だけ。ほかの人はチャットの /cs・/rs)。
/// <para>
/// ホスト: /cs を使わせている人に「変えてよい」と知らせ、届いた変更を 1 つずつ確かめてから自分の設定に書く。変えた値はいつもの同期で全員に戻る。
/// 客: 設定画面をホストと同じ形で開く。値を変えると手元の写しに書いて画面へすぐ出し、少しまとめてホストへ送る。手元の自分の設定 (保存) には触れない。
/// </para>
/// プリセット・アドオン・文の書き換えはホストの PC にある物なので、客の画面には出さない (アドオンは /addon)。
/// </summary>
public static class RemoteSettings
{
    private const string Tag = nameof(RemoteSettings);
    private const int PairsPerMessage = 100, MaxVanillaBytes = 700;
    private const float SendEvery = 0.3f;

    // ───────────── 客 ─────────────

    private static bool granted;
    private static readonly Dictionary<int, int> changes = new();
    private static float nextSend;

    /// <summary>ホストの部屋の設定を、自分の画面から変えられるか</summary>
    public static bool Allowed => granted && ModClientSync.IsLinked && OptionItem.HasRemoteValues && LobbyBehaviour.Instance && !GameStates.InMatch;

    public static void Reset()
    {
        granted = false;
        changes.Clear();
        told.Clear();
        PickedMap = null;
    }

    /// <summary>客が値を変えた時 (OptionItem.SetValue から)。手元の写しに書き、後でまとめて送る</summary>
    public static void Change(OptionItem item, int value)
    {
        if (!Allowed || item.GetValue() == value || SettingCommand.HostOnly(item.Key)) return;
        OptionItem.SetRemoteValue(item.Index, value);
        changes[item.Index] = value;
        if (nextSend < Time.realtimeSinceStartup) nextSend = Time.realtimeSinceStartup + SendEvery;
        if (!SettingsPages.Batching) SettingsPages.RefreshAllSafe();
    }

    /// <summary>客が設定画面を閉じた時。本編の設定 (キルクールなど) を変えていれば、まるごと送る</summary>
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

    /// <summary>客が選んだマップ (反転スケルドは本編の設定の中では見分けられないので、別に送る)</summary>
    public static byte? PickedMap;

    /// <summary>本編のかくれんぼとの切り替えをホストに頼む</summary>
    public static bool SendMode(AmongUs.GameOptions.GameModes mode)
    {
        SendVanilla();
        VanillaGame.Dirty = false;
        Send(w => { w.Write((byte)2); w.Write((byte)mode); });
        // ホストは切り替えの間 (約 1 秒)、ほかの変更を受けない。続けて選んだモードなどは、終わる頃に送る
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
            foreach (var (index, _) in part) changes.Remove(index);
            Send(w =>
            {
                w.Write((byte)0);
                w.WritePacked(part.Length);
                foreach (var (index, value) in part) { w.WritePacked(index); w.WritePacked(value); }
            });
        }
        ShowEditButton();
    }

    /// <summary>まだ送っていない変更か (ホストから古い値が届いても、手元の値を戻さない)</summary>
    public static bool IsPending(int index) => changes.ContainsKey(index);

    private static IntPtr hooked;

    // 部屋の情報の欄を、ホストと同じ「変更」のある形にする
    private static void ShowEditButton()
    {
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

    /// <summary>設定画面を開く (本編の「変更」はホストでないと開かない)</summary>
    public static void Open()
    {
        if (!Allowed || GameSettingMenu.Instance || !PlayerControl.LocalPlayer) return;
        // 設定画面のパッチは、客の間は外してある。初めて開く時に当てる
        TownOfHostL.Core.VanillaHideAndSeek.AddClientBundle(PatchBundles.Settings);
        var gsm = GameStartManager.Instance;
        PlayerControl.LocalPlayer.NetTransform.Halt();
        var menu = UnityEngine.Object.Instantiate(gsm.PlayerOptionsMenu, Camera.main.transform);
        menu.transform.localPosition = gsm.GameOptionsPosition;
        // ロビーの部屋の情報の欄は、画面の裏で触れないように閉じる
        if (gsm.LobbyInfoPane) gsm.LobbyInfoPane.DeactivatePane();
    }

    private static void ReceiveGrant(MessageReader reader)
    {
        bool now = reader.ReadBoolean();
        if (now == granted) return;
        granted = now;
        Logger.Info($"部屋の設定を変え{(now ? "られるようになった" : "られなくなった")}", Tag);
        HostNote.Post(GetString(now ? "RemoteSettings.Granted" : "RemoteSettings.Revoked"));
        if (!now && GameSettingMenu.Instance) GameSettingMenu.Instance.Close();
    }

    // ───────────── ホスト ─────────────

    // その客に最後に知らせた「変えてよいか」
    private static readonly Dictionary<int, bool> told = new();
    private static float nextCheck;

    private static bool May(PlayerControl pc)
        => pc && !pc.AmOwner && Moderators.Is(pc) && ChatCommandTable.Find("/cs") is { } cs && !cs.StoppedFor(pc);

    private static void HostTick()
    {
        if (Time.realtimeSinceStartup < nextCheck || !GameStates.IsLobby) return;
        nextCheck = Time.realtimeSinceStartup + 1f;
        if (!ModClientSync.HasPeers) { told.Clear(); return; }
        foreach (var pc in PlayerControl.AllPlayerControls)
        {
            if (!pc || pc.AmOwner) continue;
            if (!ModClientSync.IsPeer(pc.OwnerId)) { told.Remove(pc.OwnerId); continue; }
            bool may = May(pc);
            // 入り直した人は前の許可を覚えていることがあるので、「変えられない」も最初に 1 度知らせる
            if (told.TryGetValue(pc.OwnerId, out bool last) && last == may) continue;
            SendGrant(pc.OwnerId, may);
        }
    }

    private static void SendGrant(int clientId, bool may)
    {
        told[clientId] = may;
        var w = AmongUsClient.Instance.StartRpcImmediately(PlayerControl.LocalPlayer.NetId, (byte)CustomRPC.SettingsEdit, SendOption.Reliable, clientId);
        w.Write(may);
        AmongUsClient.Instance.FinishRpcImmediately(w);
    }

    private static void ReceiveEdit(PlayerControl pc, MessageReader reader)
    {
        if (!pc || !ModClientSync.IsPeer(pc.OwnerId)) return;
        if (!May(pc) || !SettingsPages.HostCanEdit())
        {
            Logger.Warn($"{pc.Data?.PlayerName} からの設定の変更を断った", Tag);
            if (!May(pc)) SendGrant(pc.OwnerId, false);
            // 本人の画面に残った、通らなかった値を戻す
            ModClientSync.ResendOptions(pc.OwnerId);
            if (GameManager.Instance) GameManager.Instance.LogicOptions.SyncOptions();
            return;
        }
        switch (reader.ReadByte())
        {
            case 1:
                byte map = reader.ReadByte();
                ReceiveVanilla(pc, map, reader.ReadBytesAndSize());
                return;
            case 2:
                var mode = (AmongUs.GameOptions.GameModes)reader.ReadByte();
                if (mode is AmongUs.GameOptions.GameModes.Normal or AmongUs.GameOptions.GameModes.HideNSeek && TownOfHostL.Core.VanillaHideAndSeek.Request(mode)) Announce(pc);
                return;
        }
        int count = reader.ReadPackedInt32();
        var done = new List<string>();
        bool refused = false;
        SettingsPages.Batch(() =>
        {
            for (int i = 0; i < count && i < PairsPerMessage; i++)
            {
                int index = reader.ReadPackedInt32(), value = reader.ReadPackedInt32();
                var item = (uint)index < (uint)OptionItem.AllOptions.Count ? OptionItem.AllOptions[index] : null;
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
        // 部屋の人数は、その画面では変えられない。ホストの今の値を保つ
        int max = current.MaxPlayers;
        // マップを選んでいなければ、ホストの今のマップのまま
        if (map == byte.MaxValue) map = (byte)GameMap.Current;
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

    // 誰が触っているかを部屋主に知らせる (続けて変えている間は 1 回だけ)
    private static void Announce(PlayerControl pc)
    {
        float now = Time.realtimeSinceStartup;
        bool fresh = !announcedAt.TryGetValue(pc.PlayerId, out var last) || now - last > 60f;
        announcedAt[pc.PlayerId] = now;
        if (fresh) HostNote.Post(string.Format(GetString("RemoteSettings.Editing"), pc.GetPlainName()));
    }

    // ───────────── 共通 ─────────────

    /// <summary>電文を受ける。ホストからは「変えてよいか」、客からは変更</summary>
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
