using global::Standard;

namespace Snippet;

public class Money
{
    public Money(int amount)
    {
        this.Amount = default(int);
        this.Amount = amount;
    }

    public int Amount { get; }
}

internal class Cash
{
    public Cash(int amount)
    {
        this.Amount = default(int);
        this.Amount = amount;
    }

    public int Amount { get; }

    [return: global::System.Diagnostics.CodeAnalysis.NotNullIfNotNull("value")]
    public static implicit operator global::Snippet.Money?(global::Snippet.Cash? value)
    {
        if(value is null)
        {
            return null;
        }

        var copy = (global::Snippet.Money)global::System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(global::Snippet.Money));
        __Snippet_Money_Amount_BackingField(copy) = __Snippet_Cash_Amount_BackingField(value);
        return copy;
    }

    [global::System.Runtime.CompilerServices.UnsafeAccessor(global::System.Runtime.CompilerServices.UnsafeAccessorKind.Field, Name = "<Amount>k__BackingField")]
    private static extern ref int __Snippet_Cash_Amount_BackingField(global::Snippet.Cash target);
    [global::System.Runtime.CompilerServices.UnsafeAccessor(global::System.Runtime.CompilerServices.UnsafeAccessorKind.Field, Name = "<Amount>k__BackingField")]
    private static extern ref int __Snippet_Money_Amount_BackingField(global::Snippet.Money target);

    [return: global::System.Diagnostics.CodeAnalysis.NotNullIfNotNull("value")]
    public static explicit operator global::Snippet.Cash?(global::Snippet.Money? value)
    {
        if(value is null)
        {
            return null;
        }

        var copy = (global::Snippet.Cash)global::System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(global::Snippet.Cash));
        __Snippet_Cash_Amount_BackingField(copy) = __Snippet_Money_Amount_BackingField(value);
        return copy;
    }
}

internal class Coins
{
    public Coins(int amount)
    {
        this.Amount = default(int);
        this.Amount = amount;
    }

    public int Amount { get; }

    [return: global::System.Diagnostics.CodeAnalysis.NotNullIfNotNull("value")]
    public static implicit operator global::Snippet.Cash?(global::Snippet.Coins? value)
    {
        if(value is null)
        {
            return null;
        }

        var copy = (global::Snippet.Cash)global::System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(global::Snippet.Cash));
        __Snippet_Cash_Amount_BackingField(copy) = __Snippet_Coins_Amount_BackingField(value);
        return copy;
    }

    [global::System.Runtime.CompilerServices.UnsafeAccessor(global::System.Runtime.CompilerServices.UnsafeAccessorKind.Field, Name = "<Amount>k__BackingField")]
    private static extern ref int __Snippet_Coins_Amount_BackingField(global::Snippet.Coins target);
    [global::System.Runtime.CompilerServices.UnsafeAccessor(global::System.Runtime.CompilerServices.UnsafeAccessorKind.Field, Name = "<Amount>k__BackingField")]
    private static extern ref int __Snippet_Cash_Amount_BackingField(global::Snippet.Cash target);

    [return: global::System.Diagnostics.CodeAnalysis.NotNullIfNotNull("value")]
    public static explicit operator global::Snippet.Coins?(global::Snippet.Cash? value)
    {
        if(value is null)
        {
            return null;
        }

        var copy = (global::Snippet.Coins)global::System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(global::Snippet.Coins));
        __Snippet_Coins_Amount_BackingField(copy) = __Snippet_Cash_Amount_BackingField(value);
        return copy;
    }
}

