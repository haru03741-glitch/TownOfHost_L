// Based on https://github.com/haru03741-glitch/More-Roles-Plus src/Options/Opt.cs (GPL-3.0)
using System;
using System.Collections.Generic;
using System.Globalization;
using TownOfHostL.Core.Modes;
using TownOfHostL.Roles.Core;
using UnityEngine;

namespace TownOfHostL.SettingsUI;

public class MenuOpt
{
    private static readonly Dictionary<OptionItem, MenuOpt> Cache = new();

    public static MenuOpt Of(OptionItem item)
    {
        if (!Cache.TryGetValue(item, out var opt)) Cache[item] = opt = new MenuOpt(item);
        return opt;
    }

    public readonly OptionItem Item;

    protected MenuOpt(OptionItem item) { Item = item; }

    public virtual string Key => Item.Key;
    public virtual string Label => Utils.ColorString(Readable(NameColor), Item.GetName(disableColor: true));
    public virtual string PlainLabel => Item.GetName(disableColor: true).RemoveHtmlTags();
    public virtual int Index => Item.CurrentValue;
    public virtual int DefaultIndex => Item.DefaultValue;

    public virtual int Count => Item switch
    {
        BooleanOptionItem => 2,
        IntegerOptionItem i => i.Rule.MaxIndex + 1,
        FloatOptionItem f => f.Rule.MaxIndex + 1,
        StringOptionItem s => s.Selections.Length,
        PresetOptionItem => OptionItem.NumPresets,
        _ => 1,
    };

    public CommandPick Commands => Item?.Commands;

    public virtual bool IsToggle => Item is BooleanOptionItem
        || Commands == null && Item is StringOptionItem { Selections: { Length: 2 } sel } && sel[0] == BooleanOptionItem.TEXT_false && sel[1] == BooleanOptionItem.TEXT_true;
    public virtual bool IsText => Item is TextOptionItem;
    public virtual bool Fixed => Item.IsFixValue || OptionItem.HasRemoteValues && Modules.SettingCommand.HostOnly(Item.Key);
    public virtual int Stride => Item?.Stride ?? 1;
    private int Lowest => Item is IntegerOptionItem { Rule: LimitedCountRule r } ? r.Lowest : 0;

    public virtual string Display() => Commands?.Summary ?? Item.GetString();

    public virtual Color NameColor => Item.NameColor;

    private const float MinLuminance = 0.39f;

    public static Color Readable(Color c)
    {
        for (int i = 0; i < 10 && Luminance(c) < MinLuminance; i++)
            c = Color.Lerp(c, Color.white, 0.15f);
        return c;
    }

    private static float Luminance(Color c)
    {
        static float Lin(float v) => v <= 0.04045f ? v / 12.92f : Mathf.Pow((v + 0.055f) / 1.055f, 2.4f);
        return 0.2126f * Lin(c.r) + 0.7152f * Lin(c.g) + 0.0722f * Lin(c.b);
    }

    public virtual bool Shown => IsEnabled(Item);

    public static bool IsEnabled(OptionItem option)
    {
        if (!option.IsShown()) return false;
        if (option.Parent == null) return true;
        return IsEnabled(option.Parent) && (IsRoleRoot(option.Parent) || option.Parent.GetBool());
    }

    private static readonly System.Collections.Generic.HashSet<OptionItem> RoleRoots = new();
    private static int _roleRootCount = -1;
    private static object _roleRootsOf;

    private static bool IsRoleRoot(OptionItem option)
    {
        var all = Options.CustomRoleSpawnChances;
        if (all.Count != _roleRootCount || !ReferenceEquals(all, _roleRootsOf))
        {
            RoleRoots.Clear();
            foreach (var o in all.Values) RoleRoots.Add(o);
            _roleRootCount = all.Count;
            _roleRootsOf = all;
        }
        return RoleRoots.Contains(option);
    }

    public virtual int Depth
    {
        get
        {
            int d = 0;
            for (var p = Item.Parent; p != null && d < 4; p = p.Parent) d++;
            return d;
        }
    }

