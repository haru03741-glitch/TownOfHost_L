// Based on https://github.com/haru03741-glitch/More-Roles-Plus src/Options/Opt.cs (GPL-3.0)
using System;
using System.Collections.Generic;
using System.Globalization;
using TownOfHostL.Core.Modes;
using TownOfHostL.Roles.Core;
using UnityEngine;

namespace TownOfHostL.SettingsUI;

// 設定画面の行から見た設定項目 1 つ。値も保存も持ち主 (OptionItem・本編の設定) が持ち、ここは読み書きの窓口だけ。
// 値は「何番目の目盛りか」(Index) で扱う。OptionItem の窓口が本体で、本編のゲーム設定の窓口は VanillaMenuOpt。
public class MenuOpt
{
    private static readonly Dictionary<OptionItem, MenuOpt> Cache = new();

    public static MenuOpt Of(OptionItem item)
    {
        if (!Cache.TryGetValue(item, out var opt)) Cache[item] = opt = new MenuOpt(item);
        return opt;
    }

    // 本編の設定の窓口では null
    public readonly OptionItem Item;

    protected MenuOpt(OptionItem item) { Item = item; }

    public virtual string Key => Item.Key;
    // 名前 (役職名などは色付き)。暗い色は地の上で読める明るさまで上げる
    public virtual string Label => Utils.ColorString(Readable(NameColor), Item.GetName(disableColor: true));
    public virtual string PlainLabel => Item.GetName(disableColor: true).RemoveHtmlTags();
    public virtual int Index => Item.CurrentValue;
    public virtual int DefaultIndex => Item.DefaultValue;

    public virtual int Count => Item switch
    {
        BooleanOptionItem => 2,
        IntegerOptionItem i => (i.Rule.MaxValue - i.Rule.MinValue) / i.Rule.Step + 1,
        FloatOptionItem f => (int)((f.Rule.MaxValue - f.Rule.MinValue) / f.Rule.Step) + 1,
        StringOptionItem s => s.Selections.Length,
        PresetOptionItem => OptionItem.NumPresets,
        _ => 1,
    };

    // ON/OFF の項目。TOHL は「ColoredOff / ColoredOn」の 2 択の文字の選択肢も ON/OFF として使う
    public virtual bool IsToggle => Item is BooleanOptionItem
        || Item is StringOptionItem { Selections: { Length: 2 } sel } && sel[0] == BooleanOptionItem.TEXT_false && sel[1] == BooleanOptionItem.TEXT_true;
    // 見出しだけの項目 (値を持たない)
    public virtual bool IsText => Item is TextOptionItem;
    // 値を変えられない項目 (表示だけ)
    public virtual bool Fixed => Item.IsFixValue;
    // ON/OFF と文字の選択肢は回る。数は端で止まる (押しすぎて反対の端へ飛ばないように)
    public virtual bool WrapsAround => Item is BooleanOptionItem or StringOptionItem or PresetOptionItem;

    public virtual string Display() => Item.GetString();

    // 名前の色 (見出しの帯の色にも使う)
    public virtual Color NameColor => Item.NameColor;

    // 行の地 (いちばん明るい縞) の上で、字とのコントラスト比が 4.5 以上になるまで白へ寄せる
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

    private static bool IsRoleRoot(OptionItem option)
    {
        var all = Options.CustomRoleSpawnChances;
        if (all.Count != _roleRootCount)
        {
            RoleRoots.Clear();
            foreach (var o in all.Values) RoleRoots.Add(o);
            _roleRootCount = all.Count;
        }
        return RoleRoots.Contains(option);
    }

    // 親の深さ (行の字下げ)
    public virtual int Depth
    {
        get
        {
            int d = 0;
            for (var p = Item.Parent; p != null && d < 4; p = p.Parent) d++;
            return d;
        }
    }

    // 既定へ戻せるか。プリセットとゲームモードは「戻す」で切り替わってしまうので持たない
    public virtual bool HasDefault => !IsText && Item is not PresetOptionItem && Item != Options.GameMode;
    public bool Changed => HasDefault && Index != DefaultIndex;

    // 外 (本編の設定) に値がある項目が、番号を読み直す。Index を画面に出す前に呼ぶ
    public virtual void Sync() { }

