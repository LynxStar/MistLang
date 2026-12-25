using Standard;
using System.Runtime.CompilerServices;

namespace PackedHeader;

public enum Kind : byte
{
    Data = 0,
    Ack = 1,
    Nack = 2,
    Ping = 3,
    Pong = 4,
}

[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
public struct Header
{
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, Size = 2, Pack = 1)]
    private struct ǀPackedBuffer0 { public byte First; }
    private ǀPackedBuffer0 ǀPackedBits0;
    private static readonly Mist.Backends.CSharpTranspiler.Runtime.MistPacked.Shape ǀPackedShape0_0 = new Mist.Backends.CSharpTranspiler.Runtime.MistPacked.Shape("integer", 4, false, "0", new Mist.Backends.CSharpTranspiler.Runtime.MistPacked.Part[] {  }, new Mist.Backends.CSharpTranspiler.Runtime.MistPacked.Variant[] {  }, new Mist.Backends.CSharpTranspiler.Runtime.MistPacked.Range[] { new Mist.Backends.CSharpTranspiler.Runtime.MistPacked.Range("0", "15") }, packedValue => (((int)packedValue) is >= 0 and < 16), typeof(int));
    private static readonly Mist.Backends.CSharpTranspiler.Runtime.MistPacked.Shape ǀPackedShape0_1 = new Mist.Backends.CSharpTranspiler.Runtime.MistPacked.Shape("enum", 3, false, "0", new Mist.Backends.CSharpTranspiler.Runtime.MistPacked.Part[] {  }, new Mist.Backends.CSharpTranspiler.Runtime.MistPacked.Variant[] { new Mist.Backends.CSharpTranspiler.Runtime.MistPacked.Variant("Data", "0"), new Mist.Backends.CSharpTranspiler.Runtime.MistPacked.Variant("Ack", "1"), new Mist.Backends.CSharpTranspiler.Runtime.MistPacked.Variant("Nack", "2"), new Mist.Backends.CSharpTranspiler.Runtime.MistPacked.Variant("Ping", "3"), new Mist.Backends.CSharpTranspiler.Runtime.MistPacked.Variant("Pong", "4") }, new Mist.Backends.CSharpTranspiler.Runtime.MistPacked.Range[] {  });
    private static readonly Mist.Backends.CSharpTranspiler.Runtime.MistPacked.Shape ǀPackedShape0_2 = new Mist.Backends.CSharpTranspiler.Runtime.MistPacked.Shape("integer", 8, false, "0", new Mist.Backends.CSharpTranspiler.Runtime.MistPacked.Part[] {  }, new Mist.Backends.CSharpTranspiler.Runtime.MistPacked.Variant[] {  }, new Mist.Backends.CSharpTranspiler.Runtime.MistPacked.Range[] {  });
    private static readonly Mist.Backends.CSharpTranspiler.Runtime.MistPacked.Shape ǀPackedShape = new Mist.Backends.CSharpTranspiler.Runtime.MistPacked.Shape("struct", 16, false, "0", new Mist.Backends.CSharpTranspiler.Runtime.MistPacked.Part[] { new Mist.Backends.CSharpTranspiler.Runtime.MistPacked.Part("Version", 0, new Mist.Backends.CSharpTranspiler.Runtime.MistPacked.Shape("integer", 4, false, "0", new Mist.Backends.CSharpTranspiler.Runtime.MistPacked.Part[] {  }, new Mist.Backends.CSharpTranspiler.Runtime.MistPacked.Variant[] {  }, new Mist.Backends.CSharpTranspiler.Runtime.MistPacked.Range[] { new Mist.Backends.CSharpTranspiler.Runtime.MistPacked.Range("0", "15") }, packedValue => (((int)packedValue) is >= 0 and < 16), typeof(int))), new Mist.Backends.CSharpTranspiler.Runtime.MistPacked.Part("Kind", 5, new Mist.Backends.CSharpTranspiler.Runtime.MistPacked.Shape("enum", 3, false, "0", new Mist.Backends.CSharpTranspiler.Runtime.MistPacked.Part[] {  }, new Mist.Backends.CSharpTranspiler.Runtime.MistPacked.Variant[] { new Mist.Backends.CSharpTranspiler.Runtime.MistPacked.Variant("Data", "0"), new Mist.Backends.CSharpTranspiler.Runtime.MistPacked.Variant("Ack", "1"), new Mist.Backends.CSharpTranspiler.Runtime.MistPacked.Variant("Nack", "2"), new Mist.Backends.CSharpTranspiler.Runtime.MistPacked.Variant("Ping", "3"), new Mist.Backends.CSharpTranspiler.Runtime.MistPacked.Variant("Pong", "4") }, new Mist.Backends.CSharpTranspiler.Runtime.MistPacked.Range[] {  })), new Mist.Backends.CSharpTranspiler.Runtime.MistPacked.Part("Length", 8, new Mist.Backends.CSharpTranspiler.Runtime.MistPacked.Shape("integer", 8, false, "0", new Mist.Backends.CSharpTranspiler.Runtime.MistPacked.Part[] {  }, new Mist.Backends.CSharpTranspiler.Runtime.MistPacked.Variant[] {  }, new Mist.Backends.CSharpTranspiler.Runtime.MistPacked.Range[] {  })) }, new Mist.Backends.CSharpTranspiler.Runtime.MistPacked.Variant[] {  }, new Mist.Backends.CSharpTranspiler.Runtime.MistPacked.Range[] {  });
    public readonly ulong ǀPackedNumber() => Mist.Backends.CSharpTranspiler.Runtime.MistPacked.Number(this, ǀPackedShape);
    public static Header? ǀPackedFrom(ulong number) => Mist.Backends.CSharpTranspiler.Runtime.MistPacked.From<Header>(number, ǀPackedShape);
    public static bool operator ==(Header left, Header right) => Mist.Backends.CSharpTranspiler.Runtime.MistPacked.Equal(left, right, ǀPackedShape);
    public static bool operator !=(Header left, Header right) => !(left == right);
    public override readonly bool Equals(object? other) => other is Header same && this == same;
    public override readonly int GetHashCode() => Mist.Backends.CSharpTranspiler.Runtime.MistPacked.Hash(this, ǀPackedShape);
    public int Version
    {
        readonly get => Mist.Backends.CSharpTranspiler.Runtime.MistPacked.Read<int>(in ǀPackedBits0.First, 2, 0, ǀPackedShape0_0);
        set => Mist.Backends.CSharpTranspiler.Runtime.MistPacked.Write(ref Unsafe.AsRef(in ǀPackedBits0.First), 2, 0, ǀPackedShape0_0, value);
    }
    public PackedHeader.Kind Kind
    {
        readonly get => Mist.Backends.CSharpTranspiler.Runtime.MistPacked.Read<PackedHeader.Kind>(in ǀPackedBits0.First, 2, 5, ǀPackedShape0_1);
        set => Mist.Backends.CSharpTranspiler.Runtime.MistPacked.Write(ref Unsafe.AsRef(in ǀPackedBits0.First), 2, 5, ǀPackedShape0_1, value);
    }
    public byte Length
    {
        readonly get => Mist.Backends.CSharpTranspiler.Runtime.MistPacked.Read<byte>(in ǀPackedBits0.First, 2, 8, ǀPackedShape0_2);
        set => Mist.Backends.CSharpTranspiler.Runtime.MistPacked.Write(ref Unsafe.AsRef(in ǀPackedBits0.First), 2, 8, ǀPackedShape0_2, value);
    }

    private Header(int p0, PackedHeader.Kind p1, byte p2, Mist.Emission.CSharp.__StructInit marker)
    {
        this.Version = p0;
        this.Kind = p1;
        this.Length = p2;
    }

    internal static Header __FromParts(int p0, PackedHeader.Kind p1, byte p2, Mist.Emission.CSharp.__StructInit marker)
    {
        return new Header(p0, p1, p2, default(Mist.Emission.CSharp.__StructInit));
    }

    public Header()
    {
    }

    public static Header __CreateDefault()
    {
        return new Header();
    }
}

public class Program
{
    public static void Main()
    {
        Header header = new Header() { Version = 3, Kind = PackedHeader.Kind.Ping, Length = 42 };
        ushort word = unchecked((ushort)(header).ǀPackedNumber());
        System.Console.WriteLine(System.FormattableString.Invariant($"{Unsafe.SizeOf<Header>()} bytes: {word}"));
        Header? read = Header.ǀPackedFrom(unchecked((ulong)(word)) & 0xFFFFUL);
        {
            if (read is Header h)
            {
                h.Length = 200;
                System.Console.WriteLine(unchecked((ushort)(h).ǀPackedNumber()).ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
        }
    }

    public Program()
    {
    }

    public static Program __CreateDefault()
    {
        return new Program();
    }
}
