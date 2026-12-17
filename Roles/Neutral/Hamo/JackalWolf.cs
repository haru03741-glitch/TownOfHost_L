using TownOfHostL.Roles.Neutral;
using System;

using System.Collections.Generic;

using AmongUs.GameOptions;




using TownOfHostL.Roles.Core;

using TownOfHostL.Roles.Core.Interfaces;

using UnityEngine;
using static TownOfHostL.Translator;



namespace TownOfHostL.Roles.Neutral;



public sealed class JackalWolf : RoleBase, ILNKiller, IUsePhantomButton, IDoubleTrigger, IKillFlashSeeable, ISidekickable, ISchrodingerCatOwner, IUsePetButton, IDissolvingKiller, ITeammateKiller

{

    // 役職の元: TownOfHost-hamo (TownOfHost_K のジャッカルウルフに 2 つ目の付与役職を足した版)
    public static readonly SimpleRoleInfo RoleInfo =

        SimpleRoleInfo.Create(
            typeof(JackalWolf),
            player => new JackalWolf(player),
            CustomRoles.JackalWolf,
            () => CurrentHaveRole().GetRoleInfo()?.BaseRoleType?.Invoke() ?? RoleTypes.Impostor,
            CustomRoleTypes.Neutral,
            (int)Options.offsetId.Hamo + 52500,
            SetupOptionItem,
            "Jaw",
            "#00b4eb",
            isDesyncImpostor: true,
            countType: CountTypes.Jackal,
            assignInfo: new RoleAssignInfo(CustomRoles.JackalWolf, CustomRoleTypes.Neutral)

            {

                AssignCountRule = new(1, 1, 1)

            },
            flags: RoleFlags.NeutralKiller
        );

    public JackalWolf(PlayerControl player)

    : base(

        RoleInfo,

        player

    )

    {

        CanVent = OptionCanVent.GetBool();

        CanUseSabotage = OptionCanUseSabotage.GetBool();

        JackalCanAlsoBeExposedToJMafia = OptionJackalCanAlsoBeExposedToJMafia.GetBool();

        JackalMafiaCanAlsoBeExposedToJackal = OptionJJackalMafiaCanAlsoBeExposedToJackal.GetBool();

    }

    static OptionItem OptionCanVent;

    static OptionItem OptionCanUseSabotage;

    static OptionItem OptionHasImpostorVision;

    static OptionItem OptionJackalCanAlsoBeExposedToJMafia;

    static OptionItem OptionJJackalMafiaCanAlsoBeExposedToJackal;

    static OptionItem OptionJJackalCanKillMafia;

    private static bool JackalCanAlsoBeExposedToJMafia;

    private static bool JackalMafiaCanAlsoBeExposedToJackal;

    public static bool CanVent;

    public static bool CanUseSabotage;

    public static FilterOptionItem OptionHaveRole; static CustomRoles haverole;
    public static FilterOptionItem OptionHaveRole2;
    static CustomRoles pickedRole = CustomRoles.NotAssigned;
    static List<CustomRoles> HaveRoleCandidates()
    {
        var list = new List<CustomRoles>();
        if (OptionHaveRole?.GetBool() == true) list.Add(OptionHaveRole.GetRole());
        if (OptionHaveRole2?.GetBool() == true && !list.Contains(OptionHaveRole2.GetRole())) list.Add(OptionHaveRole2.GetRole());
        return list;
    }
    static CustomRoles CurrentHaveRole()
    {
        if (pickedRole is not CustomRoles.NotAssigned) return pickedRole;
        var list = HaveRoleCandidates();
        return list.Count > 0 ? list[0] : CustomRoles.Impostor;
    }
    [HarmonyLib.HarmonyPatch(typeof(AmongUsClient), nameof(AmongUsClient.CoStartGame))]
    [TownOfHostL.Core.Modes.PatchBundle(TownOfHostL.Core.Modes.PatchBundles.Standard)]
    static class PickHaveRolePatch
    {
        public static void Prefix()
        {
            try
            {
                pickedRole = CustomRoles.NotAssigned;
                if (AmongUsClient.Instance == null || !AmongUsClient.Instance.AmHost) return;
                var list = HaveRoleCandidates();
                pickedRole = list.Count > 0 ? list[IRandom.Instance.Next(list.Count)] : CustomRoles.Impostor;
                if (list.Count > 1) Logger.Info($"付与役職を {string.Join(" / ", list)} から {pickedRole} に決定", "JackalWolf");
            }
            catch (Exception e) { Logger.Warn($"付与役職の抽選に失敗: {e.Message}", "JackalWolf"); }
        }
    }

