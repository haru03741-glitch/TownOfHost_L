namespace TownOfHostL
{
    public class PresetOptionItem : OptionItem
    {
        public IntegerValueRule Rule;

        public PresetOptionItem(int defaultValue, TabGroup tab)
        : base("Preset", defaultValue, tab, true)
        {
            Rule = (0, NumPresets - 1, 1);
        }
        public static PresetOptionItem Create(int defaultValue, TabGroup tab)
        {
            return new PresetOptionItem(defaultValue, tab);
        }

        public override int GetInt() => Rule.GetValueByIndex(CurrentValue);
        public override float GetFloat() => Rule.GetValueByIndex(CurrentValue);
        public override string GetString()
        {
            return CurrentValue switch
            {
                0 => Main.Preset1.Value == (string)Main.Preset1.DefaultValue ? Translator.GetString("Preset_1") : Main.Preset1.Value,
                1 => Main.Preset2.Value == (string)Main.Preset2.DefaultValue ? Translator.GetString("Preset_2") : Main.Preset2.Value,
                2 => Main.Preset3.Value == (string)Main.Preset3.DefaultValue ? Translator.GetString("Preset_3") : Main.Preset3.Value,
                3 => Main.Preset4.Value == (string)Main.Preset4.DefaultValue ? Translator.GetString("Preset_4") : Main.Preset4.Value,
                4 => Main.Preset5.Value == (string)Main.Preset5.DefaultValue ? Translator.GetString("Preset_5") : Main.Preset5.Value,
                _ => null,
            };
        }
        public override int GetValue()
            => Rule.RepeatIndex(base.GetValue());

        public override void SetValue(int value, bool doSync = true)
        {
            SetValue(value, true, doSync);
        }
        public override void SetValue(int afterValue, bool doSave, bool doSync = true)
        {
            if (HasRemoteValues) return;
            int presetIndex = Rule.RepeatIndex(afterValue);
            base.SetValue(presetIndex, doSave, doSync);
            SwitchPreset(presetIndex);
        }
    }
}