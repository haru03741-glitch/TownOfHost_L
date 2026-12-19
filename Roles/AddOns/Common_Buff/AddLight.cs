using System.Collections.Generic;
using UnityEngine;
using TownOfHostL.Roles.Core;
using static TownOfHostL.Options;
using AmongUs.GameOptions;
using TownOfHostL.Attributes;

namespace TownOfHostL.Roles.AddOns.Common;

public static class AddLight
{
    public static readonly AddOnInfo Info = new(
        CustomRoles.AddLight,
        AddOnGroup.Buff,
        "#eee5be",
        "Ｌ",
        setupOptions: SetupCustomOption,
        onAdd: Add,
        applyGameOptions: ApplyGameOptions,
        chatCommand: "ライティング",
        assignAtRandom: true);

    private static List<byte> playerIdList = new();

    private static OptionItem OptionAddCrewmateVision;
    private static OptionItem OptionAddImpostorVision;
    private static OptionItem OptionDisableLightOut;
    private static OptionItem OptionFlashlight;
    private static OptionItem OptionFlashlightSize;

    public static float AddCrewmateVision;
    public static float AddImpostorVision;
    public static bool DisableLightOut;
    /// <summary>懐中電灯を持たせるか (Modules/Flashlight)。</summary>
    public static bool FlashlightOn;
    public static float FlashlightSize;

    public static void SetupCustomOption()
    {
        SetupRoleOptions(TabGroup.Addons, CustomRoles.AddLight);
        OptionAddCrewmateVision = FloatOptionItem.Create("AddLightAddCrewmateVision", new(0f, 5f, 0.1f), 0.3f, TabGroup.Addons, false)
            .SetValueFormat(OptionFormat.Multiplier);
        OptionAddImpostorVision = FloatOptionItem.Create("AddLightAddImpostorVision", new(0f, 5f, 0.1f), 0.5f, TabGroup.Addons, false)
            .SetValueFormat(OptionFormat.Multiplier);
        OptionDisableLightOut = BooleanOptionItem.Create("AddLighterDisableLightOut", true, TabGroup.Addons, false);
        OptionFlashlight = BooleanOptionItem.Create("AddLightFlashlight", false, TabGroup.Addons, false);
        OptionFlashlightSize = FloatOptionItem.Create("AddLightFlashlightSize", new(0.1f, 1.5f, 0.05f), 0.5f, TabGroup.Addons, false).SetParent(OptionFlashlight)
            .SetValueFormat(OptionFormat.Multiplier);
    }
    [GameModuleInitializer]
    public static void Init()
    {
        playerIdList = new();

        AddCrewmateVision = OptionAddCrewmateVision.GetFloat();
        AddImpostorVision = OptionAddImpostorVision.GetFloat();
        DisableLightOut = OptionDisableLightOut.GetBool();
        FlashlightOn = OptionFlashlight.GetBool() && CustomRoles.AddLight.IsEnable();
        FlashlightSize = OptionFlashlightSize.GetFloat();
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

        opt.SetFloat(crewLightMod, opt.GetFloat(crewLightMod) + AddCrewmateVision);
        opt.SetFloat(impostorLightMod, opt.GetFloat(impostorLightMod) + AddImpostorVision);

        if (Utils.IsActive(SystemTypes.Electrical) && DisableLightOut)
            opt.SetFloat(crewLightMod, opt.GetFloat(crewLightMod) * 5);
    }

    public static bool IsEnable => playerIdList.Count > 0;
    public static bool IsThisRole(byte playerId) => playerIdList.Contains(playerId);
}