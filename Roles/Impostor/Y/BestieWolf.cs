using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using AmongUs.GameOptions;

using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Roles.Impostor;
public sealed class BestieWolf : RoleBase, IImpostor
{
    public static readonly SimpleRoleInfo RoleInfo =
         SimpleRoleInfo.Create(
            typeof(BestieWolf),
            player => new BestieWolf(player),
            CustomRoles.BestieWolf,
            () => RoleTypes.Impostor,
            CustomRoleTypes.Impostor,
            (int)Options.offsetId.ImpY + 1300,
            SetupOptionItem,
            "ベスティーウルフ"
        );
    public override string GetRoleKey(bool infoLong)
        => infoLong || Main.AliveImpostorCount >= 2 ? null : "AfterBestieWolf";
    public BestieWolf(PlayerControl player)
    : base(
        RoleInfo,
        player
    )
    {
        KillCooldownSeveral = OptionKillCooldownSeveral.GetFloat();
        KillCooldownSingle = OptionKillCooldownSingle.GetFloat();
        grantMethod = (grantMethodOption)OptionGrantMethod.GetValue();

        for (int i = 0; i < 5; i++)
        {
            if (BuffAddonAssignTarget[i].GetValue() == 0 || !RoleSet.Has(BuffAddonRoles[BuffAddonAssignTarget[i].GetValue() - 1]))//Random
            {
                grantAddonRole[i] = RandomAddon();
                Logger.Info($"ランダム付与属性決定：{grantAddonRole[i]}", "BestieWolf");
            }
            else
            {
                grantAddonRole[i] = BuffAddonRoles[BuffAddonAssignTarget[i].GetValue() - 1];
                Logger.Info($"付与属性：{grantAddonRole[i]}", "BestieWolf");
            }
        }

        if (grantMethod == grantMethodOption.GrantRandom)
        {
            grantAddonRole = grantAddonRole.OrderBy(x => IRandom.Instance.Next(5)).ToArray();
        }
    }
    private static OptionItem OptionKillCooldownSeveral;
    private static OptionItem OptionKillCooldownSingle;
    private static OptionItem OptionGrantMethod;
    private static OptionItem[] BuffAddonAssignTarget = new OptionItem[5];

    enum OptionName
    {
        BestieWolfKillCooldownSeveral,
        BestieWolfKillCooldownSingle,
        BestieWolfGrantMethod,
        BestieWolfBuffAddonAssignTarget1,
        BestieWolfBuffAddonAssignTarget2,
        BestieWolfBuffAddonAssignTarget3,
        BestieWolfBuffAddonAssignTarget4,
        BestieWolfBuffAddonAssignTarget5,
    }
    enum grantMethodOption
    {
        GrantOrder,
        GrantRandom,
    };
    grantMethodOption grantMethod;

    private static float KillCooldownSeveral;
    private static float KillCooldownSingle;
    // 1 人ずつ持つ (static だと 2 人目の抽選が 1 人目の分を上書きする)
    private CustomRoles[] grantAddonRole = { CustomRoles.NotAssigned, CustomRoles.NotAssigned, CustomRoles.NotAssigned, CustomRoles.NotAssigned, CustomRoles.NotAssigned };

    public static PlayerControl EnableKillFlash = null;
    int killCount = 0;
    bool isChainKilling = false;

