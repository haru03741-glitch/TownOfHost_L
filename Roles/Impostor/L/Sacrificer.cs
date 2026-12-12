using System.Collections.Generic;
using AmongUs.GameOptions;
using UnityEngine;
using TownOfHostL.Attributes;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using static TownOfHostL.Translator;

namespace TownOfHostL.Roles.Impostor;

// サクリファイサー: 会議で自投票すると (1 回だけ)、自分のキルクールが延び、仲間のインポスターのキルクールが短くなる (下限まで)。
// 設定で、使った後はベント・サボタージュを使えなくなる。
public sealed class Sacrificer : RoleBase, IImpostor, ISelfVoter
{
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(Sacrificer),
            player => new Sacrificer(player),
            CustomRoles.Sacrificer,
            () => RoleTypes.Impostor,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.ImpL + 1000,
            SetupOptionItem,
            "scf",
            "#8B1E3F"
        );

    public Sacrificer(PlayerControl player)
    : base(RoleInfo, player)
    {
        used = false;
    }

    private static OptionItem OptionSelfExtend;
    private static OptionItem OptionAllyReduce;
    private static OptionItem OptionAllyMin;
    private static OptionItem OptionBlockVent;
    private static OptionItem OptionBlockSabotage;

    private enum OptionName
    {
        SacrificerSelfExtend,
        SacrificerAllyReduce,
        SacrificerAllyMin,
        SacrificerBlockVent,
        SacrificerBlockSabotage,
    }

    // 能力の使用回数は 1 回で決まり
    private const int MaxUses = 1;
    private bool used;
    private float selfExtend;

    // 犠牲で短くなったキルクール (インポスターごと。何人かのサクリファイサーが使えば重なる)
    private static readonly Dictionary<byte, float> Reductions = new();
    [GameModuleInitializer]
    public static void Init() => Reductions.Clear();

    private static void SetupOptionItem()
    {
        OptionSelfExtend = FloatOptionItem.Create(RoleInfo, OptionName.SacrificerSelfExtend, new(5f, 60f, 5f), 15f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionAllyReduce = FloatOptionItem.Create(RoleInfo, OptionName.SacrificerAllyReduce, new(5f, 30f, 5f), 10f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionAllyMin = FloatOptionItem.Create(RoleInfo, OptionName.SacrificerAllyMin, new(0f, 15f, 5f), 10f, false, OptionAllyReduce)
            .SetValueFormat(OptionFormat.Seconds);
        OptionBlockVent = BooleanOptionItem.Create(RoleInfo, OptionName.SacrificerBlockVent, true, false);
        OptionBlockSabotage = BooleanOptionItem.Create(RoleInfo, OptionName.SacrificerBlockSabotage, true, false);
    }

    public float CalculateKillCooldown() => Options.DefaultKillCooldown + selfExtend;
    public bool CanUseImpostorVentButton() => !(used && OptionBlockVent.GetBool());
    public bool CanUseSabotageButton() => !(used && OptionBlockSabotage.GetBool());

    /// <summary>犠牲を受けたインポスターのキルクールを短くする (ResetKillCooldown から呼ぶ)。下限より短い時はそのまま</summary>
    public static void AdjustKillCooldown(PlayerControl player)
    {
        if (player == null || !Reductions.TryGetValue(player.PlayerId, out var dec)) return;
        var cd = Main.AllPlayerKillCooldown[player.PlayerId];
        var min = OptionAllyMin.GetFloat();
        if (cd <= min) return;
        Main.AllPlayerKillCooldown[player.PlayerId] = Mathf.Max(Mathf.Max(min, 0.1f), cd - dec);
    }

    private bool CanUseAbility() => !used && Player.IsAlive() && SelfVoteManager.Canuseability();
    bool ISelfVoter.CanUseVoted() => CanUseAbility();

    public override bool CheckAnyVote(byte votedForId, PlayerControl voter)
    {
        if (!Is(voter) || votedForId != Player.PlayerId || !CanUseAbility()) return true;
        Sacrifice();
        // 自投票は能力に使ったので取り消し、もう一度投票できるようにする
        return false;
    }

    private void Sacrifice()
    {
        if (!AmongUsClient.Instance.AmHost) return;
        used = true;
        selfExtend += OptionSelfExtend.GetFloat();
        Player.ResetKillCooldown();
        Player.SyncSettings();

        var reduce = OptionAllyReduce.GetFloat();
        var title = Utils.ColorString(RoleInfo.RoleColor, GetString("Sacrificer"));
        foreach (var pc in Main.AllAlivePlayerControls)
        {
            if (pc == null || pc.PlayerId == Player.PlayerId || !pc.Is(CustomRoleTypes.Impostor)) continue;
            Reductions[pc.PlayerId] = (Reductions.TryGetValue(pc.PlayerId, out var v) ? v : 0f) + reduce;
            pc.ResetKillCooldown();
            pc.SyncSettings();
            Utils.SendMessage(string.Format(GetString("SacrificerAllyNotice"), Player.ColoredName(), reduce), pc.PlayerId, title);
        }
        Utils.SendMessage(string.Format(GetString("SacrificerUsed"), OptionSelfExtend.GetFloat()), Player.PlayerId, title);
        Logger.Info($"{Player.GetNameWithRole().RemoveHtmlTags()} が犠牲を払った (自分 +{OptionSelfExtend.GetFloat()} 秒・仲間 -{reduce} 秒)", nameof(Sacrificer));
        Utils.NotifyRoles(ForceLoop: true);
    }

    public override string GetProgressText(bool comms = false)
        => Utils.ColorString(used ? Color.gray : RoleInfo.RoleColor, $"({(used ? 0 : MaxUses)})");

    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false)
    {
        seen ??= seer;
        if (!isForMeeting || seer.PlayerId != Player.PlayerId || seen.PlayerId != Player.PlayerId) return "";
        if (!CanUseAbility()) return "";
        var text = GetString("SacrificerLowerText");
        return isForHud ? $"<color={RoleInfo.RoleColorCode}>{text}</color>" : $"<size=40%><color={RoleInfo.RoleColorCode}>{text}</color></size>";
    }
}
