using System.Collections.Generic;
using System.Linq;
using System.Text;
using AmongUs.GameOptions;
using HarmonyLib;
using UnityEngine;
using TownOfHostL.Modules;
using TownOfHostL.Patches;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Roles.Crewmate;

public sealed class NiceHacker : RoleBase, IUsePetButton
{
    // 役職の元: TownOfHost-hamo
    public static readonly SimpleRoleInfo RoleInfo =
        SimpleRoleInfo.Create(
            typeof(NiceHacker),
            player => new NiceHacker(player),
            CustomRoles.NiceHacker,
            () => RoleTypes.Crewmate,
            CustomRoleTypes.Crewmate,
            (int)Options.offsetId.Hamo + 992600,
            SetupOptionItem,
            "nhk",
            "#C2FF00"
        );

    public NiceHacker(PlayerControl player)
    : base(RoleInfo, player)
    {
        canSeeDeadBody = OptionCanSeeDeadBody.GetBool();
        maxCount = OptionMaxCount.GetInt();
        secondsBefore = OptionSecondsBefore.GetFloat();
    }

    private static OptionItem OptionCanSeeDeadBody;
    private static OptionItem OptionMaxCount;
    private static OptionItem OptionSecondsBefore;
    enum OptionName
    {
        NiceHackerCanSeeDeadBody,
        NiceHackerMaxCount,
        NiceHackerSecondsBefore,
    }
    private static bool canSeeDeadBody;
    private static int maxCount;
    private static float secondsBefore;

    private bool hackMode;
    private int remaining;
    private readonly Dictionary<byte, string> nameAdmin = new();
    private string lastText = "";
    private readonly Queue<(float time, string text)> history = new();
    private float nextRecordAt;
    private const float RecordInterval = 0.5f;

    private static void SetupOptionItem()
    {
        OptionCanSeeDeadBody = BooleanOptionItem.Create(RoleInfo, OptionName.NiceHackerCanSeeDeadBody, false, false);
        OptionMaxCount = IntegerOptionItem.Create(RoleInfo, OptionName.NiceHackerMaxCount, new(1, 99, 1), 3, false)
            .SetValueFormat(OptionFormat.Times);
        OptionSecondsBefore = FloatOptionItem.Create(RoleInfo, OptionName.NiceHackerSecondsBefore, new(0f, 30f, 0.5f), 10f, false)
            .SetValueFormat(OptionFormat.Seconds);
    }

    public override void Add()
    {
        hackMode = false;
        remaining = maxCount;
        history.Clear();
        nameAdmin.Clear();
        killerMask.Clear();
    }

    public override bool OnEnterVent(PlayerPhysics physics, int ventId) => false;

    string IUsePetButton.PetButtonText => TownOfHostL.Translator.GetString("PetButtonSwitchMode");
    void IUsePetButton.OnPet() => OnPet();
    private void OnPet()
    {
        if (!AmongUsClient.Instance.AmHost || Player == null || !Player.IsAlive() || GameStates.IsMeeting) return;
        if (!killerMask.TryToggle()) return;
        SetMode(!hackMode);
    }

    private void SetMode(bool hack)
    {
        hackMode = hack;
        if (!AmongUsClient.Instance.AmHost || Player == null) return;
        var clientId = Player.GetClientId();
        if (Player.IsAlive() && (clientId != -1 || Player == PlayerControl.LocalPlayer))
        {
            if (hack)
            {
                killerMask.Hide(Player, includeHost: false);
                SetRoleForClient(Player, RoleTypes.Shapeshifter, clientId);
            }
            else
            {
                SetRoleForClient(Player, RoleTypes.Crewmate, clientId);
                killerMask.Restore(Player);
            }
        }
        if (Player == PlayerControl.LocalPlayer && HudManager.InstanceExists)
        {
            var hud = HudManager.Instance;
            hud.KillButton.ToggleVisible(false);
            hud.ImpostorVentButton.ToggleVisible(false);
            hud.SabotageButton.ToggleVisible(false);
        }
        Logger.Info($"{Player.GetNameWithRole().RemoveHtmlTags()} : {(hack ? "ハックモード" : "タスクモード")}", "NiceHacker");
        Utils.NotifyRoles(SpecifySeer: Player);
    }

    private void SetRoleForClient(PlayerControl target, RoleTypes rt, int clientId)
    {
        if (Player == PlayerControl.LocalPlayer)
        {
            if (target == PlayerControl.LocalPlayer) RoleManager.Instance.SetRole(PlayerControl.LocalPlayer, rt);
            return;
        }
        target.RpcSetRoleDesync(rt, clientId);
    }

    private readonly RoleView.KillerMask killerMask = new();

    public override void ApplyGameOptions(IGameOptions opt)
    {
        opt.SetVision(false);
        AURoleOptions.ShapeshifterCooldown = 1f;
        AURoleOptions.ShapeshifterDuration = 1f;
    }

