using System.Numerics;

namespace Mist.ProgramModel.Construction.Binding;

internal interface IPackedFormula
{
    BigInteger? Evaluate(BigInteger mask);
    BigInteger Named(BigInteger mask);
    BigInteger Local(BigInteger mask);
    BigInteger Turned(BigInteger mask, BigInteger numbers);
}

internal interface IPackedFormulas
{
    IPackedFormula? Read(int index);
    IPackedFormula? Find(string name);
    void Remember(int index, IPackedFormula formula);
}

internal interface IPackedEnumSite
{
    int DeclarationCount { get; }
    string Name(int index);
    bool Explicit(int index);
    bool Defaulted(int index);
    BigInteger Skip(int index);
    IPackedFormulas Start();
    IPackedFormula Number(BigInteger bits);
    BigInteger Union(BigInteger left, BigInteger right);
    BigInteger Intersection(BigInteger left, BigInteger right);
    BigInteger Bit(int index);
    BigInteger Range(int start, int count);
    int Narrow(BigInteger number);
    int MemberCount { get; }
    string MemberName(int index);
    bool HasValue(int index);
    int? BackingWidth { get; }
    BigInteger? Length { get; }
    bool Signed { get; }
    void Cycle(int index);
    void Layout(BigInteger flags, BigInteger skipped, BigInteger width, int storage, int limitIndex);
    void Clear(int index);
    void Limit(int index);
    void Assign(int index, BigInteger bits, BigInteger? integral);
}

internal sealed class PackedPass
{
    public IPackedFormulas Earlier { get; }
    public List<IPackedFormula> Written { get; }
    public BigInteger Reached { get; set; }
    public BigInteger Skipped { get; set; }
    public int Next { get; set; }
    public int LimitIndex { get; set; }

    public PackedPass(IPackedFormulas earlier)
    {
        Earlier = earlier;
        Written = new List<IPackedFormula>();
        Reached = BigInteger.Zero;
        Skipped = BigInteger.Zero;
        Next = 0;
        LimitIndex = -1;
    }
}

internal static class PackedEnumAllocation
{
    public static void Bind(IPackedEnumSite site, int limit)
    {
        var pass = Allocate(site, limit, null);
        var flags = Owned(site, pass);
        var seen = new HashSet<BigInteger>();
        var changing = -1;
        while(seen.Add(flags))
        {
            var next = Allocate(site, limit, flags);
            var mask = Owned(site, next);
            if(flags.Equals(mask))
            {
                pass = next;
                break;
            }

            if(changing < 0)
            {
                changing = FirstChange(site, pass, flags, next, mask);
            }

            pass = next;
            flags = mask;
            if(seen.Contains(flags))
            {
                site.Cycle(changing);
                break;
            }
        }

        var width = Width(site, pass.Next, flags);
        site.Layout(flags, pass.Skipped, width, Storage(width), pass.LimitIndex);
        for(var i = 0; i < site.MemberCount; i++)
        {
            if(pass.Earlier.Find(site.MemberName(i)) is IPackedFormula formula)
            {
                if(formula.Evaluate(flags) is BigInteger bits)
                {
                    site.Assign(i, bits, Integral(site, bits, width));
                }
                else
                {
                    site.Limit(i);
                    break;
                }
            }
            else
            {
                site.Clear(i);
            }
        }
    }

    private static int FirstChange(IPackedEnumSite site, PackedPass pass, BigInteger flags, PackedPass next, BigInteger mask)
    {
        for(var i = 0; i < site.MemberCount; i++)
        {
            if(site.HasValue(i) && pass.Earlier.Find(site.MemberName(i)) is IPackedFormula before
                && next.Earlier.Find(site.MemberName(i)) is IPackedFormula after)
            {
                if(!Equals(before.Evaluate(flags), after.Evaluate(mask)))
                {
                    return i;
                }
            }
        }

        return -1;
    }

