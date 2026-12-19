using TownOfHostL.Roles.Core;
using static TownOfHostL.Options;
using AmongUs.GameOptions;
using UnityEngine;

namespace TownOfHostL.Roles.AddOns.Common;

/// <summary>停電の間も、視界が狭くならない属性</summary>
/// <remarks>元: TownOfHost-K (TownOfHost-hamo 経由)</remarks>
public static class Moon
{
    public static readonly AddOnInfo Info = new(
        CustomRoles.Moon,
        AddOnGroup.Buff,
        "#ffff33",
        "Mo",
        setupOptions: SetupCustomOption,
        applyGameOptions: ApplyGameOptions,
        chatCommand: "ムーン",
        assignAtRandom: true);

    public static void SetupCustomOption()
    {
        SetupRoleOptions(TabGroup.Addons, CustomRoles.Moon);
    }
    private static void ApplyGameOptions(PlayerControl player, IGameOptions opt)
    {
        if (!Utils.IsActive(SystemTypes.Electrical)) return;
        // ライティングが停電を打ち消している人に、重ねて掛けない
        if (player.Is(CustomRoles.AddLight) && AddLight.DisableLightOut) return;
        float crew = opt.GetFloat(FloatOptionNames.CrewLightMod), impostor = opt.GetFloat(FloatOptionNames.ImpostorLightMod);
        // インポスターの視界を持つ役職は、停電の影響を受けない値にもう直してある
        if (Mathf.Approximately(impostor, Main.DefaultImpostorVision) && Mathf.Approximately(crew, impostor * 5f)) return;
        opt.SetFloat(FloatOptionNames.CrewLightMod, crew * 5f);
        // 本人の画面がインポスターの役職は、クルーの視界にするため 1/5 にしてある
        if (Mathf.Approximately(impostor * 5f, crew)) opt.SetFloat(FloatOptionNames.ImpostorLightMod, crew);
    }
}