    RoleBase AddRole;



    public static bool GetCanUseSabotageOption() => OptionCanUseSabotage?.GetBool() ?? false;



    static CustomRoles[] InvalidRoles()

    {

        List<CustomRoles> InvalidRoles = new();

        foreach (var data in CustomRoleManager.AllRolesInfo)

        {

            if (data.Key.IsImpostor() is false && data.Key is not CustomRoles.NotAssigned) continue;

            if (data.Key is CustomRoles.AlienHijack or CustomRoles.EvilSatellite or CustomRoles.ConnectSaver

            or CustomRoles.Limiter or CustomRoles.Assassin or CustomRoles.Amnesiac)

            {

                InvalidRoles.Add(data.Key);

                continue;

            }

        }

        return InvalidRoles.ToArray();

    }

    enum OptionName

    {

        AssassinHaveRole

    }

    public static void SetupOptionItem()

    {

        OptionHaveRole = FilterOptionItem.Create(RoleInfo, OptionName.AssassinHaveRole, 0, false, null, true, false, false, false, false, () => InvalidRoles());
        OptionHaveRole2 = FilterOptionItem.Create(RoleInfo, OptionName.AssassinHaveRole, 0, false, null, true, false, false, false, false, () => InvalidRoles());
        OptionHaveRole2.SetKeyName("AssassinHaveRole2");
        OptionHaveRole2.SetOptionName(() => GetString("JackalWolfSecondRole"));
        FilterOptionItem.Link(OptionHaveRole, OptionHaveRole2);



        OptionCanVent = BooleanOptionItem.Create(RoleInfo, GeneralOption.CanVent, true, false);

        OptionCanUseSabotage = BooleanOptionItem.Create(RoleInfo, GeneralOption.CanUseSabotage, false, false);

        OptionHasImpostorVision = BooleanOptionItem.Create(RoleInfo, GeneralOption.ImpostorVision, true, false);

        OptionJJackalCanKillMafia = BooleanOptionItem.Create(RoleInfo, "JackalCanKillMafia", false, false);

        OptionJJackalMafiaCanAlsoBeExposedToJackal = BooleanOptionItem.Create(RoleInfo, "JackalMafiaCanAlsoBeExposedToJackal", false, false);

        OptionJackalCanAlsoBeExposedToJMafia = BooleanOptionItem.Create(RoleInfo, "JackalCanAlsoBeExposedToJMafia", true, false);

        RoleAddAddons.Create(RoleInfo, NeutralKiller: true);

    }

    public override void Add()

    {

        haverole = CurrentHaveRole();

        if (CustomRoleManager.AllRolesInfo.TryGetValue(haverole, out var roleinfo))

        {

            AddRole = CreateInnerRole(roleinfo);

            Logger.Info($"JackalWolf + {haverole}", "JackalWolf");

        }

        AddRole?.Add();

        Player.AddDoubleTrigger();

    }

    public override void OnDestroy()

    {

        if (AddRole is not null)

        {

            DestroyInnerRole(AddRole);

        }

        AddRole = null;

        haverole = CustomRoles.NotAssigned;

    }

    public override void OnFixedUpdate(PlayerControl player) => AddRole?.OnFixedUpdate(player);

    public override void OnSpawn(bool initialState = false) => AddRole?.OnSpawn(initialState);

    public override void OnStartMeeting() => AddRole?.OnStartMeeting();

    public override bool VotingResults(ref NetworkedPlayerInfo Exiled, ref bool IsTie, Dictionary<byte, int> vote, byte[] mostVotedPlayers, bool ClearAndExile)

        => AddRole?.VotingResults(ref Exiled, ref IsTie, vote, mostVotedPlayers, ClearAndExile) ?? false;

    public override bool CheckAnyVote(byte votedForId, PlayerControl voter)

        => AddRole?.CheckAnyVote(votedForId, voter) ?? true;

    public override void OverrideShowMainRoleText(ref Color roleColor, ref string roleText)

