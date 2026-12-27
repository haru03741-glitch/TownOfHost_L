using System;
using System.Collections.Generic;
using System.Linq;
using Hazel;
using TownOfHostL.Attributes;
using TownOfHostL.Roles.Core;
using TownOfHostL.Roles.Core.Interfaces;
using UnityEngine;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

public static class AbilityTrigger
{
    public enum Kind { Pet, Screen, Shake, Still, Touch, Key, Vent, Task, Kill, Sabotage }

    private const TabGroup Tab = TabGroup.ModMainSettings;
    private const float Gap = 1.5f, KeyGap = 0.5f, Step = 0.1f;
    public const float RuleStill = 5f;

    private static readonly Dictionary<Kind, (OptionItem on, OptionItem team)> options = new();
    private static readonly string[] Teams = { "any", "imp", "mad", "crew", "neu" };
    private static OptionItem optionStill, optionButton, optionNotice;

    public static void SetupCustomOption()
    {
        TextOptionItem.Create("Head.AbilityTrigger", Tab).SetColorcode("#8fd3ff").SetGameMode(CustomGameMode.Standard);
        options.Clear();
        foreach (var k in Enum.GetValues<Kind>())
        {
            var on = BooleanOptionItem.Create("AbilityTrigger" + k, k is Kind.Pet or Kind.Screen, Tab, false).SetColorcode("#8fd3ff").SetGameMode(CustomGameMode.Standard);
            if (k == Kind.Still)
                optionStill = IntegerOptionItem.Create("AbilityTriggerStillTime", new(1, 60, 1), 5, Tab, false).KeepRule().SetValueFormat(OptionFormat.Seconds).SetParent(on).SetGameMode(CustomGameMode.Standard);
            var team = StringOptionItem.Create("AbilityTriggerTeam", Teams.Select(t => "AbilityTrigger.Team." + t).ToArray(), 0, Tab, false).SetParent(on).SetGameMode(CustomGameMode.Standard);
            options[k] = (on, team);
        }
        optionButton = BooleanOptionItem.Create("AbilityTriggerButton", true, Tab, false).SetEnabled(AnyExtra).SetGameMode(CustomGameMode.Standard);
        optionNotice = BooleanOptionItem.Create("AbilityTriggerNotice", true, Tab, false).SetEnabled(AnyExtra).SetGameMode(CustomGameMode.Standard);
    }

    private static bool AnyExtra() => options.Any(o => o.Key is not (Kind.Pet or Kind.Screen) && o.Value.on.GetBool());

    private static bool Allows(Kind k, PlayerControl pc) => options.TryGetValue(k, out var o) && o.on.GetBool() && InTeam(pc, Teams[o.team.GetValue()]);
    private static bool InTeam(PlayerControl pc, string team) => team == "any" || pc.GetCustomRole().GetCustomRoleTypes() == team switch
    {
        "imp" => CustomRoleTypes.Impostor,
        "mad" => CustomRoleTypes.Madmate,
        "neu" => CustomRoleTypes.Neutral,
        _ => CustomRoleTypes.Crewmate,
    };

    public static bool PetWorks(PlayerControl pc)
        => options.Count == 0 || Allows(Kind.Pet, pc) || !options.Keys.Any(k => k != Kind.Pet && Reaches(k, pc) && Allows(k, pc));

    private static bool Reaches(Kind k, PlayerControl pc) => k switch
    {
        Kind.Vent => pc.CanUseImpostorVentButton() || pc.Data?.Role?.CanVent == true,
        Kind.Task => Utils.HasTasks(pc.Data, false),
        Kind.Kill => pc.CanUseKillButton(),
        Kind.Sabotage => pc.CanUseSabotageButton(),
        Kind.Screen => HasPetAbility(pc) && (pc.AmOwner || Net.ModClientSync.IsPeer(pc.GetClientId())),
        Kind.Key => pc.AmOwner || Net.ModClientSync.IsPeer(pc.GetClientId()),
        _ => true,
    };

    private static readonly Dictionary<byte, float> usedAt = new();

