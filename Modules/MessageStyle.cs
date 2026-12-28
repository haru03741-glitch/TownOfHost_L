using System;
using System.Collections.Generic;
using System.Linq;
using TownOfHostL.Roles.Core;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

internal abstract class MessageStyle
{
    public abstract string Pack { get; }
    public abstract string Short { get; }
    protected abstract string TitleColor { get; }

    public abstract string Header(TabGroup tab);
    public abstract string RoleName(CustomRoles role);
    public abstract string RoleRows(IEnumerable<CustomRoles> roles);
    public abstract void SendRoleCard(CustomRoles role, string name, string intro, string infoLong, string settings, byte to, string title);
    public abstract void SendLastResult(byte to);

    private static MessageStyle[] all;
    private static int allOf;

    public static IEnumerable<MessageStyle> Choices
    {
        get
        {
            var types = Packs.AllTypes;
            if (all == null || allOf != types.Length)
            {
                allOf = types.Length;
                all = types.Where(t => !t.IsAbstract && t.IsSubclassOf(typeof(MessageStyle))).Select(t => (MessageStyle)Activator.CreateInstance(t)).ToArray();
            }
            return all.Where(s => Packs.UiOn(s.Pack));
        }
    }

    public static MessageStyle Now => Main.SettingsStyle?.Value is { Length: > 0 } id ? Choices.FirstOrDefault(s => s.Pack == id) : null;

    public static string DefaultTitle => Looks.Now(LookKind.Message) is var look && Looks.TitleChanged(look) ? Looks.TitleOf(look, Now?.TitleColor) : $"<color={Now?.TitleColor ?? "#aaaaff"}>{GetString("DefaultSystemMessageTitle")}</color>";

    public static (int done, int all) LastTasks { get; private set; }
    public static void KeepTasks()
    {
        try { LastTasks = Utils.GetTasksState(); } catch (Exception e) { Logger.Warn(e.Message, "MessageStyle"); }
    }
}
