using System;
using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Modules;

public static class RoleMerge
{
    private const int Slots = 4;
    private static readonly CustomRoles[] Unfit =
    {
        CustomRoles.AlienHijack, CustomRoles.EvilSatellite, CustomRoles.ConnectSaver, CustomRoles.Limiter, CustomRoles.Assassin,
        CustomRoles.Amnesiac, CustomRoles.JackalWolf, CustomRoles.Crewmate, CustomRoles.Impostor,
    };
    private static OptionItem on;
    private static readonly List<(FilterOptionItem a, FilterOptionItem b)> pairs = new();
    private static readonly Dictionary<CustomRoles, CustomRoles> second = new();
    private static readonly HashSet<CustomRoles> gainedKill = new();
    private static readonly Dictionary<byte, RoleBase> extra = new();

    public static void SetupCustomOption()
    {
        pairs.Clear();
        on = Craft.Toggle("RoleMerge", false);
        for (int i = 1; i <= Slots; i++)
        {
            int n = i;
            var a = Craft.Pick("RoleMergeA", $"RoleMergeA{i}", on, () => Unfit);
            var b = Craft.Pick("RoleMergeB", $"RoleMergeB{i}", on, () => Unfit);
            a.SetOptionName(() => Craft.Label("RoleMergeA", n));
            FilterOptionItem.LinkCollapsed(" ＋ ", "RoleMerge.Hint", a, b);
            pairs.Add((a, b));
        }
    }

    public static void Clear()
    {
        second.Clear();
        gainedKill.Clear();
        extra.Clear();
    }

    public static void Apply()
    {
        if (!on.GetBool()) return;
        foreach (var (oa, ob) in pairs)
        {
            CustomRoles a = oa.GetRole(), b = ob.GetRole();
            if (a == CustomRoles.NotAssigned || b == CustomRoles.NotAssigned || a == b || second.ContainsKey(a) || !RoleSet.Has(b) || RoleDraft.IsBanned(b)) continue;
            if (a.GetRoleInfo() is not { } ia || b.GetRoleInfo() is not { } ib) continue;
            second[a] = b;
            RoleTypes ba = ia.BaseRoleType(), bb = ib.BaseRoleType();
            bool ka = ia.IsDesyncImpostor || Craft.IsKillerBase(ba), kb = ib.IsDesyncImpostor || Craft.IsKillerBase(bb);
            Craft.Keep(ia);
            var baseB = ib.BaseRoleType;
            if (kb && !ka)
            {
                ia.BaseRoleType = Craft.IsKillerBase(bb) ? baseB : () => RoleTypes.Impostor;
                ia.IsDesyncImpostor = true;
                if (ia.CustomRoleType == CustomRoleTypes.Crewmate) ia.SetIntro(ia.IntroTeam, true, ia.IntroShowsImpostorCount);
                gainedKill.Add(a);
            }
            else if (ka == kb && ba is RoleTypes.Impostor or RoleTypes.Crewmate && ba != bb) ia.BaseRoleType = baseB;
            Logger.Info($"{a.Key()} ＋ {b.Key()}", "RoleMerge");
        }
    }

    public static bool LosesTasks(CustomRoles role) => gainedKill.Count > 0 && gainedKill.Contains(role);
    public static string Tail(CustomRoles role) => SecondOf(role) is var b && b != CustomRoles.NotAssigned ? $"＋{Utils.GetRoleName(b)}" : "";
    public static bool IsSecond(CustomRoles role) => second.Count > 0 && second.ContainsValue(role);
    public static CustomRoles SecondOf(CustomRoles role) => second.Count > 0 && second.TryGetValue(role, out var b) ? b : CustomRoles.NotAssigned;

    public static void Attach(PlayerControl player, CustomRoles role)
    {
        if (second.Count == 0 || SecondOf(role) is var b && (b == CustomRoles.NotAssigned || b.GetRoleInfo() == null)) return;
        try
        {
            var made = RoleBase.MakeExtra(SecondOf(role).GetRoleInfo(), player);
            extra[player.PlayerId] = made;
            made.Add();
            if (made is IUsePetButton { UsesPet: true } && Main.introDestroyed && GameStates.IsInGame) PetAbility.EnsurePet(player);
            if (made is ISelfVoter selfVoter) selfVoter.AddSelfVoter(player);
            if (made is IRoomTasker roomTasker) roomTasker.AddRoomTaker(player.PlayerId);
        }
        catch (Exception e) { Logger.Exception(e, $"RoleMerge.Attach {role.Key()}"); }
    }

    public static void Detach(byte id)
    {
        if (extra.Count == 0 || !extra.Remove(id, out var role)) return;
        RoleBase.DropExtra(role);
    }

    public static RoleBase Of(byte id) => extra.Count > 0 && extra.TryGetValue(id, out var r) && !r.IsGone ? r : null;
    public static RoleBase Extra(this PlayerControl pc) => extra.Count > 0 && pc ? Of(pc.PlayerId) : null;

    public static T RoleAs<T>(this PlayerControl pc) where T : class
        => pc.GetRoleClass() as T ?? pc.Extra() as T;
    public static IUsePetButton PetRole(this PlayerControl pc)
        => pc.GetRoleClass() is IUsePetButton { UsesPet: true } p ? p : pc.Extra() is IUsePetButton { UsesPet: true } q ? q : pc.GetRoleClass() as IUsePetButton;
    public static RoleBase AbilityRole(this PlayerControl pc)
        => pc.GetRoleClass() is var main && main is { HasAbility: false } && pc.Extra() is { HasAbility: true } second ? second : main;

    public static RoleBase[] All => extra.Count == 0
        ? CustomRoleManager.AllActiveRoles.Values.ToArray()
        : CustomRoleManager.AllActiveRoles.Values.Concat(extra.Values.Where(r => !r.IsGone)).ToArray();

    public static string NameTail(byte id, CustomRoles role)
        => extra.Count > 0 && extra.ContainsKey(id) && SecondOf(role) is var b && b != CustomRoles.NotAssigned ? "＋" + Utils.GetRoleName(b) : "";
}
