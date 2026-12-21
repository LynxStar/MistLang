using Standard;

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

    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull("value")]
    public static implicit operator Money?(Cash? value)
    {
        if(value is null)
        {
            return null;
        }

        var copy = (Money)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Money));
        __Snippet_Money_Amount_BackingField(copy) = __Snippet_Cash_Amount_BackingField(value);
        return copy;
    }

    [System.Runtime.CompilerServices.UnsafeAccessor(System.Runtime.CompilerServices.UnsafeAccessorKind.Field, Name = "<Amount>k__BackingField")]
    private static extern ref int __Snippet_Cash_Amount_BackingField(Cash target);
    [System.Runtime.CompilerServices.UnsafeAccessor(System.Runtime.CompilerServices.UnsafeAccessorKind.Field, Name = "<Amount>k__BackingField")]
    private static extern ref int __Snippet_Money_Amount_BackingField(Money target);

    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull("value")]
    public static explicit operator Cash?(Money? value)
    {
        if(value is null)
        {
            return null;
        }

        var copy = (Cash)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Cash));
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

    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull("value")]
    public static implicit operator Cash?(Coins? value)
    {
        if(value is null)
        {
            return null;
        }

        var copy = (Cash)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Cash));
        __Snippet_Cash_Amount_BackingField(copy) = __Snippet_Coins_Amount_BackingField(value);
        return copy;
    }

    [System.Runtime.CompilerServices.UnsafeAccessor(System.Runtime.CompilerServices.UnsafeAccessorKind.Field, Name = "<Amount>k__BackingField")]
    private static extern ref int __Snippet_Coins_Amount_BackingField(Coins target);
    [System.Runtime.CompilerServices.UnsafeAccessor(System.Runtime.CompilerServices.UnsafeAccessorKind.Field, Name = "<Amount>k__BackingField")]
    private static extern ref int __Snippet_Cash_Amount_BackingField(Cash target);

    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull("value")]
    public static explicit operator Coins?(Cash? value)
    {
        if(value is null)
        {
            return null;
        }

        var copy = (Coins)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Coins));
        __Snippet_Coins_Amount_BackingField(copy) = __Snippet_Cash_Amount_BackingField(value);
        return copy;
    }
}