    private static bool CanActNow(PlayerControl pc)
    {
        if (!AmongUsClient.Instance.AmHost || !pc || pc.Data == null || !pc.IsAlive() || pc.Data.IsDead || pc.Data.Disconnected) return false;
        if (!GameStates.IsInTask || GameStates.IsMeeting || GameStates.InMeetingWindow || ExileController.Instance || FirstTurnMeeting.BeforeFirstMeeting) return false;
        if (pc.inVent || pc.inMovingPlat || pc.onLadder || pc.walkingToVent) return false;
        var anim = pc.MyPhysics?.Animations;
        return anim == null || !(anim.IsPlayingEnterVentAnimation() || anim.IsPlayingAnyLadderAnimation());
    }

    private static bool HasPetAbility(PlayerControl pc) => pc.GetRoleClass() is IUsePetButton { UsesPet: true };
    private static bool HasButtonAbility(PlayerControl pc)
        => pc.GetRoleClass() is IUsePhantomButton { UseOneclickButton: true } and RoleBase role && role.HasAbility && role.CanUseAbilityButton();

    public static void On(Kind k, PlayerControl pc, PlayerControl other = null, bool rules = true)
    {
        if (!AmongUsClient.Instance.AmHost || !pc) return;
        if (rules && RuleName(k) is { } name && CanActNow(pc)) AddonRules.Fire(name, pc, other);
        if (!Allows(k, pc)) return;
        if (k is Kind.Kill or Kind.Task or Kind.Sabotage)
        {
            int id = game;
            _ = new LateTask(() => { if (id == game && GameStates.IsInGame && !GameStates.IsEnded) Use(pc, k.ToString(), Gap, optionButton.GetBool()); }, 0.4f, "AbilityTrigger.After");
        }
        else Use(pc, k.ToString(), k is Kind.Key or Kind.Screen ? KeyGap : Gap, optionButton.GetBool());
    }
    private static string RuleName(Kind k) => k switch { Kind.Shake => "shake", Kind.Still => "still", Kind.Touch => "touch", Kind.Key => "key", Kind.Vent => "exitvent", _ => null };

    public static bool Use(PlayerControl pc, string why, float gap = Gap, bool button = true)
    {
        if (!CanActNow(pc)) return false;
        bool pet = HasPetAbility(pc);
        if (!pet && !(button && HasButtonAbility(pc))) return false;
        float now = Time.realtimeSinceStartup;
        if (usedAt.TryGetValue(pc.PlayerId, out var at) && now - at < gap) return false;
        if (pet)
        {
            usedAt[pc.PlayerId] = now;
            Logger.Info($"{pc.PlayerId}: {why} で能力を使った", "AbilityTrigger");
            PetAbility.Activate(pc);
            return true;
        }
        var pb = (IUsePhantomButton)pc.GetRoleClass();
        bool cooling = pc.AmOwner ? HudManager.InstanceExists && HudManager.Instance.AbilityButton.isCoolingDown : AbilityCooldownClock.Remaining(pc.PlayerId) > 0f;
        if (cooling) return false;
        usedAt[pc.PlayerId] = now;
        Logger.Info($"{pc.PlayerId}: {why} で能力ボタンを押した事にした", "AbilityTrigger");
        try
        {
            if (Roles.Impostor.Thief.StolenAbility.TryConsume(pc, "能力ボタン")) pc.RpcResetAbilityCooldown();
            else if (pc.AmOwner) PhantomButton.HandlePhantomClick(pc, pb);
            else PhantomButton.CheckVanish(pc, pb);
        }
        catch (Exception e) { Logger.Exception(e, "AbilityTrigger"); }
        return true;
    }

    private sealed class Track
    {
        public Vector2 Anchor;
        public float Since, Turn, TouchSince = -1f;
        public int Dir;
        public bool Armed, StillUsed, StillRuled, TouchArmed = true;
        public readonly List<float> Turns = new();
    }

    private static readonly Dictionary<byte, Track> tracks = new();
    private static readonly List<(PlayerControl pc, Vector2 pos)> seen = new();
    private static int game;

    [GameModuleInitializer]
    public static void Init()
    {
        game++;
        tracks.Clear();
        usedAt.Clear();
        noticeUntil = 0f;
    }

    private static bool wantShake, wantStill, wantTouch;

