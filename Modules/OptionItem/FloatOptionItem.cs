using System;
using TownOfHostL.Roles.Core;

namespace TownOfHostL
{
    public class FloatOptionItem : OptionItem
    {
        // 必須情報
        public FloatValueRule Rule;
        /// <summary>秒の目盛り (0.5 秒刻み・∞) に替える前の目盛り。前の版の保存を読む時に、値を今の目盛りへ読み替える</summary>
        public FloatValueRule LegacyRule;

        /// <summary>数の設定 (秒・回数・個数・票・ターン・日) を 0〜560・0.5 刻み・∞ の目盛りにできるか (負の値・0.5 より細かい刻み・560 より大きい範囲の物はそのまま)</summary>
        internal bool CanRetime => ValueFormat is OptionFormat.Seconds or OptionFormat.Times or OptionFormat.Pieces or OptionFormat.Votes or OptionFormat.Turns or OptionFormat.day
            && LegacyRule == null && Rule is not SecondsValueRule
            && Rule.MinValue >= 0f && Rule.Step >= NewRule.Step && Rule.MaxValue <= SecondsValueRule.Top;

        // 秒は 0.5 刻み・ほかの単位 (回数・個数など) は 1 刻み
        SecondsValueRule NewRule => ValueFormat == OptionFormat.Seconds ? SecondsValueRule.Instance : SecondsValueRule.Whole;

        internal void Retime()
        {
            LegacyRule = Rule;
            Rule = NewRule;
        }

        public override int FromLegacy(int raw)
            => LegacyRule == null ? raw : Rule.GetNearestIndex(LegacyRule.GetValueByIndex(raw));

        // コンストラクタ
        public FloatOptionItem(string name, float defaultValue, TabGroup tab, bool isSingleValue, FloatValueRule rule)
        : base(name, rule.GetNearestIndex(defaultValue), tab, isSingleValue)
        {
            Rule = rule;
        }
        public static FloatOptionItem Create(
            string name, FloatValueRule rule, float defaultValue, TabGroup tab, bool isSingleValue
        )
        {
            return new FloatOptionItem(
                name, defaultValue, tab, isSingleValue, rule
            );
        }
        public static FloatOptionItem Create(
            Enum name, FloatValueRule rule, float defaultValue, TabGroup tab, bool isSingleValue
        )
        {
            return new FloatOptionItem(
                name.ToString(), defaultValue, tab, isSingleValue, rule
            );
        }
        public static FloatOptionItem Create(
            SimpleRoleInfo roleInfo, Enum name, FloatValueRule rule, float defaultValue, bool isSingleValue, OptionItem parent = null
        )
        {
            var opt = new FloatOptionItem(
                name.ToString(), defaultValue, roleInfo.Tab, isSingleValue, rule
            );
            opt.SetParent(parent ?? roleInfo.RoleOption);
            return opt;
        }
        public static FloatOptionItem Create(
            SimpleRoleInfo roleInfo, string name, FloatValueRule rule, float defaultValue, bool isSingleValue, OptionItem parent = null
        )
        {
            var opt = new FloatOptionItem(
                name, defaultValue, roleInfo.Tab, isSingleValue, rule
            );
            opt.SetParent(parent ?? roleInfo.RoleOption);
            return opt;
        }

        // Getter
        public override int GetInt() => (int)Rule.GetValueByIndex(CurrentValue);
        public override float GetFloat() => Rule.GetValueByIndex(CurrentValue);
        public override string GetString()
        {
            if (Rule is SecondsValueRule s && s.IsInfinite(CurrentValue)) return "∞";
            return ApplyFormat(Rule.GetValueByIndex(CurrentValue).ToString());
        }
        public override int GetValue()
            => Rule.RepeatIndex(base.GetValue());

        // Setter
        public override void SetValue(int value, bool doSync = true)
        {
            base.SetValue(Rule.RepeatIndex(value), doSync);
        }
    }
}