#pragma warning disable CS0660, CS0661
[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
internal readonly struct Age : IClonable<Age>
{
    public readonly int Value;

    public Age(int value)
    {
        Value = value;
    }

    public override string ToString() => Value.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private Age(int p0, Mist.Emission.CSharp.__StructInit marker)
    {
        this.Value = p0;
    }

    internal static Age __FromParts(int p0, Mist.Emission.CSharp.__StructInit marker)
    {
        return new Age(p0, default(Mist.Emission.CSharp.__StructInit));
    }

    public Age Clone()
        => new Age(Value);

    public bool IsEven()
    {
        return this % 2 == 0;
    }

    public static implicit operator long(Age value)
        => (long)(value.Value);

    public static implicit operator float(Age value)
        => (float)(value.Value);

    public static implicit operator double(Age value)
        => (double)(value.Value);

    public static implicit operator decimal(Age value)
        => (decimal)(value.Value);

    public static implicit operator int(Age value)
        => value.Value;

    public static explicit operator Age(int value)
        => new Age(value);

    public static Age operator +(Age a, Age b)
        => new Age((a.Value + b.Value));

    public static Age operator -(Age a, Age b)
        => new Age((a.Value - b.Value));

    public static Age operator *(Age a, Age b)
        => new Age((a.Value * b.Value));

    public static ResultʹOwnedʹUnrestricted__Snippet_Age__Standard_DivisionError operator /(Age a, Age b)
    {
        var checkedResult = ResultArithmetic.DivideChecked(a.Value, b.Value);
        if (!checkedResult.IsSuccess)
        {
            return ResultʹOwnedʹUnrestricted__Snippet_Age__Standard_DivisionError.Failure(checkedResult.Value.AsDivisionError);
        }
        return ResultʹOwnedʹUnrestricted__Snippet_Age__Standard_DivisionError.Success(new Age(checkedResult.Value.AsInt32));
    }

    public static ResultʹOwnedʹUnrestricted__Snippet_Age__Standard_DivisionError operator %(Age a, Age b)
    {
        var checkedResult = ResultArithmetic.RemainderChecked(a.Value, b.Value);
        if (!checkedResult.IsSuccess)
        {
            return ResultʹOwnedʹUnrestricted__Snippet_Age__Standard_DivisionError.Failure(checkedResult.Value.AsDivisionError);
        }
        return ResultʹOwnedʹUnrestricted__Snippet_Age__Standard_DivisionError.Success(new Age(checkedResult.Value.AsInt32));
    }

    public static bool operator <(Age a, Age b)
        => (a.Value < b.Value);

    public static bool operator >(Age a, Age b)
        => (a.Value > b.Value);

    public static bool operator <=(Age a, Age b)
        => (a.Value <= b.Value);

    public static bool operator >=(Age a, Age b)
        => (a.Value >= b.Value);

    public static bool operator ==(Age a, Age b)
        => (a.Value == b.Value);

    public static bool operator !=(Age a, Age b)
        => (a.Value != b.Value);

    public static Age operator -(Age a)
        => new Age((-a.Value));
}
#pragma warning restore CS0660, CS0661

#pragma warning disable CS0660, CS0661
[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
internal readonly struct Years : IClonable<Years>
{
    public readonly int Value;

    public Years(int value)
    {
        Value = value;
    }

    public override string ToString() => Value.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private Years(int p0, Mist.Emission.CSharp.__StructInit marker)
    {
        this.Value = p0;
    }

    internal static Years __FromParts(int p0, Mist.Emission.CSharp.__StructInit marker)
    {
        return new Years(p0, default(Mist.Emission.CSharp.__StructInit));
    }

    public Years Clone()
        => new Years(Value);

    public bool IsEven()
    {
        return ((Age)((Years)(this))) % 2 == 0;
    }

    public static implicit operator long(Years value)
        => (long)(value.Value);

    public static implicit operator float(Years value)
        => (float)(value.Value);

    public static implicit operator double(Years value)
        => (double)(value.Value);

    public static implicit operator decimal(Years value)
        => (decimal)(value.Value);

    public static implicit operator Age(Years value)
        => (Age)(value.Value);

    public static explicit operator Years(Age value)
        => new Years((int)(value));

    public static Years operator +(Years a, Years b)
        => new Years((a.Value + b.Value));

    public static Years operator -(Years a, Years b)
        => new Years((a.Value - b.Value));

    public static Years operator *(Years a, Years b)
        => new Years((a.Value * b.Value));

    public static ResultʹOwnedʹUnrestricted__Snippet_Years__Standard_DivisionError operator /(Years a, Years b)
    {
        var checkedResult = ResultArithmetic.DivideChecked(a.Value, b.Value);
        if (!checkedResult.IsSuccess)
        {
            return ResultʹOwnedʹUnrestricted__Snippet_Years__Standard_DivisionError.Failure(checkedResult.Value.AsDivisionError);
        }
        return ResultʹOwnedʹUnrestricted__Snippet_Years__Standard_DivisionError.Success(new Years(checkedResult.Value.AsInt32));
    }

    public static ResultʹOwnedʹUnrestricted__Snippet_Years__Standard_DivisionError operator %(Years a, Years b)
    {
        var checkedResult = ResultArithmetic.RemainderChecked(a.Value, b.Value);
        if (!checkedResult.IsSuccess)
        {
            return ResultʹOwnedʹUnrestricted__Snippet_Years__Standard_DivisionError.Failure(checkedResult.Value.AsDivisionError);
        }
        return ResultʹOwnedʹUnrestricted__Snippet_Years__Standard_DivisionError.Success(new Years(checkedResult.Value.AsInt32));
    }

    public static bool operator <(Years a, Years b)
        => (a.Value < b.Value);

    public static bool operator >(Years a, Years b)
        => (a.Value > b.Value);

    public static bool operator <=(Years a, Years b)
        => (a.Value <= b.Value);

    public static bool operator >=(Years a, Years b)
        => (a.Value >= b.Value);

    public static bool operator ==(Years a, Years b)
        => (a.Value == b.Value);

    public static bool operator !=(Years a, Years b)
        => (a.Value != b.Value);

    public static Years operator -(Years a)
        => new Years((-a.Value));
}
#pragma warning restore CS0660, CS0661

public class Program
{
    public static void Main(string[] args)
    {
        Coins coins = new Coins(5);
        Cash cash = coins;
        Money money = ((Cash)(coins));
        Coins fromCash = ((Coins)(cash));
        Coins fromMoney = ((Coins)(((Cash)(money))));
        Years years = ((Years)(((Age)(30))));
        Age age = years;
        int raw = ((Age)(years));
        System.Console.WriteLine(System.FormattableString.Invariant($"cash={cash.Amount} money={money.Amount} fromCash={fromCash.Amount} fromMoney={fromMoney.Amount}"));
        System.Console.WriteLine(System.FormattableString.Invariant($"years={years} age={age} raw={raw}"));
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
