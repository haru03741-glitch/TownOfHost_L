#if DEBUG
using System;
using System.Linq;
using System.Text;
using AmongUs.GameOptions;
using UnityEngine;
using TownOfHostL.Core;

namespace TownOfHostL.Modules;

/// <summary>
/// 公式サーバーで切断されないかを確かめるため、TOHL が試合で使う RPC を 1 つずつ送る (DevBridge の rpc 名前)。
/// 送った後に DevBridge の net で、まだ部屋にいるかを見る。Debug ビルドだけ
/// </summary>
static class DevRpcTest
{
    static CustomNetObject lastCno;

    public static void Run(string arg, StringBuilder sb)
    {
        var me = PlayerControl.LocalPlayer;
        var parts = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var name = parts.Length > 0 ? parts[0] : "";
        var pos = me.GetTruePosition();
        switch (name)
        {
            case "name": me.RpcSetName(me.Data.PlayerName + " "); break;
            case "nameex": me.RpcSetNameEx("<color=#ff0000>テスト</color>\n<size=70%>二行目</size>"); break;
            case "namepriv": me.RpcSetNamePrivate("<color=#00ff00>見る人だけ</color>", seer: me, force: true); break;
            case "color": me.RpcSetColor((byte)((me.Data.DefaultOutfit.ColorId + 1) % 18)); break;
            case "snap": me.RpcSnapTo(pos + new Vector2(0.4f, 0f), force: true); break;
            case "shapeshift": me.RpcShapeshift(me, true); break;
            case "rejectshift": me.RpcRejectShapeshift(); break;
            case "specshift": me.RpcSpecificShapeshift(me, false); break;
            case "desyncrole": me.RpcSetRoleDesync(RoleTypes.Impostor, me.GetClientId()); break;
            case "rolenormal": me.RpcSetRoleNormal(RoleTypes.Crewmate, true); break;
            case "protect": me.RpcSpecificProtectPlayer(me); break;
            case "flash": me.RpcProtectedMurderPlayer(); break;
            case "resetcd": me.RpcResetAbilityCooldown(sync: true); break;
            case "scanner": me.RpcSetScannerForAll(parts.Length < 2 || parts[1] != "0"); break;
            case "vent":
                {
                    var vent = ShipStatus.Instance.AllVents.OrderBy(v => Vector2.Distance(v.transform.position, pos)).First();
                    me.MyPhysics.RpcEnterVent(vent.Id);
                    sb.AppendLine("vent " + vent.Id);
                    break;
                }
            case "exitvent":
                {
                    var vent = ShipStatus.Instance.AllVents.OrderBy(v => Vector2.Distance(v.transform.position, pos)).First();
                    me.MyPhysics.RpcExitVent(vent.Id);
                    break;
                }
            case "bootvent":
                {
                    var vent = ShipStatus.Instance.AllVents.OrderBy(v => Vector2.Distance(v.transform.position, pos)).First();
                    me.MyPhysics.RpcBootFromVent(vent.Id);
                    break;
                }
            case "pet": me.MyPhysics.RpcPet(me.transform.position, me.transform.position + new Vector3(0.3f, 0f)); break;
            case "cancelpet": me.MyPhysics.RpcCancelPet(); break;
            case "sabotage": ShipStatus.Instance.RpcUpdateSystem(SystemTypes.Sabotage, (byte)Enum.Parse<SystemTypes>(parts[1], true)); break;
            case "system": ShipStatus.Instance.RpcUpdateSystem(Enum.Parse<SystemTypes>(parts[1], true), byte.Parse(parts[2])); break;
            case "desyncsys": me.RpcDesyncUpdateSystem(Enum.Parse<SystemTypes>(parts[1], true), int.Parse(parts[2])); break;
            case "doors": ShipStatus.Instance.RpcCloseDoorsOfType(Enum.Parse<SystemTypes>(parts[1], true)); break;
            case "cno": lastCno = CustomNetObject.Create("<size=300%>★</size>", pos + new Vector2(1f, 0f)); break;
            case "clone": lastCno = CustomNetObject.CreateClone(me, pos + new Vector2(-1f, 0f)); break;
            case "cloneof":
                {
                    var who = PlayerControl.AllPlayerControls.ToArray().FirstOrDefault(p => p && !p.AmOwner && p.PlayerId < CustomNetObject.MinPlayerId);
                    lastCno = CustomNetObject.CreateClone(who, (Vector2)who.transform.position + new Vector2(-1f, 0f));
                    break;
                }
            case "cnomove": lastCno?.MoveTo(pos + new Vector2(0f, 1f)); break;
            case "cnosprite": lastCno?.ChangeSprite("<size=300%>●</size>"); break;
            case "cnodespawn": lastCno?.Despawn(); lastCno = null; break;
            case "syncplayers": ExtendedPlayerControl.RpcSyncAllNetworkedPlayer(); break;
            case "settings": Utils.SyncAllSettings(); break;
            case "mysettings": me.SyncSettings(); break;
            case "tasks":
                {
                    var t = me.Data.Tasks.ToArray().FirstOrDefault(x => !x.Complete);
                    if (t != null) me.RpcCompleteTask(t.Id);
                    sb.AppendLine("task " + (t?.Id.ToString() ?? "none"));
                    break;
                }
            case "chat": me.RpcSendChat(string.Join(" ", parts.Skip(1))); break;
            case "notify": Utils.NotifyRoles(); break;
            case "suicide": me.RpcMurderPlayer(me, true); break; // 試験用に本編の送りをそのまま確かめるので、キルの入口を通さない
            case "exile": me.RpcExile(); break;
            default: sb.AppendLine("UNKNOWN RPC"); return;
        }
        sb.AppendLine($"RPC {name} sent; connected={AmongUsClient.Instance.AmConnected} host={AmongUsClient.Instance.AmHost} state={AmongUsClient.Instance.GameState}");
    }
}
#endif
