using System;

namespace TownOfHostL;

public static class EnumHelper
{
    public static T[] GetAllValues<T>() where T : Enum => Enum.GetValues(typeof(T)) as T[];
    public static string[] GetAllNames<T>() where T : Enum => Enum.GetNames(typeof(T));
}
