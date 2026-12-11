using Standard;
using System.Collections.Generic;

namespace Snippet;

public class Ring
{
    public readonly int __Capacity;

    public int Size()
    {
        return __Capacity;
    }

    public Ring(int __Capacity)
    {
        this.__Capacity = __Capacity;
    }

    public static Ring __CreateDefault(int __Capacity)
    {
        return new Ring(__Capacity);
    }
}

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
    public static void Boundary(int x)
    {
        int __c1;
        __c1 = x;
        System.Collections.Generic.List<Snippet.Cell<Anchor_Integral_11_29>> cells = new System.Collections.Generic.List<Snippet.Cell<Anchor_Integral_11_29>>();
        cells.Add(new Snippet.Cell<Anchor_Integral_11_29>(x));
        Snippet.Cell<Anchor_Integral_11_29> first = cells[0];
        System.Console.WriteLine(System.FormattableString.Invariant($"cell from a List: {first.Size()}"));
        System.Collections.Generic.List<Snippet.Ring> rings = new System.Collections.Generic.List<Snippet.Ring>();
        rings.Add(new Snippet.Ring(x));
        {
            if ((rings[0] is Snippet.Ring r && r.__Capacity >= 11 && r.__Capacity <= 29))
            {
                System.Console.WriteLine(System.FormattableString.Invariant($"ring from a List: {r.__Capacity}"));
            }
        }
        Snippet.Cell<Anchor_Integral_11_29>[] stamped = MistArray.Stamp(new Snippet.Cell<Anchor_Integral_11_29>[2], Snippet.Cell<Anchor_Integral_11_29>.__CreateDefault(x));
        System.Console.WriteLine(System.FormattableString.Invariant($"stamped: {stamped[1].Size()}"));
    }

    public static void Main()
    {
        Boundary(15);
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
