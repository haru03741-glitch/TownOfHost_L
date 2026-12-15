namespace TownOfHostL.Modules;

/// <summary>
/// 設定「プレイヤーの ID を名前に付ける」。ON の間は、役職に関係なく全員の名前の前に ID (/id・/bt などで使う番号) を出す。
/// ロビーはホストが名前ごと送るので Mod の無い人にも見える (DevTag.Decorate)。試合中・会議は名前の表示 (Utils.NotifyRoles・会議の名前) に付ける
/// </summary>
public static class PlayerIdTag
{
    public static bool On => Options.ShowPlayerIds?.GetBool() == true;

    // ロビーの名前に付ける形。外す時はこの形で探す (DevTag.Strip)
    const string Start = "<#8fd0ff><size=85%>[";
    const string End = "]</size></color> ";
    static readonly System.Text.RegularExpressions.Regex Pattern = new(@"<#8fd0ff><size=85%>\[\d+\]</size></color> ");

    public static string Tag(byte id) => $"{Start}{id}{End}";

    /// <summary>名前の前に付ける ID (設定が OFF なら空)</summary>
    public static string Prefix(byte id) => On ? Tag(id) : "";

    /// <summary>名前から ID を外す</summary>
    public static string Strip(string name)
        => name != null && name.Contains(Start, System.StringComparison.Ordinal) ? Pattern.Replace(name, "") : name;
}
