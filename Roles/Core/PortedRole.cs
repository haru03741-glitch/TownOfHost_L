using System;
using System.Collections.Generic;
using AmongUs.GameOptions;
using UnityEngine;

using TownOfHostL.Core;
using TownOfHostL.Modules;
using TownOfHostL.Roles.Core.Interfaces;

namespace TownOfHostL.Roles.Core;

/// <summary>
/// TownOfHost-hamo から移した役職の土台。hamo の形のフックを L のフック (<see cref="RoleBase"/>) へつなぐ。
/// 新しい役職は RoleBase から直接作る
/// </summary>
public abstract class PortedRole : RoleBase, IUsePetButton
{
    protected PortedRole(SimpleRoleInfo roleInfo, PlayerControl player, Func<HasTask> hasTasks = null, bool? hasAbility = null)
        : base(roleInfo, player, hasTasks, hasAbility)
    {
        // 名前を差し替える役職がいる時だけ、名前の組み立てで聞く
        if (GetType().GetMethod(nameof(GetTemporaryName)).DeclaringType != typeof(PortedRole)) Holdings.Subscribe(TemporaryNames, GetTemporaryName);
    }

    /// <summary>自分を別の役職だと思い込む (NotAssigned なら思い込まない)</summary>
    public virtual CustomRoles Misidentify() => CustomRoles.NotAssigned;
    public override CustomRoles? DisplayedRole => Misidentify() is var role && role != CustomRoles.NotAssigned ? role : null;

    /// <summary>撃たれる時。false なら撃った人へ返し、null なら何も起こさない</summary>
    public virtual bool? CheckGuess(PlayerControl killer) => true;

    public virtual void OnLeftPlayer(PlayerControl player) { }
    public override void OnPlayerLeft(byte playerId) => OnLeftPlayer(Utils.GetPlayerById(playerId));

    /// <summary>全員の体の色が決まり直した時 (変身の後・イントロの後・会議明け)</summary>
    public virtual void ChangeColor() { }

    /// <summary>名前を一時的に別の字にする。noMarker なら印や下の行も出さない</summary>
    public virtual bool GetTemporaryName(ref string name, ref bool noMarker, bool isForMeeting, PlayerControl seer, PlayerControl seen = null) => false;

    public delegate bool TemporaryNameHook(ref string name, ref bool noMarker, bool isForMeeting, PlayerControl seer, PlayerControl seen);
    private static readonly HashSet<TemporaryNameHook> TemporaryNames = new();
    public static bool AnyTemporaryName => TemporaryNames.Count > 0;
    /// <summary>seer から見た seen の、差し替えた名前 (差し替えない時は null)。alone なら役職名・印・下の行を付けない</summary>
    public static string TemporaryName(PlayerControl seer, PlayerControl seen, bool isForMeeting, string name, out bool alone)
    {
        alone = false;
        foreach (var hook in TemporaryNames)
        {
            try { if (hook(ref name, ref alone, isForMeeting, seer, seen)) return name; }
            catch (Exception ex) { Logger.Exception(ex, "TemporaryName"); }
        }
        return null;
    }

    /// <summary>タスクターンの間、0.25 秒ごとに呼ぶ (ホストだけ)</summary>
    protected virtual void OnTick(float seconds) { }
    private const float TickInterval = 0.25f;
    private static float tickTimer;
    private static int tickDay;
    /// <summary>ホストのフレームごとに 1 回呼ぶ</summary>
    public static void TickAll()
    {
        if (!AmongUsClient.Instance.AmHost || GameStates.IsMeeting) return;
        tickTimer += Time.fixedDeltaTime;
        if (tickTimer < TickInterval) return;
        tickTimer = 0f;
        if (tickDay != MeetingStates.Day)
        {
            tickDay = MeetingStates.Day;
            Madmate.MadMagic.AfterMeeting(tickDay);
        }
        RoleHooks.ForEachRole(static role => { if (role is PortedRole ported) ported.OnTick(TickInterval); }, "PortedRole.OnTick");
    }

    /// <summary>生きている本人が、コマンドでない書き込みをした時 (ホストだけ)</summary>
    protected virtual void OnChat() { }
    public static void NotifyChat(PlayerControl player)
    {
        if (GameStates.IsInGame && player.IsAlive()) (player.GetRoleClass() as PortedRole)?.OnChat();
    }
    /// <summary>会議の間のフレームごと (ホストだけ)</summary>
    protected virtual void OnMeetingUpdate(MeetingHud meeting) { }
    public static void UpdateMeeting(MeetingHud meeting)
        => RoleHooks.ForEachRole(role => (role as PortedRole)?.OnMeetingUpdate(meeting), "OnMeetingUpdate");

