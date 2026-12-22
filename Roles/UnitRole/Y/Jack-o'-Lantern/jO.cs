using System.Collections.Generic;
using System.Linq;
using UnityEngine;

using AmongUs.GameOptions;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Roles.Unit.JackOLantern;

namespace TownOfHostL.Roles.Madmate;
public sealed class JO : RoleBase, IKiller
{
    public static readonly SimpleRoleInfo RoleInfo =
         SimpleRoleInfo.Create(
            typeof(JO),
            player => new JO(player),
            CustomRoles.jO,
            () => RoleTypes.Shapeshifter,
            CustomRoleTypes.Madmate,
            (int)Options.offsetId.UnitMix + 100,//使用しない
            null,
            "オー",
            countType:CountTypes.Crew,
            introSound: () => GetIntroSound(RoleTypes.Impostor),
            flags: RoleFlags.DontShowOption | RoleFlags.DontSelectLoyalty | RoleFlags.DirectKill,
            introShowsImpostorCount: true,
            introAsCrewmate: true
        );
    public JO(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
        roleDetectCooldown = OptionjORoleDetectCooldown.GetFloat();
        canDetectNeutral = OptionjOCanDetectNeutral.GetBool();
        sendRoleMaxCount = OptionjOSendRoleCount.GetInt();
        canVent = OptionjOCanVent.GetBool();

        sendRoleLimit = sendRoleMaxCount;
    }

    static float roleDetectCooldown;
    static int sendRoleMaxCount;
    static bool canDetectNeutral;
    static bool canVent;

    int sendRoleLimit;
    HashSet<byte> DetectPlayers = new(15);
    HashSet<byte> DidntDetectPlayers = new(15);

    public override bool NeedsSeenNames => true;

    public override void Add()
    {
        Player.AddDoubleTrigger();
        DetectPlayers = new(15);
        DidntDetectPlayers = new(15);

        foreach (var impostor in Main.AllPlayerControls.Where(pc=> pc.Is(CustomRoleTypes.Impostor)))
        {
            Holdings.NameColor(impostor.PlayerId, Player.PlayerId, "#ffffff");
        }
        Holdings.Subscribe(CustomRoleManager.MarkOthers, GetMarkOthers);
    }
    public float CalculateKillCooldown() => roleDetectCooldown;
    public bool CanUseImpostorVentButton() => canVent;
    public override void ApplyGameOptions(IGameOptions opt)
    {
        AURoleOptions.ShapeshifterCooldown = 0.1f;
    }

    bool DetectedPlayer(byte playerId) => DetectPlayers.Contains(playerId);
    bool DidntDetectPlayer(byte playerId) => DidntDetectPlayers.Contains(playerId);


    // 役職検知の押しはキルでないので、守りより前に振り分ける (押した相手の守りを使わせない)
    public bool OnCheckMurderBeforeGuards(MurderInfo info)
    {

        var (killer, target) = info.AttemptTuple;

        // 検知済みのプレイヤーなら省略
        if (DetectedPlayer(target.PlayerId)) return false;
        if (DidntDetectPlayer(target.PlayerId)) return false;

        Logger.Info($"{killer.GetNameWithRole()}：役職検知→{target.GetNameWithRole()}", "jO");

        if (target.Is(CustomRoles.Lantern))
        {
            Logger.Info($"{killer.GetNameWithRole()}：役職検知(ランタン)キャンセル", "jO");
            DidntDetect(target.PlayerId);
            return false;
        }
        else if (target.Is(CustomRoleTypes.Neutral) && !canDetectNeutral)
        {
            Logger.Info($"{killer.GetNameWithRole()}：役職検知Ⓝキャンセル", "jO");
            DidntDetect(target.PlayerId);
            return false;
        }

        DetectPlayers.Add(target.PlayerId);
        Logger.Info($"{killer.GetNameWithRole()}：リスト登録", "jO");
        Utils.NotifyRoles(SpecifySeer: Player);

        killer.SetKillCooldown();
        return false;
    }

    void DidntDetect(byte targetId)
    {
        DidntDetectPlayers.Add(targetId);
        Utils.NotifyRoles(SpecifySeer: Player);
    }

    public override bool OnCheckShapeshift(PlayerControl target, ref bool animate)
    {
        // 変身アニメーションを起こさない
        animate = false;

        var shapeshifting = !Is(target);
        if (sendRoleLimit <= 0 || !shapeshifting) return false;

        if (!DetectedPlayer(target.PlayerId))
        {
            Logger.Info($"{Player.GetNameWithRole()} : {target.GetNameWithRole()}はまだ検知していません", "jO");
            return false;
        }
        if (DidntDetectPlayer(target.PlayerId))
        {
            Logger.Info($"{Player.GetNameWithRole()} : {target.GetNameWithRole()}は検知×対象です(送信キャンセル)", "jO");
            return false;
        }

        // ジャックに送信する (送った相手にもう一度送っても回数は使わない)
        if (!SentPlayer.Add(target.PlayerId)) return false;
        
        sendRoleLimit--;
        Logger.Info($"{Player.GetNameWithRole()} : 役職送信→{target.GetNameWithRole()}/残り{sendRoleLimit}回", "jO");

        Utils.NotifyRoles(SpecifySeer: Player);
        // ジャックが抜けた後は光らせない (null だと例外になる)
        if (jack != null)
        {
            jack.KillFlash();
            Utils.NotifyRoles(SpecifySeer: jack);
        }

        return false;
    }

    public override void OverrideDisplayRoleNameAsSeer(PlayerControl seen, bool isMeeting, ref TownOfHostL.Core.RoleNameView view)
    {
        if (DidntDetectPlayer(seen.PlayerId))
        {
            view.Enabled = true;
            view.Replace(Utils.ColorString(Utils.GetRoleColor(CustomRoles.JackOLantern), "×"));
        }
        if (DetectedPlayer(seen.PlayerId)) view.Enabled = true;
        if (SentPlayer.Contains(seen.PlayerId))
        {
            view.Prefix = Utils.ColorString(Utils.GetRoleColor(CustomRoles.JackOLantern), "◆") + view.Prefix;
        }
    }
    public static string GetMarkOthers(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        if (!seer.Is(CustomRoleTypes.Impostor) ||
            seen.GetRoleClass() is not JO jO)
        {
            return string.Empty;
        }
        return Utils.ColorString(Palette.ImpostorRed, "★");
    }

    public bool OverrideKillButtonText(out string text)
    {
        text = Translator.GetString("jODetect");
        return true;
    }
    public override int? UsesRemaining => sendRoleLimit;
    public override string GetProgressText(bool comms = false)
        => Utils.ColorString(sendRoleLimit > 0 ? RoleInfo.RoleColor : Color.gray, $"[{sendRoleLimit}]");
}