    private static PackedPass Allocate(IPackedEnumSite site, int limit, BigInteger? mask)
    {
        var pass = new PackedPass(site.Start());
        for(var i = 0; i < site.DeclarationCount; i++)
        {
            if(Declare(site, pass, i, limit) is IPackedFormula formula)
            {
                var current = mask ?? pass.Reached;
                var used = formula.Local(current);
                var turned = formula.Turned(mask ?? site.Union(pass.Reached, used), used);
                pass.Next = Math.Max(pass.Next, site.Narrow(new BigInteger(turned.GetBitLength())));
                pass.Reached = site.Union(pass.Reached, formula.Named(current));
                pass.Earlier.Remember(i, formula);
                pass.Written.Add(formula);
            }
        }

        return pass;
    }

    private static IPackedFormula? Declare(IPackedEnumSite site, PackedPass pass, int i, int limit)
    {
        if(site.Name(i) == "_")
        {
            var count = site.Skip(i);
            if(count.CompareTo(new BigInteger(limit - pass.Next)) > 0)
            {
                if(pass.LimitIndex < 0)
                {
                    pass.LimitIndex = i;
                }

                pass.Next = limit;
            }
            else if(count.Sign > 0)
            {
                var size = site.Narrow(count);
                pass.Skipped = site.Union(pass.Skipped, site.Range(pass.Next, size));
                pass.Next += size;
            }

            return null;
        }

        if(site.Explicit(i))
        {
            return pass.Earlier.Read(i);
        }

        if(site.Defaulted(i))
        {
            return site.Number(BigInteger.Zero);
        }

        if(pass.Next >= limit)
        {
            if(pass.LimitIndex < 0)
            {
                pass.LimitIndex = i;
            }

            return null;
        }

        return site.Number(site.Bit(pass.Next));
    }

    private static BigInteger Owned(IPackedEnumSite site, PackedPass pass)
    {
        var flags = pass.Reached;
        while(true)
        {
            var mask = flags;
            foreach(var formula in pass.Written)
            {
                flags = site.Union(flags, formula.Named(mask));
            }

            if(mask.Equals(flags))
            {
                break;
            }
        }

        while(true)
        {
            var turned = BigInteger.Zero;
            foreach(var formula in pass.Written)
            {
                turned = site.Union(turned, formula.Turned(flags, formula.Named(flags)));
            }

            var remaining = site.Intersection(flags, turned);
            if(remaining.Equals(flags))
            {
                return flags;
            }

            flags = remaining;
        }
    }

    private static BigInteger Width(IPackedEnumSite site, int cursor, BigInteger flags)
    {
        if(site.BackingWidth is int backing)
        {
            return new BigInteger(backing);
        }

        if(site.Length is BigInteger length)
        {
            return BigInteger.Multiply(length, new BigInteger(8));
        }

        var minimum = Math.Max(1, cursor);
        if(flags.GetBitLength() > minimum)
        {
            return new BigInteger(flags.GetBitLength());
        }

        return new BigInteger(minimum);
    }

    public static int Storage(BigInteger width)
    {
        if(width.CompareTo(new BigInteger(8)) <= 0)
        {
            return 8;
        }

        if(width.CompareTo(new BigInteger(16)) <= 0)
        {
            return 16;
        }

        if(width.CompareTo(new BigInteger(32)) <= 0)
        {
            return 32;
        }

        return 64;
    }

    public static bool CanBox(BigInteger width, BigInteger bits)
    {
        return width.Sign > 0 && width.CompareTo(new BigInteger(64)) <= 0 && bits.Sign >= 0
            && width.CompareTo(new BigInteger(bits.GetBitLength())) >= 0;
    }

    private static BigInteger? Integral(IPackedEnumSite site, BigInteger bits, BigInteger width)
    {
        if(!CanBox(width, bits))
        {
            return null;
        }

        var size = site.Narrow(width);
        if(site.Signed && bits.CompareTo(site.Bit(size - 1)) >= 0)
        {
            return BigInteger.Subtract(bits, site.Bit(size));
        }

        return bits;
    }
}