    // 選んだ属性は番号で保存されるので、hamo の属性は後ろに足す
    static CustomRoles[] BuffAddonRoles = CustomRolesHelper.AllAddOnRoles.Where(role => role.IsBuffAddOn() && role != CustomRoles.Loyalty).OrderBy(RoleSet.IsHamoOnly).ToArray();
    // 今の組の属性からくじで選ぶ。選んだ属性が今の組に無い時も同じ
    static CustomRoles RandomAddon()
    {
        var pool = BuffAddonRoles.Where(RoleSet.Has).ToArray();
        return pool[IRandom.Instance.Next(0, pool.Length)];
    }
    static string[] buffRoleArrays = BuffAddonRoles.Select(role => role.ToString()).ToArray();
    static string[] randArrays = { "Random" };
    static string[] selectStringArray = randArrays.Concat(buffRoleArrays).ToArray();
    public static void SetupOptionItem()
    {
        OptionKillCooldownSeveral = FloatOptionItem.Create(RoleInfo, OptionName.BestieWolfKillCooldownSeveral, new(2.5f, 180f, 2.5f), 30f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionKillCooldownSingle = FloatOptionItem.Create(RoleInfo, OptionName.BestieWolfKillCooldownSingle, new(2.5f, 180f, 2.5f), 30f, false)
            .SetValueFormat(OptionFormat.Seconds);
        OptionGrantMethod = StringOptionItem.Create(RoleInfo, OptionName.BestieWolfGrantMethod, EnumHelper.GetAllNames<grantMethodOption>(), 0, false);

        for (int i = 0; i < 5; i++)
        {
            Enum name = null;
            switch(i)
            {
                case 0: name = OptionName.BestieWolfBuffAddonAssignTarget1; break;
                case 1: name = OptionName.BestieWolfBuffAddonAssignTarget2; break;
                case 2: name = OptionName.BestieWolfBuffAddonAssignTarget3; break;
                case 3: name = OptionName.BestieWolfBuffAddonAssignTarget4; break;
                case 4: name = OptionName.BestieWolfBuffAddonAssignTarget5; break;
            }
            BuffAddonAssignTarget[i] = StringOptionItem.Create(RoleInfo, name, selectStringArray, 0, false);
        }
    }
    // 試合を跨いで前の試合のインスタンスが残らないようにする
    public override void OnDestroy()
    {
        EnableKillFlash = null;
    }

    public override void Add()
    {
        killCount = 0;
        isChainKilling = false;
    }

    public float CalculateKillCooldown() => Main.AliveImpostorCount >= 2 ? KillCooldownSeveral : KillCooldownSingle;
    public override string GetProgressText(bool comms = false)
    {
        if (!Player.IsAlive() || Main.AliveImpostorCount <= 1 || killCount > 5) return string.Empty;

        return Utils.ColorString(Palette.ImpostorRed, $"[{killCount}]");
    }
    public void OnMurderPlayerAsKiller(MurderInfo info)
    {
        (var killer, var target) = info.AttemptTuple;

        if (Main.AliveImpostorCount >= 2)
        {
            // 付ける属性は 5 つまで。6 回目からは付けない (配列の外を引くと、キルの後処理が止まる)
            if (killCount >= grantAddonRole.Length) return;
            foreach(var imp in Main.AllAlivePlayerControls.Where(pc=>pc.Is(CustomRoleTypes.Impostor)))
            {
                if (imp == Player) continue;//自身ではない

                imp.RpcSetCustomRole(grantAddonRole[killCount]);
            }
            killCount++;
        }
        else //単独インポスター
        {
            if (!AmongUsClient.Instance.AmHost) return; //爆破処理はホストのみ
            if (isChainKilling) return; //巻き添えキルから更に巻き添えを起こさない

            (float d, PlayerControl pc) nearTarget = (2.3f, null);
            foreach (var fire in Main.AllAlivePlayerControls)
            {
                if (fire == killer || fire == target) continue;
                var pos = target.transform.position;
                var dis = Vector2.Distance(pos, fire.transform.position);

                if (dis < nearTarget.d)
                {
                    nearTarget = (dis, fire);
                }
            }
            if (nearTarget.pc != null)
            {
                EnableKillFlash = nearTarget.pc;
                isChainKilling = true;
                try
                {
                    if (CustomRoleManager.OnCheckMurder(
                            killer, nearTarget.pc,
                            nearTarget.pc, nearTarget.pc,
                            true))
                    {
                        nearTarget.pc.SetRealKiller(killer);
                    }
                    // 守りで巻き添えが通らなかった時は、全員へのキルフラッシュの印を外す (残すと、その人が後で別の人に殺された時も全員に出る)
                    else EnableKillFlash = null;
                }
                finally
                {
                    isChainKilling = false;
                }
            }
        }
    }

}