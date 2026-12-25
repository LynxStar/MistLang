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
public struct Header : System.IEquatable<Header>
{
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, Size = 2, Pack = 1)]
    private struct ǀPackedBuffer0 { public byte First; }
    private ǀPackedBuffer0 ǀPackedBits0;
    private static int ǀPackedCodec0Read(in byte first, long offset, bool natural = false)
    {
        return natural ? unchecked((int)Mist.Backends.CSharpTranspiler.Runtime.PackedBits.Read(in first, offset, 4)) : unchecked((int)Mist.Backends.CSharpTranspiler.Runtime.PackedBits.Read(in first, offset, 4));
    }
    private static void ǀPackedCodec0Write(ref byte first, long offset, int value)
    {
        var bits = unchecked((ulong)value);
        Mist.Backends.CSharpTranspiler.Runtime.PackedBits.Write(ref first, offset, 4, bits);
    }
    private static bool ǀPackedCodec0Equal(int left, int right) => left == right;
    private static int ǀPackedCodec0Hash(int value)
    {
        return value.GetHashCode();
    }
    private static ulong ǀPackedCodec0Number(int value) => (unchecked((ulong)value) & 0x0FUL);
    private static bool ǀPackedCodec0Valid(ulong number, int offset)
    {
        var bits = (number >> offset) & 0x0FUL;
        System.Span<byte> buffer = stackalloc byte[8];
        Mist.Backends.CSharpTranspiler.Runtime.PackedBits.Write(ref buffer[0], 0, 64, number >> offset);
        var value = ǀPackedCodec0Read(in buffer[0], 0, true);
        return ((bits >= 0x0UL && bits <= 0x0FUL)) && (value is >= 0 and < 16);
    }
    internal static readonly Mist.Backends.CSharpTranspiler.Runtime.PackedAccess.Slot<Header, int> ǀPackedAccess_7_Version = new Mist.Backends.CSharpTranspiler.Runtime.PackedAccess.Slot<Header, int>(
    static (ref Header value) => ǀPackedCodec0Read(in value.ǀPackedBits0.First, 0),
    static (ref Header value, int part) => ǀPackedCodec0Write(ref Unsafe.AsRef(in value.ǀPackedBits0.First), 0, part));
    private static PackedHeader.Kind ǀPackedCodec1Read(in byte first, long offset, bool natural = false)
    {
        return natural ? (Mist.Backends.CSharpTranspiler.Runtime.PackedBits.Read(in first, offset, 3) switch { 0x0UL => PackedHeader.Kind.Data, 0x1UL => PackedHeader.Kind.Ack, 0x2UL => PackedHeader.Kind.Nack, 0x3UL => PackedHeader.Kind.Ping, 0x4UL => PackedHeader.Kind.Pong, _ => PackedHeader.Kind.Data }) : (Mist.Backends.CSharpTranspiler.Runtime.PackedBits.Read(in first, offset, 3) switch { 0x0UL => PackedHeader.Kind.Data, 0x1UL => PackedHeader.Kind.Ack, 0x2UL => PackedHeader.Kind.Nack, 0x3UL => PackedHeader.Kind.Ping, 0x4UL => PackedHeader.Kind.Pong, _ => PackedHeader.Kind.Data });
    }
    private static void ǀPackedCodec1Write(ref byte first, long offset, PackedHeader.Kind value)
    {
        var bits = (unchecked((ulong)value) switch { 0x0UL => 0x0UL, 0x1UL => 0x1UL, 0x2UL => 0x2UL, 0x3UL => 0x3UL, 0x4UL => 0x4UL, _ => throw new System.InvalidOperationException() });
        Mist.Backends.CSharpTranspiler.Runtime.PackedBits.Write(ref first, offset, 3, bits);
    }
    private static bool ǀPackedCodec1Equal(PackedHeader.Kind left, PackedHeader.Kind right) => left == right;
    private static int ǀPackedCodec1Hash(PackedHeader.Kind value)
    {
        return value.GetHashCode();
    }
    private static ulong ǀPackedCodec1Number(PackedHeader.Kind value) => ((unchecked((ulong)value) switch { 0x0UL => 0x0UL, 0x1UL => 0x1UL, 0x2UL => 0x2UL, 0x3UL => 0x3UL, 0x4UL => 0x4UL, _ => throw new System.InvalidOperationException() }) & 0x7UL);
    private static bool ǀPackedCodec1Valid(ulong number, int offset)
    {
        var bits = (number >> offset) & 0x7UL;
        return (bits == 0x0UL || bits == 0x1UL || bits == 0x2UL || bits == 0x3UL || bits == 0x4UL);
    }
    internal static readonly Mist.Backends.CSharpTranspiler.Runtime.PackedAccess.Slot<Header, PackedHeader.Kind> ǀPackedAccess_4_Kind = new Mist.Backends.CSharpTranspiler.Runtime.PackedAccess.Slot<Header, PackedHeader.Kind>(
    static (ref Header value) => ǀPackedCodec1Read(in value.ǀPackedBits0.First, 5),
    static (ref Header value, PackedHeader.Kind part) => ǀPackedCodec1Write(ref Unsafe.AsRef(in value.ǀPackedBits0.First), 5, part));
    private static byte ǀPackedCodec2Read(in byte first, long offset, bool natural = false)
    {
        return natural ? unchecked((byte)Mist.Backends.CSharpTranspiler.Runtime.PackedBits.Read(in first, offset, 8)) : unchecked((byte)Mist.Backends.CSharpTranspiler.Runtime.PackedBits.Read(in first, offset, 8));
    }
    private static void ǀPackedCodec2Write(ref byte first, long offset, byte value)
    {
        var bits = unchecked((ulong)value);
        Mist.Backends.CSharpTranspiler.Runtime.PackedBits.Write(ref first, offset, 8, bits);
    }
    private static bool ǀPackedCodec2Equal(byte left, byte right) => left == right;
    private static int ǀPackedCodec2Hash(byte value)
    {
        return value.GetHashCode();
    }
    private static ulong ǀPackedCodec2Number(byte value) => (unchecked((ulong)value) & 0x0FFUL);
    private static bool ǀPackedCodec2Valid(ulong number, int offset)
    {
        var bits = (number >> offset) & 0x0FFUL;
        return true;
    }
    internal static readonly Mist.Backends.CSharpTranspiler.Runtime.PackedAccess.Slot<Header, byte> ǀPackedAccess_6_Length = new Mist.Backends.CSharpTranspiler.Runtime.PackedAccess.Slot<Header, byte>(
    static (ref Header value) => ǀPackedCodec2Read(in value.ǀPackedBits0.First, 8),
    static (ref Header value, byte part) => ǀPackedCodec2Write(ref Unsafe.AsRef(in value.ǀPackedBits0.First), 8, part));
    internal static PackedHeader.Header ǀPackedCodecRead(in byte first, long offset, bool natural = false)
    {
        var value = default(PackedHeader.Header);
        value.Version = ǀPackedCodec0Read(in first, offset + 0, natural);
        value.Kind = ǀPackedCodec1Read(in first, offset + 5, natural);
        value.Length = ǀPackedCodec2Read(in first, offset + 8, natural);
        return value;
    }
    internal static void ǀPackedCodecWrite(ref byte first, long offset, PackedHeader.Header value)
    {
        ǀPackedCodec0Write(ref first, offset + 0, value.Version);
        ǀPackedCodec1Write(ref first, offset + 5, value.Kind);
        ǀPackedCodec2Write(ref first, offset + 8, value.Length);
    }
    internal static bool ǀPackedCodecEqual(PackedHeader.Header left, PackedHeader.Header right) => ǀPackedCodec0Equal(left.Version, right.Version) && ǀPackedCodec1Equal(left.Kind, right.Kind) && ǀPackedCodec2Equal(left.Length, right.Length);
    internal static int ǀPackedCodecHash(PackedHeader.Header value)
    {
        var hash = new System.HashCode();
        hash.Add(ǀPackedCodec0Hash(value.Version));
        hash.Add(ǀPackedCodec1Hash(value.Kind));
        hash.Add(ǀPackedCodec2Hash(value.Length));
        return hash.ToHashCode();
    }
    internal static ulong ǀPackedCodecNumber(PackedHeader.Header value) => (ǀPackedCodec0Number(value.Version) << 0) | (ǀPackedCodec1Number(value.Kind) << 5) | (ǀPackedCodec2Number(value.Length) << 8);
    internal static bool ǀPackedCodecValid(ulong number, int offset)
    {
        return ǀPackedCodec0Valid(number, offset + 0) && ǀPackedCodec1Valid(number, offset + 5) && ǀPackedCodec2Valid(number, offset + 8);
    }
    public readonly ulong ǀPackedNumber() => ǀPackedCodecNumber(this);
    public static Header? ǀPackedFrom(ulong number)
    {
        if(number >> 16 != 0 || !ǀPackedCodecValid(number, 0)) return null;
        System.Span<byte> bytes = stackalloc byte[8];
        Mist.Backends.CSharpTranspiler.Runtime.PackedBits.Write(ref bytes[0], 0, 64, number);
        return ǀPackedCodecRead(in bytes[0], 0, true);
    }
    public static bool operator ==(Header left, Header right) => ǀPackedCodecEqual(left, right);
    public static bool operator !=(Header left, Header right) => !(left == right);
    public override readonly bool Equals(object? other) => other is Header same && this == same;
    readonly bool System.IEquatable<Header>.Equals(Header other) => this == other;
    public readonly bool Equals(Header other) => this == other;
    public override readonly int GetHashCode() => ǀPackedCodecHash(this);
    public int Version
    {
        readonly get => unchecked((int)(((ulong)(Unsafe.AsRef(in ǀPackedBits0.First) >> 0) & 0xFUL)));
        set
        {
            var bits = unchecked((ulong)value);
            Unsafe.AsRef(in ǀPackedBits0.First) = (byte)(((ulong)Unsafe.AsRef(in ǀPackedBits0.First) & 240UL) | (((bits >> 0) << 0) & 15UL));
        }
    }
    public PackedHeader.Kind Kind
    {
        readonly get => ((((ulong)(Unsafe.AsRef(in ǀPackedBits0.First) >> 5) & 0x7UL)) switch { 0x0UL => PackedHeader.Kind.Data, 0x1UL => PackedHeader.Kind.Ack, 0x2UL => PackedHeader.Kind.Nack, 0x3UL => PackedHeader.Kind.Ping, 0x4UL => PackedHeader.Kind.Pong, _ => PackedHeader.Kind.Data });
        set
        {
            var bits = (unchecked((ulong)value) switch { 0x0UL => 0x0UL, 0x1UL => 0x1UL, 0x2UL => 0x2UL, 0x3UL => 0x3UL, 0x4UL => 0x4UL, _ => throw new System.InvalidOperationException() });
            Unsafe.AsRef(in ǀPackedBits0.First) = (byte)(((ulong)Unsafe.AsRef(in ǀPackedBits0.First) & 31UL) | (((bits >> 0) << 5) & 224UL));
        }
    }
    public byte Length
    {
        readonly get => unchecked((byte)(((ulong)(Unsafe.Add(ref Unsafe.AsRef(in ǀPackedBits0.First), (nint)1) >> 0) & 0xFFUL)));
        set
        {
            var bits = unchecked((ulong)value);
            Unsafe.Add(ref Unsafe.AsRef(in ǀPackedBits0.First), (nint)1) = (byte)(((ulong)Unsafe.Add(ref Unsafe.AsRef(in ǀPackedBits0.First), (nint)1) & 0UL) | (((bits >> 0) << 0) & 255UL));
        }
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
        PackedHeader.Header header = new PackedHeader.Header() { Version = 3, Kind = PackedHeader.Kind.Ping, Length = 42 };
        ushort word = unchecked((ushort)(header).ǀPackedNumber());
        System.Console.WriteLine(System.FormattableString.Invariant($"{Unsafe.SizeOf<PackedHeader.Header>()} bytes: {word}"));
        PackedHeader.Header? read = PackedHeader.Header.ǀPackedFrom(unchecked((ulong)(word)) & 0xFFFFUL);
        {
            if (read is PackedHeader.Header h)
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