    public override bool OnCheckShapeshift(PlayerControl target, ref bool shouldAnimate)
    {
        shouldAnimate = false;
        return false;
    }

    public override bool NeedsSeenNames => true;

    public override void OnFixedUpdate(PlayerControl player)
    {
        if (!AmongUsClient.Instance.AmHost || player != Player || !Player.IsAlive()) return;
        if (GameStates.Intro || GameStates.CalledMeeting || !GameStates.IsInTask) return;
        if (Time.time < nextRecordAt) return;
        nextRecordAt = Time.time + RecordInterval;

        var text = BuildAdmin(Player.PlayerId, out var perPlayer);
        history.Enqueue((Time.time, text));
        while (history.Count > 0 && Time.time - history.Peek().time > 31f) history.Dequeue();

        if (!hackMode) return;
        nameAdmin.Clear();
        foreach (var (id, line) in perPlayer) nameAdmin[id] = line;
        if (text != lastText)
        {
            lastText = text;
            Utils.NotifyRoles(SpecifySeer: Player);
        }
    }

    private static string BuildAdmin(byte selfId, out List<(byte, string)> perPlayer)
    {
        perPlayer = new();
        var admins = AdminProvider.CalculateAdmin();
        var builder = new StringBuilder(256);
        var message = new StringBuilder(512);
        var list = Main.AllAlivePlayerControls.Where(x => x.PlayerId != selfId).OrderBy(x => x.PlayerId)
            .Concat(Main.AllPlayerControls.Where(x => !x.IsAlive() && x.PlayerId != selfId).OrderBy(x => x.PlayerId)).ToArray();
        var index = 0;
        foreach (var entry in admins.Values)
        {
            if (entry.TotalPlayers <= 0) continue;
            builder.Append(DestroyableSingleton<TranslationController>.Instance.GetString(entry.Room));
            builder.Append(": ").Append(entry.TotalPlayers);
            if (canSeeDeadBody && entry.NumDeadBodies > 0)
                builder.Append('(').Append(Translator.GetString("Deadbody")).Append('×').Append(entry.NumDeadBodies).Append(')');
            message.Append(builder).Append('\n');
            if (index < list.Length) perPlayer.Add((list[index].PlayerId, builder.ToString()));
            builder.Clear();
            index++;
        }
        return message.ToString();
    }

    public override void OnReportDeadBody(PlayerControl reporter, NetworkedPlayerInfo target)
    {
        nameAdmin.Clear();
        if (!AmongUsClient.Instance.AmHost || !Player.IsAlive() || !hackMode || remaining <= 0) return;
        remaining--;
        var want = Time.time - secondsBefore;
        string text = null;
        foreach (var (time, t) in history)
        {
            if (time > want) break;
            text = t;
        }
        text ??= history.Count > 0 ? history.Peek().text : BuildAdmin(Player.PlayerId, out _);
        if (string.IsNullOrEmpty(text)) text = Translator.GetString("NiceHackerNoOne");
        var title = Utils.ColorString(RoleInfo.RoleColor, string.Format(Translator.GetString("NiceHackerAdminTitle"), secondsBefore));
        var playerId = Player.PlayerId;
        _ = new LateTask(() =>
        {
            if (!GameStates.IsInGame) return;
            Utils.SendMessage(text, playerId, title);
        }, 4f, "NiceHacker Admin Message");
    }

    public override void AfterMeetingTasks()
    {
        history.Clear();
        if (hackMode && Player.IsAlive())
        {
            hackMode = false;
            // 暗転対策の身代わりを戻すまでは送らない (先に送ると、客の追放の締めの頭数が崩れて暗転しうる)
            AntiBlackout.RunAfterRevert(() =>
            {
                if (Player.GetRoleClass() == this && !hackMode) SetMode(false);
            });
        }
        else hackMode = false;
    }

    public override RoleTypes? AfterMeetingRole => RoleTypes.Crewmate;

    public override string GetSuffix(PlayerControl seer, PlayerControl seen = null, bool isForMeeting = false)
    {
        seen ??= seer;
        if (seer != Player || !hackMode || isForMeeting) return "";
        if (Player == PlayerControl.LocalPlayer && Minigame.Instance?.TryCast<ShapeshifterMinigame>() == null) return "";
        if (!nameAdmin.TryGetValue(seen.PlayerId, out var admin)) return "";
        return "<color=#C2FF00><size=1.5>" + admin + "</color></size>";
    }

    public override string GetProgressText(bool comms = false)
    {
        var mode = hackMode ? Translator.GetString("NiceHackerHackMode") : Translator.GetString("NiceHackerTaskMode");
        return Utils.ColorString(remaining > 0 ? RoleInfo.RoleColor : Color.gray, $" [{remaining}] {mode}");
    }

    public override string GetAbilityButtonText() => Translator.GetString("NiceHackerAbilityButtonText");
}
