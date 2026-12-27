using System;
using AmongUs.GameOptions;

namespace TownOfHostL.Roles.Core;

public enum AddOnGroup
{
    /// <summary>設定のタブに出ない</summary>
    None,
    Impostor,
    Crewmate,
    Neutral,
    Buff,
    Debuff,
    /// <summary>死んだ人に付く役職 (Roles/Ghost)</summary>
    Ghost,
}

/// <summary>
/// 1 つの属性の定義。属性のクラスが static readonly で持ち、AddOnList に並べて登録する。
/// 陣営はクルー固定 (属性は陣営を決めない)。
/// </summary>
public sealed class AddOnInfo
{
    public readonly CustomRoles Role;
    public readonly AddOnGroup Group;
    public readonly string ColorCode;
    public readonly RoleFlags Flags;
    /// <summary>名前の役職表示に付ける印の文字。印を付けない属性は null</summary>
    private readonly string markText;
    private string mark;
    public readonly Action SetupOptions;
    public readonly Action<byte> OnAdd;
    public readonly Action<PlayerControl, IGameOptions> ApplyGameOptions;
    /// <summary>勝ち方。持たない属性は null</summary>
    public readonly AddOnWin Win;
    /// <summary>/r などで引くチャットコマンドの名前。持たない属性は null</summary>
    public readonly string ChatCommand;
    /// <summary>試合の開始で、設定の人数と確率に従って無作為に配る (重ねて付けられる)</summary>
    public readonly bool AssignAtRandom;
    /// <summary>
    /// 役職を預かる印の属性なら、預かっている役職 (それ以外は NotAssigned)。
    /// 役職の説明・名前の色の一時表示ではその役職として出し、イントロの属性の一覧には出さない
    /// </summary>
    public readonly CustomRoles StandsFor;
    /// <summary>持ち主の名前の次の行に付ける文字 (seer, seen, isMeeting)。持ち主が seer の時だけ呼ぶ。持たない属性は null</summary>
    public readonly Func<PlayerControl, PlayerControl, bool, string> GetSuffix;
    /// <summary>役職名の先頭に付ける時の、短い表示の翻訳キー (FirstWriteAddOn 用)。null なら属性の名前をそのまま出す</summary>
    public readonly string PrefixKey;

    public AddOnInfo(
        CustomRoles role,
        AddOnGroup group,
        string colorCode,
        string markText = null,
        Action setupOptions = null,
        Action<byte> onAdd = null,
        Action<PlayerControl, IGameOptions> applyGameOptions = null,
        RoleFlags flags = RoleFlags.None,
        AddOnWin win = null,
        string chatCommand = null,
        bool assignAtRandom = false,
        CustomRoles standsFor = CustomRoles.NotAssigned,
        Func<PlayerControl, PlayerControl, bool, string> getSuffix = null,
        string prefixKey = null)
    {
        Role = role;
        Group = group;
        ColorCode = colorCode;
        this.markText = markText;
        SetupOptions = setupOptions;
        OnAdd = onAdd;
        ApplyGameOptions = applyGameOptions;
        Win = win;
        ChatCommand = chatCommand;
        AssignAtRandom = assignAtRandom;
        StandsFor = standsFor;
        GetSuffix = getSuffix;
        PrefixKey = prefixKey;
        Flags = flags | group switch
        {
            AddOnGroup.Buff => RoleFlags.BuffAddOn,
            AddOnGroup.Debuff => RoleFlags.DebuffAddOn,
            AddOnGroup.Impostor or AddOnGroup.Crewmate or AddOnGroup.Neutral or AddOnGroup.Ghost => RoleFlags.OtherAddOn,
            _ => RoleFlags.None,
        };
    }

    /// <summary>色付きの印。色は役職の表から引くので、初めて使う時に組む</summary>
    public string Mark => markText == null ? null : mark ??= Utils.ColorString(Utils.GetRoleColor(Role), markText);
}
