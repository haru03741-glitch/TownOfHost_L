using System;
using System.Collections.Generic;
using System.Linq;
using TownOfHostL.Roles.Core;
using static TownOfHostL.Translator;

namespace TownOfHostL.Modules;

/// <summary>
/// システムメッセージの見た目。L の形は本体が持ち (Now == null)、ほかの MOD の形は画面パックがこのクラスを継いで持つ (この端末の設定)。
/// 見出しの色・役職の説明・役職の一覧・試合結果はホストの設定で全員に届く。吹き出しの字 (白い字に黒いふち) は、見る人の設定で決まる
/// </summary>
internal abstract class MessageStyle
{
    public abstract string Pack { get; }
    public abstract string Short { get; }
    protected abstract string TitleColor { get; }

    /// <summary>区分の見出し</summary>
    public abstract string Header(TabGroup tab);
    /// <summary>役職名 (役職の色)</summary>
    public abstract string RoleName(CustomRoles role);
    /// <summary>役職の一覧の中身</summary>
    public abstract string RoleRows(IEnumerable<CustomRoles> roles);
    /// <summary>役職の説明</summary>
    public abstract void SendRoleCard(CustomRoles role, string name, string intro, string infoLong, string settings, byte to, string title);
    /// <summary>試合結果</summary>
    public abstract void SendLastResult(byte to);

    private static MessageStyle[] all;
    private static int allOf;

    /// <summary>ON の画面パックの物</summary>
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

    /// <summary>今の見た目。null = L</summary>
    public static MessageStyle Now => Main.MessageStyle?.Value is { Length: > 0 } id ? Choices.FirstOrDefault(s => s.Pack == id) : null;

    /// <summary>何も指定が無い時の見出し 【===== システムメッセージ =====】</summary>
    public static string DefaultTitle => $"<color={Now?.TitleColor ?? "#aaaaff"}>{GetString("DefaultSystemMessageTitle")}</color>";

    // 全体のタスク。結果の画面の後は部屋の人が替わるので、試合が終わった時の数を覚えておく
    public static (int done, int all) LastTasks { get; private set; }
    public static void KeepTasks()
    {
        try { LastTasks = Utils.GetTasksState(); } catch (Exception e) { Logger.Warn(e.Message, "MessageStyle"); }
    }
}
