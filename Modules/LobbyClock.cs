using System;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

public static class LobbyClock
{
    private static string text = "";
    private static int shownMinute = -1;

    public static string Text
    {
        get
        {
            var now = DateTime.Now;
            int minute = now.Hour * 60 + now.Minute;
            if (minute == shownMinute) return text;
            shownMinute = minute;
            var days = GetString("LobbyClock.Weekdays").Split(',');
            string day = days.Length == 7 ? days[(int)now.DayOfWeek] : now.DayOfWeek.ToString()[..3];
            text = $"{now.Month}/{now.Day}({day}) {now:HH:mm}";
            return text;
        }
    }
}
