using Standard;

namespace Snippet;

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
public struct Cell<TN> : Cellǀ
    where TN : IConstIntegral
{
    public readonly int __Nǀ;
    public readonly int __N => unchecked((int)(__Nǀ + (int)TN.Value));
    public readonly Cell<TNǀ> ǀAs<TNǀ>()
        where TNǀ : IConstIntegral
    {
        var copy = this;
        ref var target = ref System.Runtime.CompilerServices.Unsafe.As<Cell<TN>, Cell<TNǀ>>(ref copy);
        System.Runtime.CompilerServices.Unsafe.AsRef(in target.__Nǀ) = unchecked((int)(this.__N - (int)TNǀ.Value));
        return target;
    }

    public static implicit operator Cell<Anchor_Integral_Min_Max>(Cell<TN> value) => value.ǀAs<Anchor_Integral_Min_Max>();
    public static implicit operator Cell<TN>(Cell<Anchor_Integral_Min_Max> value) => value.ǀAs<TN>();
    public override string ToString() => default(Cell).ToString();

    private Cell(int __N, Mist.Emission.CSharp.__StructInit marker)
    {
        this.__Nǀ = unchecked((int)(__N - (int)TN.Value));
    }

    internal static Cell<TN> __FromParts(int __N, Mist.Emission.CSharp.__StructInit marker)
    {
        return new Cell<TN>(__N, default(Mist.Emission.CSharp.__StructInit));
    }

    public readonly int Size()
    {
        return __N;
    }

    public Cell(int __N)
    {
        this.__Nǀ = unchecked((int)(__N - (int)TN.Value));
    }

    public static Cell<TN> __CreateDefault(int __N)
    {
        return new Cell<TN>(__N);
    }
}

internal readonly struct Cell
{
}

public interface Cellǀ
{
    int __N { get; }
    Cell<TNǀ> ǀAs<TNǀ>()
        where TNǀ : IConstIntegral;
}

public class Program
{
    public static void Fits(int n, int m)
    {
        int[] a = new int[n];
        a = new int[m];
        System.Console.WriteLine(System.FormattableString.Invariant($"a: length {a.Length}"));
        Snippet.Cell<Anchor_Integral_11_29> cell = new Snippet.Cell<Anchor_Integral_11_29>(n);
        System.Console.WriteLine(System.FormattableString.Invariant($"cell holds {cell.__N}"));
        if (n == 15)
        {
            Snippet.Cell<Const_15> y = cell.ǀAs<Const_15>();
            System.Console.WriteLine(System.FormattableString.Invariant($"as a Cell<15>: {y.Size()}"));
        }
    }

    public static void Main()
    {
        Fits(15, 20);
        Fits(12, 20);
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