    {

        if (AddRole is null || haverole is CustomRoles.Impostor) return;



        roleText += $"<size=50%>{GetString($"{haverole}")}</size>";

    }


    public override bool OnEnterVent(PlayerPhysics physics, int ventId) => AddRole?.OnEnterVent(physics, ventId) ?? true;

    public override bool CanVentMoving(PlayerPhysics physics, int ventId) => AddRole?.CanVentMoving(physics, ventId) ?? true;

    public override bool CanUseAbilityButton() => AddRole?.CanUseAbilityButton() ?? false;

    public override void ApplyGameOptions(IGameOptions opt)

    {

        opt.SetVision(OptionHasImpostorVision.GetBool());

        AddRole?.ApplyGameOptions(opt);

    }

    // 味方のジャッカル陣営の押しは、キル以外の押し (サイドキック化など) も受けない
    public override bool OnCheckPressAsTarget(MurderInfo info)
    {
        // サドンデスは自分以外がみな敵 (チーム戦の味方はキルの判定が止める)
        if (info.IsSuicide || SuddenDeath.Active || !info.AttemptKiller.Is(CountTypes.Jackal) || OptionJJackalCanKillMafia.GetBool()) return true;
        info.DoKill = false;
        info.AttemptKiller.SetKillCooldown(ForceProtect: true);
        return false;
    }
    public override bool OnCheckMurderAsTarget(MurderInfo info)

    {

        (var killer, var target) = info.AttemptTuple;

        if (!SuddenDeath.Active && killer.Is(CountTypes.Jackal) && !OptionJJackalCanKillMafia.GetBool())

        {

            info.DoKill = false;

            killer.SetKillCooldown(ForceProtect: true);

            return false;

        }

        return AddRole?.OnCheckMurderAsTarget(info) ?? true;

    }

    public override void OnMurderPlayerAsTarget(MurderInfo info) => AddRole?.OnMurderPlayerAsTarget(info);
    public override void OnRevived() => AddRole?.OnRevived();

    public override void OnShapeshift(PlayerControl target) => AddRole?.OnShapeshift(target);

    public override bool OnCheckShapeshift(PlayerControl target, ref bool shouldAnimate) => AddRole?.OnCheckShapeshift(target, ref shouldAnimate) ?? true;
    // 付けた役職がファントムの能力を消える時に使う物なら、その処理へ渡す (渡さないと能力が働かずに消えるだけになる)
    public override bool OnCheckVanish(ref float killCooldown, ref bool canResetAbilityCooldown) => AddRole?.OnCheckVanish(ref killCooldown, ref canResetAbilityCooldown) ?? true;

