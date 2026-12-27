using System.Collections.Generic;
using System.Linq;
using TownOfHostL.Attributes;
using TownOfHostL.Roles.Core;
using static TownOfHostL.Options;

namespace TownOfHostL.Roles.AddOns.Common;

public static class Exposure
{
    public static readonly AddOnInfo Info = new(
        CustomRoles.Exposure,
        AddOnGroup.Buff,
        "#6a5acd",
        "Ex",
        setupOptions: SetupCustomOption,
        onAdd: Add,
        flags: RoleFlags.Pair,
        chatCommand: "エクスポージャー");

    private static OptionItem OptionSeeEachOther;
    private static OptionItem OptionOnKill;
    private static OptionItem OptionOnExile;
    private static OptionItem OptionAware;
    private static readonly Dictionary<byte, byte> partners = new();
    private static readonly Dictionary<byte, CustomRoles> learned = new();
    private static bool subscribed;

    public static void SetupCustomOption()
    {
        SetupRoleOptions(TabGroup.Addons, CustomRoles.Exposure, new(1, 1, 1));
        var parent = CustomRoleSpawnChances[CustomRoles.Exposure];
        OptionSeeEachOther = BooleanOptionItem.Create("ExposureSeeEachOther", true, TabGroup.Addons, false).SetParent(parent);
        OptionOnKill = BooleanOptionItem.Create("ExposureOnKill", true, TabGroup.Addons, false).SetParent(parent);
        OptionOnExile = BooleanOptionItem.Create("ExposureOnExile", true, TabGroup.Addons, false).SetParent(parent);
        OptionAware = BooleanOptionItem.Create("ExposureAware", true, TabGroup.Addons, false).SetParent(parent);
    }

    [GameModuleInitializer]
    public static void Init()
    {
        partners.Clear();
        learned.Clear();
        subscribed = false;
    }
    public static void Add(byte playerId) { }

    public static void Assign(List<PlayerControl> players)
    {
        if (CustomRoles.Exposure.GetRealCount() <= 0) return;
        var list = players.Where(pc => pc != null && !pc.Is(CustomRoles.Exposure)).ToList();
        if (list.Count < 2) return;
        var rnd = IRandom.Instance;
        var first = list[rnd.Next(list.Count)];
        list.Remove(first);
        var second = list[rnd.Next(list.Count)];
        var visible = OptionAware.GetBool();
        foreach (var pc in new[] { first, second }) LAddOnAssign.Give(pc, CustomRoles.Exposure, visible);
        partners[first.PlayerId] = second.PlayerId;
        partners[second.PlayerId] = first.PlayerId;
        if (!subscribed)
        {
            subscribed = true;
            CustomRoleManager.OnPlayerDeadOthers.Add(OnPlayerDead);
            CustomRoleManager.MarkOthers.Add(GetMarkOthers);
            CustomRoleManager.LowerOthers.Add(GetLowerOthers);
        }
    }

    private static void OnPlayerDead(byte deadId, CustomDeathReason reason)
    {
        if (!partners.TryGetValue(deadId, out var survivorId) || learned.ContainsKey(survivorId)) return;
        var survivor = Utils.GetPlayerById(survivorId);
        if (survivor == null || !survivor.IsAlive()) return;
        var byExile = reason == CustomDeathReason.Vote;
        if (byExile ? !OptionOnExile.GetBool() : !OptionOnKill.GetBool()) return;
        var dead = Utils.GetPlayerById(deadId);
        if (dead == null) return;
        learned[survivorId] = dead.GetCustomRole();
        Logger.Info($"{survivor.GetNameWithRole()} は {dead.GetNameWithRole()} の役職を知った", nameof(Exposure));
        Utils.NotifyRoles(SpecifySeer: survivor);
    }

    private static string GetMarkOthers(PlayerControl seer, PlayerControl seen, bool isForMeeting)
    {
        seen ??= seer;
        if (seer == null || !OptionSeeEachOther.GetBool() || !partners.TryGetValue(seer.PlayerId, out var partner) || seen.PlayerId != partner) return "";
        return Utils.ColorString(Utils.GetRoleColor(CustomRoles.Exposure), "◇");
    }

    private static string GetLowerOthers(PlayerControl seer, PlayerControl seen, bool isForMeeting, bool isForHud)
    {
        seen ??= seer;
        if (seer == null || seer != seen || !learned.TryGetValue(seer.PlayerId, out var role)) return "";
        var partnerName = partners.TryGetValue(seer.PlayerId, out var pid) ? Utils.GetPlayerById(pid)?.GetRealName() ?? "?" : "?";
        return Utils.ColorString(Utils.GetRoleColor(CustomRoles.Exposure),
            string.Format(Translator.GetString("ExposureLearned"), partnerName, Utils.GetRoleName(role)));
    }
}