    public static void OnGameStart()
    {
        if (!AmongUsClient.Instance.AmHost || Options.CurrentGameMode != CustomGameMode.Standard) return;
        wantShake = options[Kind.Shake].on.GetBool() || AddonRules.Uses("shake");
        wantStill = options[Kind.Still].on.GetBool() || AddonRules.Uses("still");
        wantTouch = options[Kind.Touch].on.GetBool() || AddonRules.Uses("touch");
        if (wantShake || wantStill || wantTouch) Arm(game);
        StartNotice();
    }

    private static void Arm(int id) => _ = new LateTask(() =>
    {
        if (id != game || !GameStates.IsInGame || GameStates.IsEnded) return;
        try { Look(); }
        catch (Exception e) { Logger.Exception(e, "AbilityTrigger"); }
        Arm(id);
    }, Step, "");

    private static void Look()
    {
        if (!GameStates.IsInTask || GameStates.IsMeeting || GameStates.InMeetingWindow) { if (tracks.Count > 0) tracks.Clear(); return; }
        float now = Time.time;
        seen.Clear();
        foreach (var pc in Main.AllAlivePlayerControls)
        {
            if (pc.inVent || pc.inMovingPlat || pc.onLadder || pc.walkingToVent) { tracks.Remove(pc.PlayerId); continue; }
            seen.Add((pc, pc.GetTruePosition()));
        }
        foreach (var (pc, pos) in seen)
        {
            if (!tracks.TryGetValue(pc.PlayerId, out var t))
            {
                tracks[pc.PlayerId] = new Track { Anchor = pos, Since = now, Turn = pos.x };
                continue;
            }
            float moved = (pos - t.Anchor).sqrMagnitude;
            if (moved > 0.0025f)
            {
                t.Anchor = pos;
                t.Since = now;
                t.Armed = moved < 2.25f;
                t.StillUsed = t.StillRuled = false;
            }
            else if (wantStill && t.Armed) Still(pc, t, now);
            if (wantShake) Shake(pc, t, pos.x, now);
        }
        if (wantTouch) foreach (var (pc, pos) in seen) if (tracks.TryGetValue(pc.PlayerId, out var t)) Touch(pc, t, pos, now);
    }

    private static void Still(PlayerControl pc, Track t, float now)
    {
        if (!t.StillRuled && now - t.Since >= RuleStill)
        {
            t.StillRuled = true;
            if (CanActNow(pc)) AddonRules.Fire("still", pc);
        }
        if (t.StillUsed || now - t.Since < optionStill.GetInt()) return;
        t.StillUsed = true;
        On(Kind.Still, pc, rules: false);
    }

    private static void Shake(PlayerControl pc, Track t, float x, float now)
    {
        const float leg = 0.22f, window = 2.2f;
        const int turns = 4;
        if (t.Dir == 0)
        {
            if (Mathf.Abs(x - t.Turn) >= leg) { t.Dir = x > t.Turn ? 1 : -1; t.Turn = x; }
            return;
        }
        if ((x - t.Turn) * t.Dir >= 0f) { t.Turn = x; return; }
        if (Mathf.Abs(x - t.Turn) < leg) return;
        t.Dir = -t.Dir;
        t.Turn = x;
        t.Turns.Add(now);
        t.Turns.RemoveAll(s => now - s > window);
        if (t.Turns.Count < turns) return;
        t.Turns.Clear();
        t.Dir = 0;
        On(Kind.Shake, pc);
    }

    private static void Touch(PlayerControl pc, Track t, Vector2 pos, float now)
    {
        const float near = 0.45f, far = 0.9f;
        PlayerControl hit = null;
        float best = far * far;
        foreach (var (other, at) in seen)
        {
            if (other == pc) continue;
            float d = (at - pos).sqrMagnitude;
            if (d < best) { best = d; hit = other; }
        }
        if (hit == null) { t.TouchArmed = true; t.TouchSince = -1f; return; }
        if (!t.TouchArmed) return;
        if (best > near * near) { t.TouchSince = -1f; return; }
        if (t.TouchSince < 0f) { t.TouchSince = now; return; }
        if (now - t.TouchSince < 1f) return;
        t.TouchArmed = false;
        if (!t.Armed || now - t.Since > 2f) return;
        On(Kind.Touch, pc, hit);
    }

    private static float keyAt;

    public static void CheckKey()
    {
        if (ModHotkeys.UseAbility.Down()) Press(Kind.Key);
    }

