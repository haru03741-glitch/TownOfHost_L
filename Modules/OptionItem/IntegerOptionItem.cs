using System;
using TownOfHostL.Roles.Core;

namespace TownOfHostL
{
    public class IntegerOptionItem : OptionItem
    {
        // 必須情報
        public IntegerValueRule Rule;
        /// <summary>0〜560・∞ の目盛りに替える前の目盛り。前の版の保存を読む時に、値を今の目盛りへ読み替える</summary>
        public IntegerValueRule LegacyRule;

        /// <summary>数の設定 (秒・回数・個数・票・ターン・日) を 0〜560・∞ の目盛りにできるか (負の値・560 より大きい範囲の物はそのまま)</summary>
        internal bool CanRetime => ValueFormat is OptionFormat.Seconds or OptionFormat.Times or OptionFormat.Pieces or OptionFormat.Votes or OptionFormat.Turns or OptionFormat.day
            && LegacyRule == null && Rule is not CountValueRule && Rule.MinValue >= 0 && Rule.MaxValue <= CountValueRule.Top;

        private bool keepsRule;
        /// <summary>
        /// 目盛りを 0〜560・∞ に広げず、作った時の範囲に留める。0 や ∞ では動かない数 (花火の所持数など) と、配るタスクの数に付ける
        /// (本編はタスクの数を 1 バイトで送るので、255 を超えるとクライアントが後ろの中身をずれて読む)
        /// </summary>
        internal IntegerOptionItem KeepRule()
        {
            keepsRule = true;
            return this;
        }

        internal void Retime()
        {
            LegacyRule = Rule;
            Rule = keepsRule ? new LimitedCountRule(LegacyRule.MinValue, LegacyRule.MaxValue) : CountValueRule.Instance;
        }

        public override int FromLegacy(int raw)
            => LegacyRule == null ? raw : Rule.GetNearestIndex(LegacyRule.GetValueByIndex(raw));

        // コンストラクタ
        public IntegerOptionItem(string name, int defaultValue, TabGroup tab, bool isSingleValue, IntegerValueRule rule)
        : base(name, rule.GetNearestIndex(defaultValue), tab, isSingleValue)
        {
            Rule = rule;
        }
        public static IntegerOptionItem Create(
            string name, IntegerValueRule rule, int defaultValue, TabGroup tab, bool isSingleValue
        )
        {
            return new IntegerOptionItem(
                name, defaultValue, tab, isSingleValue, rule
            );
        }
        public static IntegerOptionItem Create(
            Enum name, IntegerValueRule rule, int defaultValue, TabGroup tab, bool isSingleValue
        )
        {
            return new IntegerOptionItem(
                name.ToString(), defaultValue, tab, isSingleValue, rule
            );
        }
        public static IntegerOptionItem Create(
            SimpleRoleInfo roleInfo, Enum name, IntegerValueRule rule, int defaultValue, bool isSingleValue, OptionItem parent = null
        )
        {
            var opt = new IntegerOptionItem(
                name.ToString(), defaultValue, roleInfo.Tab, isSingleValue, rule
            );
            opt.SetParent(parent ?? roleInfo.RoleOption);
            return opt;
        }
        public static IntegerOptionItem Create(
            SimpleRoleInfo roleInfo, string name, IntegerValueRule rule, int defaultValue, bool isSingleValue, OptionItem parent = null
        )
        {
            var opt = new IntegerOptionItem(
                name, defaultValue, roleInfo.Tab, isSingleValue, rule
            );
            opt.SetParent(parent ?? roleInfo.RoleOption);
            return opt;
        }

        // Getter
        public override int GetInt() => Rule.GetValueByIndex(CurrentValue);
        public override float GetFloat() => Rule.GetValueByIndex(CurrentValue);
        public override string GetString()
        {
            if (Rule is CountValueRule c && c.IsInfinite(CurrentValue)) return "∞";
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