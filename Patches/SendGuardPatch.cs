using System;
using HarmonyLib;
using Hazel;
using InnerNet;
using TownOfHostL.Modules.Net;

namespace TownOfHostL.Patches;

// 謝辞: 送信の関所で分割する方式は Town Of Host-K (KYMario, GPL-3.0) に倣った。
[TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Core)]
[HarmonyPatch(typeof(InnerNetClient), nameof(InnerNetClient.SendOrDisconnect))]
static class SendGuardPatch
{
    const int SplitThreshold = 1000;
    const int ChunkLength = 800;
    // これより長い中身は単独で送っても切断されうる。1199 からパケットとエンベロープのヘッダ分を引いた値に余裕を持たせた
    const int MaxSingleMessage = 1150;
    const int MessageHeader = 3;

    static bool Prefix(InnerNetClient __instance, [HarmonyArgument(0)] MessageWriter msg)
    {
        if (InfoAlias.Any && InfoAlias.Process(__instance, msg)) return false;
        NetTraffic.Record(msg);
        NetTrace.RecordSend(msg);
        if (msg.Length <= SplitThreshold) return true;

        bool official = OfficialServer.IsActive;
        Logger.Info($"大きいパケットを分割: {msg.Length}バイト, {msg.SendOption}, 公式={official}", "SendGuard");

        var writer = MessageWriter.Get(msg.SendOption);
        var reader = MessageReader.Get(msg.ToByteArray(false));
        bool sentAny = false;
        try
        {
            while (reader.Position < reader.Length)
            {
                var part = reader.ReadMessage();
                bool divide = part.Tag is 5 or 6 && part.Length > ChunkLength;

                if (!divide && part.Length > MaxSingleMessage)
                {
                    if (official)
                    {
                        Logger.Error($"分割できない長いメッセージを捨てた: tag={part.Tag} {part.Length}バイト", "SendGuard");
                        part.Recycle();
                        continue;
                    }
                    Logger.Warn($"分割できない長いメッセージ: tag={part.Tag} {part.Length}バイト", "SendGuard");
                    Modules.Incidents.Add(Modules.Incidents.Kind.Network, string.Format(Translator.GetString("Incident.TooLong"), part.Length), $"tag={part.Tag}");
                }

                if (writer.Length > 0)
                {
                    Send(__instance, writer);
                    sentAny = true;
                    writer.Clear(writer.SendOption);
                }

                if (divide) sentAny |= DivideGameData(__instance, writer, part, official);
                else CopyMessage(writer, part);
                part.Recycle();
            }
            if (writer.Length > 0)
            {
                Send(__instance, writer);
                sentAny = true;
            }
        }
        catch (Exception ex)
        {
            Logger.Exception(ex, "SendGuard");
            writer.Recycle();
            reader.Recycle();
            return !sentAny;
        }
        writer.Recycle();
        reader.Recycle();
        return false;
    }

    static bool DivideGameData(InnerNetClient client, MessageWriter writer, MessageReader part, bool official)
    {
        byte tag = part.Tag;
        int gameId = part.ReadInt32();
        int clientId = tag == 6 ? part.ReadPackedInt32() : -1;
        bool sentAny = false;
        bool open = false;
        bool hasChild = false;

        while (part.Position < part.Length)
        {
            var child = part.ReadMessage();
            if (child.Length > MaxSingleMessage)
            {
                if (official)
                {
                    Logger.Error($"分割できない長いメッセージを捨てた: tag={tag}/{child.Tag} {child.Length}バイト", "SendGuard");
                    child.Recycle();
                    continue;
                }
                Logger.Warn($"分割できない長いメッセージ: tag={tag}/{child.Tag} {child.Length}バイト", "SendGuard");
            }

            if (open && hasChild && writer.Length + MessageHeader + child.Length > ChunkLength)
            {
                writer.EndMessage();
                Send(client, writer);
                sentAny = true;
                writer.Clear(writer.SendOption);
                open = false;
            }
            if (!open)
            {
                writer.StartMessage(tag);
                writer.Write(gameId);
                if (tag == 6) writer.WritePacked(clientId);
                open = true;
                hasChild = false;
            }
            CopyMessage(writer, child);
            hasChild = true;
            child.Recycle();
        }

        if (open)
        {
            if (hasChild) writer.EndMessage();
            else writer.CancelMessage();
        }
        return sentAny;
    }

    static void CopyMessage(MessageWriter writer, MessageReader message)
    {
        writer.Write((ushort)message.Length);
        writer.Write(message.Tag);
        writer.Write(message.ReadBytes(message.Length));
    }

    static void Send(InnerNetClient client, MessageWriter writer)
    {
        var error = client.connection.Send(writer);
        if (error != SendErrors.None)
            Logger.Warn($"分割送信に失敗: {error}", "SendGuard");
    }
}