#pragma warning disable CS0660, CS0661
[global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
internal readonly struct Age : global::Standard.IClonable<global::Snippet.Age>
{
    public readonly int Value;

    public Age(int value)
    {
        Value = value;
    }

    public override string ToString() => Value.ToString(global::System.Globalization.CultureInfo.InvariantCulture);

    private Age(int p0, global::Mist.Emission.CSharp.__StructInit marker)
    {
        this.Value = p0;
    }

    internal static Age __FromParts(int p0, global::Mist.Emission.CSharp.__StructInit marker)
    {
        return new Age(p0, default(global::Mist.Emission.CSharp.__StructInit));
    }

    public global::Snippet.Age Clone()
        => new global::Snippet.Age(Value);

    public bool IsEven()
    {
        return this % 2 == 0;
    }

    public static implicit operator long(global::Snippet.Age value)
        => (long)(value.Value);

    public static implicit operator float(global::Snippet.Age value)
        => (float)(value.Value);

    public static implicit operator double(global::Snippet.Age value)
        => (double)(value.Value);

    public static implicit operator decimal(global::Snippet.Age value)
        => (decimal)(value.Value);

    public static implicit operator int(global::Snippet.Age value)
        => value.Value;

    public static explicit operator global::Snippet.Age(int value)
        => new global::Snippet.Age(value);

    public static global::Snippet.Age operator +(global::Snippet.Age a, global::Snippet.Age b)
        => new global::Snippet.Age((a.Value + b.Value));

    public static global::Snippet.Age operator -(global::Snippet.Age a, global::Snippet.Age b)
        => new global::Snippet.Age((a.Value - b.Value));

    public static global::Snippet.Age operator *(global::Snippet.Age a, global::Snippet.Age b)
        => new global::Snippet.Age((a.Value * b.Value));

    public static global::Standard.Result__Snippet_Age__Standard_DivisionError operator /(global::Snippet.Age a, global::Snippet.Age b)
    {
        var inspected = global::Standard.ResultArithmetic.DivideChecked(a.Value, b.Value).Inspect();
        if (inspected.IsTuple_2_Boolean_DivisionError)
        {
            return global::Standard.Result__Snippet_Age__Standard_DivisionError.Failure(inspected.AsTuple_2_Boolean_DivisionError.Item2);
        }
        return global::Standard.Result__Snippet_Age__Standard_DivisionError.Success(new global::Snippet.Age(inspected.AsTuple_2_Boolean_Int32.Item2));
    }

    public static global::Standard.Result__Snippet_Age__Standard_DivisionError operator %(global::Snippet.Age a, global::Snippet.Age b)
    {
        var inspected = global::Standard.ResultArithmetic.RemainderChecked(a.Value, b.Value).Inspect();
        if (inspected.IsTuple_2_Boolean_DivisionError)
        {
            return global::Standard.Result__Snippet_Age__Standard_DivisionError.Failure(inspected.AsTuple_2_Boolean_DivisionError.Item2);
        }
        return global::Standard.Result__Snippet_Age__Standard_DivisionError.Success(new global::Snippet.Age(inspected.AsTuple_2_Boolean_Int32.Item2));
    }

    public static bool operator <(global::Snippet.Age a, global::Snippet.Age b)
        => (a.Value < b.Value);

    public static bool operator >(global::Snippet.Age a, global::Snippet.Age b)
        => (a.Value > b.Value);

    public static bool operator <=(global::Snippet.Age a, global::Snippet.Age b)
        => (a.Value <= b.Value);

    public static bool operator >=(global::Snippet.Age a, global::Snippet.Age b)
        => (a.Value >= b.Value);

    public static bool operator ==(global::Snippet.Age a, global::Snippet.Age b)
        => (a.Value == b.Value);

    public static bool operator !=(global::Snippet.Age a, global::Snippet.Age b)
        => (a.Value != b.Value);

    public static global::Snippet.Age operator -(global::Snippet.Age a)
        => new global::Snippet.Age((-a.Value));
}
#pragma warning restore CS0660, CS0661

#pragma warning disable CS0660, CS0661
[global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
internal readonly struct Years : global::Standard.IClonable<global::Snippet.Years>
{
    public readonly int Value;

    public Years(int value)
    {
        Value = value;
    }

    public override string ToString() => Value.ToString(global::System.Globalization.CultureInfo.InvariantCulture);

    private Years(int p0, global::Mist.Emission.CSharp.__StructInit marker)
    {
        this.Value = p0;
    }

    internal static Years __FromParts(int p0, global::Mist.Emission.CSharp.__StructInit marker)
    {
        return new Years(p0, default(global::Mist.Emission.CSharp.__StructInit));
    }

    public global::Snippet.Years Clone()
        => new global::Snippet.Years(Value);

    public bool IsEven()
    {
        return ((global::Snippet.Age)((global::Snippet.Years)(this))) % 2 == 0;
    }

    public static implicit operator long(global::Snippet.Years value)
        => (long)(value.Value);

    public static implicit operator float(global::Snippet.Years value)
        => (float)(value.Value);

    public static implicit operator double(global::Snippet.Years value)
        => (double)(value.Value);

    public static implicit operator decimal(global::Snippet.Years value)
        => (decimal)(value.Value);

    public static implicit operator global::Snippet.Age(global::Snippet.Years value)
        => (global::Snippet.Age)(value.Value);

    public static explicit operator global::Snippet.Years(global::Snippet.Age value)
        => new global::Snippet.Years((int)(value));

    public static global::Snippet.Years operator +(global::Snippet.Years a, global::Snippet.Years b)
        => new global::Snippet.Years((a.Value + b.Value));

    public static global::Snippet.Years operator -(global::Snippet.Years a, global::Snippet.Years b)
        => new global::Snippet.Years((a.Value - b.Value));

    public static global::Snippet.Years operator *(global::Snippet.Years a, global::Snippet.Years b)
        => new global::Snippet.Years((a.Value * b.Value));

    public static global::Standard.Result__Snippet_Years__Standard_DivisionError operator /(global::Snippet.Years a, global::Snippet.Years b)
    {
        var inspected = global::Standard.ResultArithmetic.DivideChecked(a.Value, b.Value).Inspect();
        if (inspected.IsTuple_2_Boolean_DivisionError)
        {
            return global::Standard.Result__Snippet_Years__Standard_DivisionError.Failure(inspected.AsTuple_2_Boolean_DivisionError.Item2);
        }
        return global::Standard.Result__Snippet_Years__Standard_DivisionError.Success(new global::Snippet.Years(inspected.AsTuple_2_Boolean_Int32.Item2));
    }

    public static global::Standard.Result__Snippet_Years__Standard_DivisionError operator %(global::Snippet.Years a, global::Snippet.Years b)
    {
        var inspected = global::Standard.ResultArithmetic.RemainderChecked(a.Value, b.Value).Inspect();
        if (inspected.IsTuple_2_Boolean_DivisionError)
        {
            return global::Standard.Result__Snippet_Years__Standard_DivisionError.Failure(inspected.AsTuple_2_Boolean_DivisionError.Item2);
        }
        return global::Standard.Result__Snippet_Years__Standard_DivisionError.Success(new global::Snippet.Years(inspected.AsTuple_2_Boolean_Int32.Item2));
    }

    public static bool operator <(global::Snippet.Years a, global::Snippet.Years b)
        => (a.Value < b.Value);

    public static bool operator >(global::Snippet.Years a, global::Snippet.Years b)
        => (a.Value > b.Value);

    public static bool operator <=(global::Snippet.Years a, global::Snippet.Years b)
        => (a.Value <= b.Value);

    public static bool operator >=(global::Snippet.Years a, global::Snippet.Years b)
        => (a.Value >= b.Value);

    public static bool operator ==(global::Snippet.Years a, global::Snippet.Years b)
        => (a.Value == b.Value);

    public static bool operator !=(global::Snippet.Years a, global::Snippet.Years b)
        => (a.Value != b.Value);

    public static global::Snippet.Years operator -(global::Snippet.Years a)
        => new global::Snippet.Years((-a.Value));
}
#pragma warning restore CS0660, CS0661

public class Program
{
    public static void Main(string[] args)
    {
        global::Snippet.Coins coins = new global::Snippet.Coins(5);
        global::Snippet.Cash cash = coins;
        global::Snippet.Money money = ((global::Snippet.Cash)(coins));
        global::Snippet.Coins fromCash = ((global::Snippet.Coins)(cash));
        global::Snippet.Coins fromMoney = ((global::Snippet.Coins)(((global::Snippet.Cash)(money))));
        global::Snippet.Years years = ((global::Snippet.Years)(((global::Snippet.Age)(30))));
        global::Snippet.Age age = years;
        int raw = ((global::Snippet.Age)(years));
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"cash={cash.Amount} money={money.Amount} fromCash={fromCash.Amount} fromMoney={fromMoney.Amount}"));
        global::System.Console.WriteLine(global::System.FormattableString.Invariant($"years={years} age={age} raw={raw}"));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
