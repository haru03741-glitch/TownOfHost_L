using System;
using System.Collections.Generic;
using Hazel;
using TownOfHostL.Attributes;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

/// ホストの手元で呼ぶ処理 (役職の能力の会議・暗転対策など) はこの段を通らないので、ここで見るのは客が送った物だけ。
/// 本人の物以外を名乗った電文では別の人になりうるので、BAN の一覧には足さない。
public static class RpcGuard
{
    static readonly HashSet<(int owner, byte callId)> seen = new();
    static readonly HashSet<int> kicked = new();
    static readonly Dictionary<int, float> lastReject = new();

    [GameModuleInitializer]
    public static void Init()
    {
        seen.Clear();
        kicked.Clear();
        lastReject.Clear();
    }

    public static bool ShouldDrop(PlayerControl pc, RpcCalls call, MessageReader reader)
    {
        try { return Check(pc, call, reader); }
        catch (Exception ex) { Logger.Exception(ex, nameof(RpcGuard)); return false; }
    }

    static bool Check(PlayerControl pc, RpcCalls call, MessageReader reader)
    {
        if (!AmongUsClient.Instance.AmHost || pc == null) return false;
        if (!GameStates.IsInGame) return false;

        switch (call)
        {
            case RpcCalls.CheckName:
                Detected(pc, call, kickable: false);
                return true;
            case RpcCalls.CheckShapeshift:
                {
                    if (!GameStates.IsMeeting) return false;
                    var sub = MessageReader.Get(reader);
                    try
                    {
                        uint targetNetId = sub.ReadPackedUInt32();
                        bool animate = sub.ReadBoolean();
                        if (targetNetId == pc.NetId || animate) return false;
                    }
                    catch { return false; }
                    finally { sub.Recycle(); }
                    float now = UnityEngine.Time.realtimeSinceStartup;
                    if (!lastReject.TryGetValue(pc.OwnerId, out var last) || now - last >= 1f)
                    {
                        lastReject[pc.OwnerId] = now;
                        pc.RpcRejectShapeshift();
                    }
                    Detected(pc, call, kickable: false);
                    return true;
                }

            case RpcCalls.MurderPlayer:
            case RpcCalls.Exiled:
            case RpcCalls.SetRole:
            case RpcCalls.StartMeeting:
            case RpcCalls.ProtectPlayer:
            case RpcCalls.Shapeshift:
            case RpcCalls.RejectShapeshift:
            case RpcCalls.StartVanish:
            case RpcCalls.StartAppear:
            case RpcCalls.SetName:
            case RpcCalls.SetColor:
            case RpcCalls.SendChatNote:
            case RpcCalls.UseZipline:
            case RpcCalls.TriggerSpores:
                Detected(pc, call, kickable: true);
                return false;
        }
        return false;
    }

    static void Detected(PlayerControl pc, RpcCalls call, bool kickable)
    {
        int owner = pc.OwnerId;
        if (!seen.Add((owner, (byte)call))) return;
        string name = Modules.DevTag.Strip(pc.Data?.PlayerName) ?? $"#{pc.PlayerId}";
        Logger.Warn($"本編のプレイヤーなら送らない電文: {call} (宛先 {name}・持ち主 {owner})", nameof(RpcGuard));
        Incidents.Add(Incidents.Kind.AntiCheat, string.Format(Translator.GetString("Incident.IllegalRpc"), name, call), $"{pc.GetClient()?.FriendCode}・持ち主 {owner}");

        var mode = Options.CheatIllegalRpc?.GetBool() == true ? Options.CheatIllegalRpc.GetValue() : 0;
        if (mode == 0) return;
        Logger.SendInGame(string.Format(GetString("CheatIllegalRpcNotice"), name, call));

        if (mode != 2 || !kickable || pc.AmOwner || pc.IsModClient() || !kicked.Add(owner)) return;
        var client = pc.GetClient();
        if (client == null) return;
        Logger.SendInGame(string.Format(GetString("CheatIllegalRpcKicked"), name));
        AmongUsClient.Instance.KickPlayer(client.Id, false);
    }
}
