namespace TownOfHostL.Modules;

public static class PlayerIdTag
{
    public static bool On => Options.ShowPlayerIds?.GetBool() == true;

    const string Start = "<#8fd0ff><size=85%>[";
    const string End = "]</size></color> ";
    static readonly System.Text.RegularExpressions.Regex Pattern = new(@"<#8fd0ff><size=85%>\[\d+\]</size></color> ");

    public static string Tag(byte id) => $"{Start}{id}{End}";

    public static string Prefix(byte id) => On ? Tag(id) : "";

    public static string Strip(string name)
        => name != null && name.Contains(Start, System.StringComparison.Ordinal) ? Pattern.Replace(name, "") : name;
}