    public static bool ShowsButton(PlayerControl pc)
        => options.Count > 0 && Options.CurrentGameMode == CustomGameMode.Standard && HasPetAbility(pc) && Allows(Kind.Screen, pc);

    public static bool Playing => GameStates.InMatch && !MeetingHud.Instance && !ExileController.Instance && !IntroCutscene.Instance;

    public static void Press(Kind k)
    {
        var me = PlayerControl.LocalPlayer;
        if (!me || me.Data == null || me.Data.IsDead || !Playing || !me.CanMove) return;
        if (HudManager.InstanceExists && HudManager.Instance.Chat && HudManager.Instance.Chat.IsOpenOrOpening) return;
        if (Time.realtimeSinceStartup - keyAt < KeyGap) return;
        keyAt = Time.realtimeSinceStartup;
        var client = AmongUsClient.Instance;
        if (client.AmHost) { On(k, me); return; }
        if (!Net.ModClientSync.IsLinked) return;
        var w = client.StartRpcImmediately(me.NetId, (byte)CustomRPC.AbilityKey, SendOption.Reliable, client.HostId);
        w.Write(k == Kind.Screen);
        client.FinishRpcImmediately(w);
    }

    private static readonly Dictionary<byte, float> keyFrom = new();
    public static void Receive(PlayerControl pc, MessageReader r)
    {
        bool screen = r.BytesRemaining > 0 && r.ReadBoolean();
        if (!AmongUsClient.Instance.AmHost || !pc) return;
        float now = Time.realtimeSinceStartup;
        if (keyFrom.TryGetValue(pc.PlayerId, out var at) && now - at < KeyGap * 0.8f && now >= at) return;
        keyFrom[pc.PlayerId] = now;
        On(screen ? Kind.Screen : Kind.Key, pc);
    }

    private const float NoticeSeconds = 10f;
    private static float noticeUntil;

    private static string Name(Kind k) => k == Kind.Still ? string.Format(GetString("AbilityTrigger.How.Still"), optionStill.GetInt())
        : k == Kind.Key ? string.Format(GetString("AbilityTrigger.How.Key"), ModHotkeys.UseAbility.Label()) : GetString("AbilityTrigger.How." + k);

    public static string HowTo(PlayerControl pc)
    {
        if (options.Count == 0 || !AnyExtra() || !pc || !HasPetAbility(pc) && !(optionButton.GetBool() && HasButtonAbility(pc))) return "";
        var list = options.Keys.Where(k => k != Kind.Pet && Reaches(k, pc) && Allows(k, pc)).Select(Name).ToList();
        if (HasPetAbility(pc)) { if (PetWorks(pc)) list.Insert(0, Name(Kind.Pet)); }
        else list.Insert(0, GetString("AbilityTrigger.How.Button"));
        return string.Format(GetString("AbilityTrigger.How"), string.Join(GetString("AbilityTrigger.Or"), list));
    }

    public static string ListText()
    {
        if (options.Count == 0 || !AnyExtra() || Options.CurrentGameMode != CustomGameMode.Standard) return "";
        var list = options.Where(o => o.Value.on.GetBool()).Select(o => o.Value.team.GetValue() == 0 ? Name(o.Key) : $"{Name(o.Key)} ({GetString("AbilityTrigger.Team." + Teams[o.Value.team.GetValue()])})");
        return "・" + string.Format(GetString("AbilityTrigger.How"), string.Join(GetString("AbilityTrigger.Or"), list));
    }

    private static void StartNotice()
    {
        if (!AnyExtra() || !optionNotice.GetBool()) return;
        int id = game;
        CustomRoleManager.LowerOthers.Add(NoticeText);
        noticeUntil = Time.time + NoticeSeconds;
        Utils.NotifyRoles();
        _ = new LateTask(() =>
        {
            if (id == game && GameStates.IsInGame && !GameStates.IsEnded) Utils.NotifyRoles();
        }, NoticeSeconds + 0.2f, "AbilityTrigger.Notice");
    }

    private static string NoticeText(PlayerControl seer, PlayerControl seen, bool isForMeeting, bool isForHud)
    {
        if (isForMeeting || Time.time >= noticeUntil || !seer || seen && seen != seer) return "";
        var how = HowTo(seer);
        return how.Length == 0 ? "" : $"<size=80%><color=#bfe6ff>{how}</color></size>";
    }
}
