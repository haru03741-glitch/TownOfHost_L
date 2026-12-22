using System;

namespace TownOfHostL
{
    public abstract class ValueRule<T>
    {
        public T MinValue { get; protected set; }
        public T MaxValue { get; protected set; }
        public T Step { get; protected set; }

        public ValueRule(T minValue, T maxValue, T step)
        {
            MinValue = minValue;
            MaxValue = maxValue;
            Step = step;
        }
        public ValueRule((T, T, T) tuple)
        : this(tuple.Item1, tuple.Item2, tuple.Item3)
        { }

        public abstract int RepeatIndex(int value);
        public abstract T GetValueByIndex(int index);
        public abstract int GetNearestIndex(T num);
    }

    public class IntegerValueRule : ValueRule<int>
    {
        public IntegerValueRule(int minValue, int maxValue, int step)
        : base(minValue, maxValue, step) { }
        public IntegerValueRule((int, int, int) tuple)
        : base(tuple) { }

        public static implicit operator IntegerValueRule((int, int, int) tuple)
            => new(tuple);

        public override int RepeatIndex(int value)
        {
            int MaxIndex = (MaxValue - MinValue) / Step;
            value = value % (MaxIndex + 1);
            if (value < 0) value = MaxIndex;
            return value;
        }

        public override int GetValueByIndex(int index)
            => RepeatIndex(index) * Step + MinValue;

        // 範囲の外の値は端の目盛りにする (RepeatIndex に渡すと反対側へ折り返して別の値に化ける)
        public override int GetNearestIndex(int num)
        {
            return Math.Clamp((int)Math.Round((num - MinValue) / (float)Step), 0, (MaxValue - MinValue) / Step);
        }
    }

    public class FloatValueRule : ValueRule<float>
    {
        public FloatValueRule(float minValue, float maxValue, float step)
        : base(minValue, maxValue, step) { }
        public FloatValueRule((float, float, float) tuple)
        : base(tuple) { }

        public static implicit operator FloatValueRule((float, float, float) tuple)
            => new(tuple);

        public override int RepeatIndex(int value)
        {
            int MaxIndex = (int)((MaxValue - MinValue) / Step);
            value = value % (MaxIndex + 1);
            if (value < 0) value = MaxIndex;
            return value;
        }

        public override float GetValueByIndex(int index)
        {
            //丸め誤差対策でdecimal型にして計算し、float型にして返す
            decimal ss = RepeatIndex(index) * (decimal)Step + (decimal)MinValue;
            return (float)ss;
        }

        // 範囲の外の値は端の目盛りにする (RepeatIndex に渡すと反対側へ折り返して別の値に化ける)
        public override int GetNearestIndex(float num)
        {
            return Math.Clamp((int)Math.Round((num - MinValue) / Step), 0, (int)((MaxValue - MinValue) / Step));
        }
    }

    /// <summary>
    /// 数の設定 (秒・回数・個数・票・ターン・日) の整数の目盛り: 0〜560 を 1 刻み、その次 (いちばん上) が ∞。
    /// ∞ の値は <see cref="Infinite"/>。目盛りの数を合わせるため、MaxValue は 561 にしてある
    /// </summary>
    public sealed class CountValueRule : IntegerValueRule
    {
        public const int Top = 560, Infinite = 9999;
        public static readonly CountValueRule Instance = new();
        CountValueRule() : base(0, Top + 1, 1) { }
        public int InfiniteIndex => MaxValue - MinValue;
        public bool IsInfinite(int index) => RepeatIndex(index) == InfiniteIndex;
        public override int GetValueByIndex(int index) => IsInfinite(index) ? Infinite : base.GetValueByIndex(index);
        // 560 より大きい値は ∞
        public override int GetNearestIndex(int num) => num > Top ? InfiniteIndex : base.GetNearestIndex(num);
    }

    /// <summary>
    /// 0 や ∞ では動かない数の目盛り。番号の意味は <see cref="CountValueRule"/> と同じ (番号 = 値) で、選べる範囲だけを絞る。
    /// 番号の意味をそろえるのは、0〜560・∞ の目盛りで保存した設定・プリセット・共有コードをそのまま読むため (下限より小さい番号は下限として読む)
    /// </summary>
    public sealed class LimitedCountRule : IntegerValueRule
    {
        readonly int lowest;
        public LimitedCountRule(int lowest, int highest) : base(0, highest, 1) => this.lowest = lowest;
        public override int RepeatIndex(int value)
        {
            if (value < 0) return MaxValue;
            if (value == MaxValue + 1) return lowest;   // 上端から 1 つ進めたら下端へ
            return Math.Clamp(value, lowest, MaxValue); // 広い目盛りで保存した大きい値 (∞ など) は上端
        }
        public override int GetNearestIndex(int num) => Math.Clamp(num, lowest, MaxValue);
    }

    /// <summary>
    /// 小数の数の設定の目盛り: 0〜560 を秒は 0.5 刻み (<see cref="Instance"/>)・ほかの単位は 1 刻み (<see cref="Whole"/>)、
    /// その次 (いちばん上) が ∞。∞ の値は <see cref="Infinite"/> (試合の中では来ない長さ)。目盛りの数を合わせるため、MaxValue は 560 + 刻み にしてある
    /// </summary>
    public sealed class SecondsValueRule : FloatValueRule
    {
        public const float Top = 560f, Unit = 0.5f, Infinite = 9999f;
        public static readonly SecondsValueRule Instance = new(Unit);
        public static readonly SecondsValueRule Whole = new(1f);
        SecondsValueRule(float step) : base(0f, Top + step, step) { }
        public int InfiniteIndex => (int)((MaxValue - MinValue) / Step);
        public bool IsInfinite(int index) => RepeatIndex(index) == InfiniteIndex;
        public override float GetValueByIndex(int index) => IsInfinite(index) ? Infinite : base.GetValueByIndex(index);
        // 560 秒より長い値は ∞
        public override int GetNearestIndex(float num) => num > Top + Step / 2f ? InfiniteIndex : base.GetNearestIndex(num);
    }
}