    // 番号を書く
    protected virtual void Write(int index) => Item.SetValue(index);

    // ± を押した。clamp = 端で止める (Shift の 5 倍幅は回らない)。変わったら true
    public bool Step(int delta, bool clamp = false)
    {
        if (Fixed || IsText) return false;
        Sync();
        int n = Count, before = Index;
        int next = WrapsAround && !clamp ? ((before + delta) % n + n) % n : Math.Clamp(before + delta, 0, n - 1);
        if (next == before) return false;
        Write(next);
        return true;
    }

    // 番号を書く (既定へ戻す・取り消し)。変わったら true
    public bool Restore(int index)
    {
        Sync();
        if (Fixed || IsText || index < 0 || index >= Count || index == Index) return false;
        Write(index);
        return true;
    }

    public bool ResetToDefault() => HasDefault && Restore(DefaultIndex);

    // 数の項目の、番号 index の値 (数でない項目は null)
    public virtual double? ValueAt(int index) => Item switch
    {
        IntegerOptionItem i => i.Rule.GetValueByIndex(index),
        FloatOptionItem f => Math.Round((double)f.Rule.GetValueByIndex(index), 4),
        _ => null,
    };

    public bool Numeric => ValueAt(0) != null;

    // 打ち込んだ字 (全角・単位付きでもよい) を、範囲の中のいちばん近い番号に。数が読めなければ -1
    public int IndexForInput(string input)
    {
        if (!Numeric || !NumberInput.TryParse(input, out double v)) return -1;
        // いちばん上が ∞ (9999) の目盛りは等間隔ではないので、目盛りの側に探させる
        if (Item is IntegerOptionItem i1) return i1.Rule.GetNearestIndex((int)Math.Round(Math.Clamp(v, -99999, 99999), MidpointRounding.AwayFromZero));
        if (Item is FloatOptionItem f1) return f1.Rule.GetNearestIndex((float)Math.Clamp(v, -99999, 99999));
        int n = Count;
        double lo = ValueAt(0).Value, hi = ValueAt(n - 1).Value;
        if (n <= 1 || hi == lo) return 0;
        double i = (v - lo) / (hi - lo) * (n - 1);
        return Math.Clamp((int)Math.Round(i, MidpointRounding.AwayFromZero), 0, n - 1);
    }

    // 打ち込む欄に最初に出す字 (今の値の数だけ)
    public string InputText()
    {
        Sync();
        var v = ValueAt(Index);
        return v == null ? "" : v.Value.ToString("0.###", CultureInfo.InvariantCulture);
    }

    // ---- 項目の説明 (名前の右の「?」) ----

    // 説明を出す項目か。見出しと値の無い項目を除いて全部 (説明文が無くても、値の範囲・初期値・効く条件は出せる)
    public virtual bool HasDetail => !IsText && Item is not PresetOptionItem;

    // 説明文 (<名前>InfoLong の翻訳、無ければ短い <名前>Info。どちらも無ければ null)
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

    // 名前 (説明の見出し)
    protected virtual string DetailTitle => Item.GetName(colorLighter: true);

    // この項目が効く条件 (親の項目)。親が無ければ null
    protected virtual string ParentLine()
    {
        var p = Item.Parent;
        if (p == null) return null;
        string name = p.GetName(colorLighter: true);
        if (IsRoleRoot(p)) return string.Format(Translator.GetString("SettingDetail.RoleSetting"), name);
        var po = Of(p);
        return string.Format(Translator.GetString(po.IsToggle ? "SettingDetail.OnlyWhenOn" : "SettingDetail.Under"), name);
    }

    // ON にすると出る子の数 (ON/OFF の項目だけ)
    protected virtual int ChildCount => IsToggle && Item.Children != null ? Item.Children.Count : 0;

    // 説明の字。出す時にだけ組む。
    //   役職の出現率の項目: 役職の説明
    //   ほか: 名前・説明文 (無ければその旨)・今の値と初期値・範囲か選択肢・効く条件・ON にすると出る設定の数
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
        if (!IsToggle && n > 1)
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

// 打ち込んだ数を読む。全角の数字・小数点・負の印、後ろの単位 (秒・%・x など) を許す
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
