using System.Collections.Generic;
using UnityEngine;
using TownOfHostL.Roles.Core;
using static TownOfHostL.Options;
using AmongUs.GameOptions;
using TownOfHostL.Attributes;

namespace TownOfHostL.Roles.AddOns.Common;

public static class Sunglasses
{
    public static readonly AddOnInfo Info = new(
        CustomRoles.Sunglasses,
        AddOnGroup.Debuff,
        "#883fd1",
        "Sg",
        setupOptions: SetupCustomOption,
        onAdd: Add,
        applyGameOptions: ApplyGameOptions,
        chatCommand: "サングラス",
        assignAtRandom: true);

    private static List<byte> playerIdList = new();

    private static OptionItem OptionSubCrewmateVision;
    private static OptionItem OptionSubImpostorVision;

    public static float SubCrewmateVision;
    public static float SubImpostorVision;

    public static void SetupCustomOption()
    {
        SetupRoleOptions(TabGroup.Addons, CustomRoles.Sunglasses);
        AddOnValues.SetupShared(CustomRoles.Sunglasses);
        OptionSubCrewmateVision = FloatOptionItem.Create("SunglassesSubCrewmateVision", new(0f, 5f, 0.05f), 0.2f, TabGroup.Addons, false)
            .SetValueFormat(OptionFormat.Multiplier);
        OptionSubImpostorVision = FloatOptionItem.Create("SunglassesSubImpostorVision", new(0f, 5f, 0.1f), 0.5f, TabGroup.Addons, false)
            .SetValueFormat(OptionFormat.Multiplier);
    }
    [GameModuleInitializer]
    public static void Init()
    {
        playerIdList = new();

        SubCrewmateVision = OptionSubCrewmateVision.GetFloat();
        SubImpostorVision = OptionSubImpostorVision.GetFloat();
    }
    public static void Add(byte playerId)
    {
        if (!playerIdList.Contains(playerId))
            playerIdList.Add(playerId);
    }
    public static void ApplyGameOptions(PlayerControl player, IGameOptions opt)
    {
        var crewLightMod = FloatOptionNames.CrewLightMod;
        var impostorLightMod = FloatOptionNames.ImpostorLightMod;

        // 倍率を決めてあれば、引く代わりに掛ける
        float rate = AddOnValues.Of(player, CustomRoles.Sunglasses, AddOnValues.Vision)?.GetFloat() ?? 0f;
        if (rate > 0f)
        {
            opt.SetFloat(crewLightMod, opt.GetFloat(crewLightMod) * rate / 100f);
            opt.SetFloat(impostorLightMod, opt.GetFloat(impostorLightMod) * rate / 100f);
            return;
        }
        opt.SetFloat(crewLightMod, opt.GetFloat(crewLightMod) - SubCrewmateVision);
        opt.SetFloat(impostorLightMod, opt.GetFloat(impostorLightMod) - SubImpostorVision);
    }

    public static bool IsEnable => playerIdList.Count > 0;
    public static bool IsThisRole(byte playerId) => playerIdList.Contains(playerId);
}