    public virtual bool HasDefault => !IsText && Commands == null && Item is not PresetOptionItem && Item != Options.GameMode;
    public bool Changed => Commands?.Changed ?? (HasDefault && Index != DefaultIndex);

    public virtual void Sync() { }

    protected virtual void Write(int index) => Item.SetValue(index);

    public bool Step(int delta, bool clamp = false, bool fine = false)
    {
        if (Fixed || IsText || Commands != null) return false;
        Sync();
        int top = Count - 1, low = Lowest, before = Index, next = before, stride = fine ? 1 : Stride;
        for (int i = Math.Abs(delta); i > 0; i--)
        {
            next = delta > 0 ? (next / stride + 1) * stride : ((next + stride - 1) / stride - 1) * stride;
            if (next > top) next = before < top || clamp ? top : low;
            else if (next < low) next = before > low || clamp ? low : top;
            else continue;
            break;
        }
        if (next == before) return false;
        Write(next);
        return true;
    }

    public bool Restore(int index)
    {
        Sync();
        if (Fixed || IsText || index < 0 || index >= Count || index == Index) return false;
        Write(index);
        return true;
    }

    public bool ResetToDefault() => HasDefault && Restore(DefaultIndex);

    public virtual double? ValueAt(int index) => Item switch
    {
        IntegerOptionItem i => i.Rule.GetValueByIndex(index),
        FloatOptionItem f => Math.Round((double)f.Rule.GetValueByIndex(index), 4),
        _ => null,
    };

    public bool Numeric => ValueAt(0) != null;

    public int IndexForInput(string input)
    {
        if (!Numeric || !NumberInput.TryParse(input, out double v)) return -1;
        if (Item is IntegerOptionItem i1) return i1.Rule.GetNearestIndex((int)Math.Round(Math.Clamp(v, -99999, 99999), MidpointRounding.AwayFromZero));
        if (Item is FloatOptionItem f1) return f1.Rule.GetNearestIndex((float)Math.Clamp(v, -99999, 99999));
        int n = Count;
        double lo = ValueAt(0).Value, hi = ValueAt(n - 1).Value;
        if (n <= 1 || hi == lo) return 0;
        double i = (v - lo) / (hi - lo) * (n - 1);
        return Math.Clamp((int)Math.Round(i, MidpointRounding.AwayFromZero), 0, n - 1);
    }

    public string InputText()
    {
        Sync();
        var v = ValueAt(Index);
        return v == null ? "" : v.Value.ToString("0.###", CultureInfo.InvariantCulture);
    }

    public virtual bool HasDetail => !IsText && Item is not PresetOptionItem;

    public virtual string Description
        => Translator.HasString(Item.Name + "InfoLong") ? Translator.GetString(Item.Name + "InfoLong", Item.ReplacementDictionary)
        : Translator.HasString(Item.Name + "Info") ? Translator.GetString(Item.Name + "Info", Item.ReplacementDictionary)
        : null;

    public virtual string DisplayAt(int index)
    {
        try
        {
            return Item switch
            {
                IntegerOptionItem i => i.ApplyFormat(i.Rule.GetValueByIndex(index).ToString()),
                FloatOptionItem f => f.ApplyFormat(f.Rule.GetValueByIndex(index).ToString()),
                StringOptionItem s => Translator.GetString(s.Selections[s.Rule.GetValueByIndex(index)]),
                BooleanOptionItem => Translator.GetString(index != 0 ? BooleanOptionItem.TEXT_true : BooleanOptionItem.TEXT_false),
                _ => null,
            };
        }
        catch (Exception) { return null; }
    }

    protected virtual string DetailTitle => Item.GetName(colorLighter: true);

    protected virtual string ParentLine()
    {
        var p = Item.Parent;
        if (p == null) return null;
        string name = p.GetName(colorLighter: true);
        if (IsRoleRoot(p)) return string.Format(Translator.GetString("SettingDetail.RoleSetting"), name);
        var po = Of(p);
        return string.Format(Translator.GetString(po.IsToggle ? "SettingDetail.OnlyWhenOn" : "SettingDetail.Under"), name);
    }

