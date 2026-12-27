using System;
using TownOfHostL.Roles.Core;

namespace TownOfHostL
{
    public class IntegerOptionItem : OptionItem
    {
        public IntegerValueRule Rule;
        public IntegerValueRule LegacyRule;

        internal bool CanRetime => ValueFormat is OptionFormat.Seconds or OptionFormat.Times or OptionFormat.Pieces or OptionFormat.Votes or OptionFormat.Turns or OptionFormat.day
            && LegacyRule == null && Rule is not CountValueRule && Rule.MinValue >= 0 && Rule.MaxValue <= CountValueRule.Top;

        private bool keepsRule;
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

        internal bool CanWiden => LegacyRule == null && !keepsRule && ValueFormat == OptionFormat.Percent && Rule.GetType() == typeof(IntegerValueRule) && Rule.Step > 1;

        internal void Widen()
        {
            LegacyRule = Rule;
            Stride = LegacyRule.Step;
            Rule = new IntegerValueRule(LegacyRule.MinValue, LegacyRule.MaxValue, 1);
        }

        public override int FromLegacy(int raw)
            => LegacyRule == null ? raw : Rule.GetNearestIndex(LegacyRule.GetValueByIndex(raw));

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

        public override int GetInt() => Rule.GetValueByIndex(CurrentValue);
        public override float GetFloat() => Rule.GetValueByIndex(CurrentValue);
        public override string GetString()
        {
            if (Rule is CountValueRule c && c.IsInfinite(CurrentValue)) return "∞";
            return ApplyFormat(Rule.GetValueByIndex(CurrentValue).ToString());
        }
        public override int GetValue()
            => Rule.RepeatIndex(base.GetValue());

        public override void SetValue(int value, bool doSync = true)
        {
            base.SetValue(Rule.RepeatIndex(value), doSync);
        }
    }
}