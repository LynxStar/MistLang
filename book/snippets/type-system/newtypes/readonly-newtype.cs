using global::Standard;

namespace Snippet;

public class Reading
{
    public int Value;
    public string Unit;

    public Reading(int value, string unit)
    {
        this.Value = default(int);
        this.Unit = "";
        this.Value = value;
        this.Unit = unit;
    }

    public string Describe()
    {
        return global::System.FormattableString.Invariant($"{this.Value} {this.Unit}");
    }
}

public class Recorded
{
    public readonly int Value;
    public readonly string Unit;

    public Recorded(int value, string unit)
    {
        this.Value = default(int);
        this.Unit = "";
        this.Value = value;
        this.Unit = unit;
    }

    public string Describe()
    {
        return global::System.FormattableString.Invariant($"{this.Value} {this.Unit}");
    }

    [return: global::System.Diagnostics.CodeAnalysis.NotNullIfNotNull("value")]
    public static explicit operator global::Snippet.Reading?(global::Snippet.Recorded? value)
    {
        if(value is null)
        {
            return null;
        }

        var copy = (global::Snippet.Reading)global::System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(global::Snippet.Reading));
        __Snippet_Reading_Value(copy) = __Snippet_Recorded_Value(value);
        __Snippet_Reading_Unit(copy) = __Snippet_Recorded_Unit(value);
        return copy;
    }

    [global::System.Runtime.CompilerServices.UnsafeAccessor(global::System.Runtime.CompilerServices.UnsafeAccessorKind.Field, Name = "Value")]
    private static extern ref int __Snippet_Recorded_Value(global::Snippet.Recorded target);
    [global::System.Runtime.CompilerServices.UnsafeAccessor(global::System.Runtime.CompilerServices.UnsafeAccessorKind.Field, Name = "Unit")]
    private static extern ref string __Snippet_Recorded_Unit(global::Snippet.Recorded target);
    [global::System.Runtime.CompilerServices.UnsafeAccessor(global::System.Runtime.CompilerServices.UnsafeAccessorKind.Field, Name = "Value")]
    private static extern ref int __Snippet_Reading_Value(global::Snippet.Reading target);
    [global::System.Runtime.CompilerServices.UnsafeAccessor(global::System.Runtime.CompilerServices.UnsafeAccessorKind.Field, Name = "Unit")]
    private static extern ref string __Snippet_Reading_Unit(global::Snippet.Reading target);

    [return: global::System.Diagnostics.CodeAnalysis.NotNullIfNotNull("value")]
    public static explicit operator global::Snippet.Recorded?(global::Snippet.Reading? value)
    {
        if(value is null)
        {
            return null;
        }

        var copy = (global::Snippet.Recorded)global::System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(global::Snippet.Recorded));
        __Snippet_Recorded_Value(copy) = __Snippet_Reading_Value(value);
        __Snippet_Recorded_Unit(copy) = __Snippet_Reading_Unit(value);
        return copy;
    }
}

public class Program
{
    public static void Main(string[] args)
    {
        global::Snippet.Reading live = new global::Snippet.Reading(20, "C");
        live.Value = 21;
        global::Snippet.Recorded recorded = new global::Snippet.Recorded(19, "C");
        global::System.Console.WriteLine($"live={live.Describe()} recorded={recorded.Describe()}");
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