    protected virtual int ChildCount => IsToggle && Item.Children != null ? Item.Children.Count : 0;

    public virtual string Detail()
    {
        if (!HasDetail) return null;
        if (Item != null && Enum.TryParse(typeof(CustomRoles), Item.Name, true, out var role) && role != null && Enum.IsDefined(typeof(CustomRoles), role))
            return Utils.GetRoleInfoLongWithColor((CustomRoles)role);
        var sb = new System.Text.StringBuilder();
        sb.Append("<b>").Append(DetailTitle).Append("</b>\n");
        var desc = Description;
        sb.Append(string.IsNullOrEmpty(desc) ? Translator.GetString(IsToggle ? "SettingDetail.PlainToggle" : Numeric ? "SettingDetail.PlainNumber" : "SettingDetail.PlainChoice") : desc);
        var words = PlainWords.Words(DetailTitle, desc);
        if (words.Length > 0) sb.Append("\n<size=85%><#9fc8ff>").Append(Translator.GetString("SettingDetail.Words")).Append("</color>").Append(words).Append("</size>");
        sb.Append("\n<size=85%><#9fc8ff>").Append(Translator.GetString("SettingDetail.Values")).Append("</color>\n");
        Sync();
        string now = Display();
        sb.Append(Translator.GetString("SettingDetail.Now")).Append(": <b>").Append(now).Append("</b>");
        if (HasDefault)
        {
            var def = DisplayAt(DefaultIndex);
            if (def != null) sb.Append("　").Append(Translator.GetString("SettingDetail.Default")).Append(": ").Append(def);
        }
        int n = Count;
        if (!IsToggle && Commands == null && n > 1)
        {
            if (Numeric)
            {
                string lo = DisplayAt(0), hi = DisplayAt(n - 1);
                if (lo != null && hi != null)
                {
                    double step = Math.Abs(ValueAt(1).Value - ValueAt(0).Value);
                    sb.Append('\n').Append(string.Format(Translator.GetString("SettingDetail.Range"), lo, hi, step.ToString("0.###", CultureInfo.InvariantCulture)));
                }
            }
            else if (n <= 12)
            {
                var names = new List<string>();
                for (int i = 0; i < n; i++)
                {
                    var s = DisplayAt(i);
                    if (s == null) { names = null; break; }
                    names.Add(i == Index ? $"<b>{s}</b>" : s);
                }
                if (names != null) sb.Append('\n').Append(Translator.GetString("SettingDetail.Choices")).Append(": ").Append(string.Join(" / ", names));
            }
            else sb.Append('\n').Append(string.Format(Translator.GetString("SettingDetail.ManyChoices"), n));
        }
        var parent = ParentLine();
        if (parent != null) sb.Append('\n').Append(parent);
        int children = ChildCount;
        if (children > 0) sb.Append('\n').Append(string.Format(Translator.GetString("SettingDetail.Children"), children));
        if (!OperatingSystem.IsAndroid()) sb.Append("\n<#8c8c8c>").Append(Translator.GetString("SettingDetail.RightClick")).Append("</color>");
        sb.Append("</size>");
        return sb.ToString();
    }
}

public static class NumberInput
{
    private static readonly System.Text.RegularExpressions.Regex Num = new(@"-?(?:\d+(?:\.\d*)?|\.\d+)");

    public static bool TryParse(string input, out double value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(input)) return false;
        string s = input.Normalize(System.Text.NormalizationForm.FormKC)
            .Replace('ー', '-').Replace('−', '-').Replace('‐', '-').Replace('―', '-').Replace('－', '-')
            .Replace('。', '.').Replace('、', '.').Replace(',', '.').Replace(" ", "");
        var m = Num.Match(s);
        return m.Success && double.TryParse(m.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }
}