    /// <summary>今、キルできる第三陣営として扱うか。null なら役職の印 (NeutralKiller) のまま</summary>
    public virtual bool? KillsAsNeutral => null;

    /// <summary>全員の体の色が決まり直した後に呼び、色を塗り替える役職に塗り直させる</summary>
    public static void RefreshColors()
    {
        if (!AmongUsClient.Instance.AmHost) return;
        RoleHooks.ForEachRole(static role => (role as PortedRole)?.ChangeColor(), "ChangeColor");
    }

    // ===== 役職名の見え方 =====
    /// <summary>この人の役職名の欄を、seer から見た形にする</summary>
    protected virtual void RoleNameAsSeen(PlayerControl seer, ref bool enabled, ref Color roleColor, ref string roleText, ref bool addon) { }
    /// <summary>この人から見た seen の役職名の欄を直す</summary>
    protected virtual void RoleNameAsSeer(PlayerControl seen, ref bool enabled, ref Color roleColor, ref string roleText, ref bool addon) { }
    public override void OverrideDisplayRoleNameAsSeen(PlayerControl seer, bool isMeeting, ref RoleNameView view)
    {
        var (color, text) = Current(Player, ref view);
        bool enabled = view.Enabled, addon = view.ShowAddons;
        var (oldColor, oldText, oldAddon) = (color, text, addon);
        RoleNameAsSeen(seer, ref enabled, ref color, ref text, ref addon);
        Apply(ref view, enabled, color, text, addon, oldColor, oldText, oldAddon);
    }
    public override void OverrideDisplayRoleNameAsSeer(PlayerControl seen, bool isMeeting, ref RoleNameView view)
    {
        var (color, text) = Current(seen, ref view);
        bool enabled = view.Enabled, addon = view.ShowAddons;
        var (oldColor, oldText, oldAddon) = (color, text, addon);
        RoleNameAsSeer(seen, ref enabled, ref color, ref text, ref addon);
        Apply(ref view, enabled, color, text, addon, oldColor, oldText, oldAddon);
    }
    private static (Color, string) Current(PlayerControl player, ref RoleNameView view)
        => view.MainChanged ? (view.MainColor, view.MainText) : (Utils.GetRoleColor(player.GetCustomRole()), Utils.GetRoleName(player.GetCustomRole()));
    private static void Apply(ref RoleNameView view, bool enabled, Color color, string text, bool addon, Color oldColor, string oldText, bool oldAddon)
    {
        view.Enabled = enabled;
        if (color != oldColor || text != oldText || addon != oldAddon) view.SetMainRole(color, text, addon);
    }

    // ===== ペット =====
    private Action petAction;
    /// <summary>ペットをかわいがった時の処理を決める (null で外す)</summary>
    protected void SetPetAction(Action action) => petAction = action;
    bool IUsePetButton.UsesPet => petAction != null;
    void IUsePetButton.OnPet() => petAction?.Invoke();

    public static FloatValueRule OptionBaseCoolTime => new(0f, 180f, 0.5f);
    public static AudioClip GetIntrosound(RoleTypes roleType) => GetIntroSound(roleType);
    protected static string GetString(StringNames name) => Translator.GetString(name);
    protected static string GetString(string str, Dictionary<string, string> replacementDic = null) => Translator.GetString(str, replacementDic);

    /// <summary>次の会議の始めに、この人へ役職の説明をもう一度送る (目覚めて役職の表示が変わった時)</summary>
    protected static void SendRoleInfoNextMeeting(byte playerId) => RoleInfoNextMeeting.Add(playerId);
    private static readonly HashSet<byte> RoleInfoNextMeeting = new();
    [Attributes.GameModuleInitializer]
    public static void ResetNotices()
    {
        RoleInfoNextMeeting.Clear();
        TemporaryNames.Clear();
        tickTimer = 0f;
        tickDay = 0;
    }
    /// <summary>会議の始めに、役職の表示が変わった人へ今の役職の説明を送る</summary>
    public static void SendRoleInfoNotices()
    {
        foreach (var id in RoleInfoNextMeeting)
            if (Utils.GetPlayerById(id) is { } pc && pc.IsAlive())
                Utils.SendMessage(pc.GetRoleInfo(InfoLong: true), id, Utils.GetRoleColorAndName(pc.GetRoleClass()?.DisplayedRole ?? pc.GetCustomRole()));
        RoleInfoNextMeeting.Clear();
    }
}