    public override void OnReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target) => AddRole?.OnReportDeadBody(reporter, target);

    public override bool CanClickUseVentButton => AddRole?.CanClickUseVentButton ?? true;

    public override string MeetingAddMessage() => AddRole?.MeetingAddMessage() ?? "";

    public override (byte? votedForId, int? numVotes, bool doVote) ModifyVote(byte voterId, byte sourceVotedForId, bool isIntentional) => AddRole?.ModifyVote(voterId, sourceVotedForId, isIntentional) ?? (null, null, true);

    public override void OnExileWrapUp(NetworkedPlayerInfo exiled, ref bool DecidedWinner) => AddRole?.OnExileWrapUp(exiled, ref DecidedWinner);

    public override void AfterMeetingTasks() => AddRole?.AfterMeetingTasks();

    public override void OnIntroEnd() => AddRole?.OnIntroEnd();

    public override bool OnInvokeSabotage(SystemTypes systemType) => AddRole?.OnInvokeSabotage(systemType) ?? true;

    public override bool OnSabotage(PlayerControl player, SystemTypes systemType) => AddRole?.OnSabotage(player, systemType) ?? true;

    public override void AfterSabotage(SystemTypes systemType) => AddRole?.AfterSabotage(systemType);

    public override bool NeedsSeenNames => JackalMafiaCanAlsoBeExposedToJackal || AddRole != null;

    public override void OverrideProgressTextAsSeer(PlayerControl seen, ref bool enabled, ref string text)

    => AddRole?.OverrideProgressTextAsSeer(seen, ref enabled, ref text);

    public override void OverrideProgressTextAsSeen(PlayerControl seer, ref bool enabled, ref string text)

    => AddRole?.OverrideProgressTextAsSeen(seer, ref enabled, ref text);

    public override bool KnowsRoleOf(PlayerControl seen, bool isMeeting)
        => ((seen.Is(CustomRoles.Jackal) || seen.Is(CustomRoles.JackalMafia) || seen.Is(CustomRoles.JackalAlien) || seen.Is(CustomRoles.JackalWolf)) && JackalMafiaCanAlsoBeExposedToJackal)
            || (AddRole?.KnowsRoleOf(seen, isMeeting) ?? false);

    public override void OverrideDisplayRoleNameAsSeer(PlayerControl seen, bool isMeeting, ref TownOfHostL.Core.RoleNameView view)
        => AddRole?.OverrideDisplayRoleNameAsSeer(seen, isMeeting, ref view);

    public override bool ShowsRoleTo(PlayerControl seer, bool isMeeting)
        => ((seer.Is(CustomRoles.Jackal) || seer.Is(CustomRoles.JackalMafia) || seer.Is(CustomRoles.JackalAlien) || seer.Is(CustomRoles.JackalWolf)) && JackalCanAlsoBeExposedToJMafia)
            || (AddRole?.ShowsRoleTo(seer, isMeeting) ?? false);

    public override void OverrideDisplayRoleNameAsSeen(PlayerControl seer, bool isMeeting, ref TownOfHostL.Core.RoleNameView view)
        => AddRole?.OverrideDisplayRoleNameAsSeen(seer, isMeeting, ref view);



    public override string GetProgressText(bool comms = false) => (AddRole?.GetProgressText(comms) ?? AddRole?.GetProgressText(comms));

    public override string GetMark(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false) => AddRole?.GetMark(seer, seen, isForMeeting);

    public override string GetLowerText(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false, bool isForHud = false) => AddRole?.GetLowerText(seer, seen, isForMeeting, isForHud);

    public override string GetSuffix(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false) => AddRole?.GetSuffix(seer, seen, isForMeeting);

    public override string GetAbilityButtonText() => AddRole?.GetAbilityButtonText();


    public override bool CancelReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target, ref DontReportReason reason)

        => AddRole?.CancelReportDeadBody(reporter, target, ref reason) ?? false;

    public override CustomRoles TellResults(PlayerControl player) => AddRole?.TellResults(player) ?? CustomRoles.NotAssigned;

    public override RoleTypes? AfterMeetingRole => AddRole?.AfterMeetingRole ?? null;

    public override void CheckWinner(GameOverReason reason) => AddRole?.CheckWinner(reason);
    public override void OnPlayerDead(PlayerControl player) => AddRole?.OnPlayerDead(player);
    public override void OnPlayerLeft(byte playerId) => AddRole?.OnPlayerLeft(playerId);
    public override void OnAddedMidGame() => AddRole?.OnAddedMidGame();
    public override void OnFixSabotage(PlayerControl player, SystemTypes systemType, byte amount) => AddRole?.OnFixSabotage(player, systemType, amount);
    public override void OnVentilationSystemUpdate(PlayerControl user, VentilationSystem.Operation operation, int ventId) => AddRole?.OnVentilationSystemUpdate(user, operation, ventId);
    public override bool CanTask() => AddRole?.CanTask() ?? base.CanTask();

    public bool CanKill => AddRole is IKiller killer ? killer.CanKill : true;

    public bool IsKiller => AddRole is IKiller killer ? killer.IsKiller : true;

    public bool CanUseKillButton() => AddRole is IKiller killer ? killer.CanUseKillButton() : CanKill;

    public float CalculateKillCooldown() => AddRole is IKiller killer ? killer.CalculateKillCooldown() : Options.DefaultKillCooldown;

    public bool CanUseSabotageButton() => CanUseSabotage && (AddRole is IKiller killer ? killer.CanUseSabotageButton() : true);

    public bool CanUseImpostorVentButton() => CanVent && (AddRole is IKiller killer ? killer.CanUseImpostorVentButton() : true);

    // 中の役職のキル以外の押しも、守りより前に振り分ける。2 回押しが押しを取る時は中の役職へ回さない (キルの判定がそちらを先に振り分ける)
    public bool OnCheckMurderBeforeGuards(MurderInfo info)
        => AddRole is not IKiller killer || (Player.CanDoubleTrigger() && CheckAction) || killer.OnCheckMurderBeforeGuards(info);

    public void OnCheckMurderAsKiller(MurderInfo info) { if (AddRole is IKiller killer) killer.OnCheckMurderAsKiller(info); }

    public void OnCheckMurderDontKill(MurderInfo info) { if (AddRole is IKiller killer) killer.OnCheckMurderDontKill(info); }

    public void OnMurderPlayerAsKiller(MurderInfo info) { if (AddRole is IKiller killer) killer.OnMurderPlayerAsKiller(info); }

    public bool OverrideKillButtonText(out string text)

    {

        if ((AddRole as IKiller)?.OverrideKillButtonText(out var killbuttontext) is true)

        {

            text = killbuttontext;

            return true;

        }

        text = default;

        return false;

    }

    public SchrodingerCat.TeamType SchrodingerCatChangeTo => SchrodingerCat.TeamType.Jackal;

    // 中の役職の能力・表示の窓口 (渡さないと、中の役職の能力が働かない・残り回数が出ない)
    public override bool RevengesOnExile => AddRole?.RevengesOnExile ?? false;
    public override bool CanRevengeOn(PlayerControl candidate) => AddRole?.CanRevengeOn(candidate) ?? true;
    public override bool ShowsRoleColorToAll(bool isMeeting) => AddRole?.ShowsRoleColorToAll(isMeeting) ?? false;
    public override int? UsesRemaining => AddRole?.UsesRemaining;
    public override bool UsesOnKillButton => AddRole?.UsesOnKillButton ?? base.UsesOnKillButton;
    bool IUsePetButton.UsesPet => AddRole is IUsePetButton pet && pet.UsesPet;
    string IUsePetButton.PetButtonText => AddRole is IUsePetButton pet ? pet.PetButtonText : null;
    bool IUsePetButton.PetReplacesKillButton => AddRole is IUsePetButton pet && pet.PetReplacesKillButton;
    public override bool UsesOnPetButton => AddRole?.UsesOnPetButton ?? base.UsesOnPetButton;
    void IUsePetButton.OnPet() { if (AddRole is IUsePetButton pet) pet.OnPet(); }
    bool IDissolvingKiller.DissolvesBody(PlayerControl target) => AddRole is IDissolvingKiller dissolver && dissolver.DissolvesBody(target);
    bool ITeammateKiller.CanKillTeammates => AddRole is ITeammateKiller teammateKiller && teammateKiller.CanKillTeammates;
    bool IUsePhantomButton.SyncAbilityCooldownWithKillCooldown => AddRole is IUsePhantomButton synced && synced.SyncAbilityCooldownWithKillCooldown;
    void IUsePhantomButton.SetSyncedAbilityCooldown(float cooldown) { if (AddRole is IUsePhantomButton synced) synced.SetSyncedAbilityCooldown(cooldown); }
    bool IUsePhantomButton.IsPhantomRole => AddRole is IUsePhantomButton iusephantom && iusephantom?.IsPhantomRole is true;

    bool IUsePhantomButton.UseOneclickButton => AddRole is IUsePhantomButton iusephantom && iusephantom?.UseOneclickButton is true;

    bool IUsePhantomButton.IsresetAfterKill => AddRole is IUsePhantomButton iusephantom && iusephantom.IsresetAfterKill;

    public void OnClick(ref bool AdjustKillCooldown, ref bool? ResetCooldown)

    {

        if (AddRole is IUsePhantomButton iusephantom)

        {

            iusephantom.OnClick(ref AdjustKillCooldown, ref ResetCooldown);

        }

    }

    public bool CheckAction => (AddRole as IDoubleTrigger)?.CheckAction ?? false;

    public bool SingleAction(PlayerControl killer, PlayerControl target)

    {

        return (AddRole as IDoubleTrigger)?.SingleAction(killer, target) ?? true;

    }



    public bool DoubleAction(PlayerControl killer, PlayerControl target)

    {

        return (AddRole as IDoubleTrigger)?.DoubleAction(killer, target) ?? true;

    }

    public bool? CheckKillFlash(MurderInfo info) => (AddRole as IKillFlashSeeable)?.CheckKillFlash(info) ?? false;

}

