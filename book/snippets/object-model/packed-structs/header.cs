#nullable enable annotations
using Console = System.Console;
namespace PackedHeader;
public class Program
{
    public static void Main()
    {
        Header t1 = new Header();
        Kind t2 = Kind.Data;
        t1.Kind = t2;
        Header t3 = t1;
        int t4 = ((int)3);
        t3.Version = t4;
        Kind t5 = Kind.Ping;
        t3.Kind = t5;
        byte t6 = unchecked((byte)42);
        t3.Length = t6;
        Header header = t3;
        ushort word = ((ushort)header.__ToNumber());
        string t8 = MistText.Format(System.Runtime.CompilerServices.Unsafe.SizeOf<Header>());
        string t9 = MistText.Format(word);
        Console.WriteLine(((t8 + " bytes: ") + t9));
        System.ValueTuple<bool, Header> read = Header.__FromNumber((((ulong)word) & 65535UL));
        Header h = default(Header);
        {
            System.ValueTuple<bool, Header> t12 = read;
            bool t13 = t12.Item1;
            if (t13)
            {
                h = t12.Item2;
                byte t15 = unchecked((byte)200);
                h.Length = t15;
                Console.WriteLine(MistText.Format(((object)((ushort)h.__ToNumber()))));
            }
        }
    }
}

#nullable enable annotations
namespace PackedHeader;
public enum Kind : byte
{
    Data = 0,
    Ack = 1,
    Nack = 2,
    Ping = 3,
    Pong = 4,
}

#nullable enable annotations
namespace PackedHeader;
[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Explicit, Size = 2, Pack = 1)]
public struct Header : System.IEquatable<Header>
{
    [System.Runtime.InteropServices.FieldOffset(0)]
    private byte __packed0_0;
    [System.Runtime.InteropServices.FieldOffset(1)]
    private byte __packed0_1;
    public Header()
    {
        this.Kind = PackedHeader.Kind.Data;
    }
    public int Version
    {
        get
        {
            int result = default(int);
            result = ((int)((ulong)(this.__packed0_0 & 15)));
            return result;
        }
        set
        {
            ulong bits = ((ulong)value);
            this.__packed0_0 = ((byte)((this.__packed0_0 & 240) | (((byte)bits) & 15)));
        }
    }
    public Kind Kind
    {
        get
        {
            Kind result = default(Kind);
            result = ((Kind)(((ulong)(this.__packed0_0 & 224)) >> 5));
            return result;
        }
        set
        {
            ulong bits = ((ulong)value);
            this.__packed0_0 = ((byte)((this.__packed0_0 & 31) | (((byte)(bits << 5)) & 224)));
        }
    }
    public byte Length
    {
        get
        {
            byte result = default(byte);
            result = ((byte)((ulong)(this.__packed0_1 & 255)));
            return result;
        }
        set
        {
            ulong bits = ((ulong)value);
            this.__packed0_1 = ((byte)((this.__packed0_1 & 0) | (((byte)bits) & 255)));
        }
    }
    public bool Equals(Header other)
    {
        return ((object.Equals(this.Version, other.Version) && object.Equals(this.Kind, other.Kind)) && object.Equals(this.Length, other.Length));
    }
    public override bool Equals(object? other)
    {
        return ((other is Header) && this.Equals(((Header)other)));
    }
    public override int GetHashCode()
    {
        System.HashCode hash = default(System.HashCode);
        hash.Add(this.Version);
        hash.Add(this.Kind);
        hash.Add(this.Length);
        return hash.ToHashCode();
    }
    internal ulong __ToNumber()
    {
        return ((0UL ^ ((ulong)this.__packed0_0)) ^ (((ulong)this.__packed0_1) << 8));
    }
    internal static System.ValueTuple<bool, Header> __FromNumber(ulong number)
    {
        Header result = default(Header);
        result.__packed0_0 = ((byte)((number & 239UL) ^ 0UL));
        result.__packed0_1 = ((byte)(((number >> 8) & 255UL) ^ 0UL));
        return ((((number <= 65535UL) && ((result.Version >= 0) && (result.Version <= 15))) && (((((((number >> 5) & 7UL) == 0UL) || (((number >> 5) & 7UL) == 1UL)) || (((number >> 5) & 7UL) == 2UL)) || (((number >> 5) & 7UL) == 3UL)) || (((number >> 5) & 7UL) == 4UL))) ? new System.ValueTuple<bool, Header>(true, result) : default(System.ValueTuple<bool, Header>));
    }
}
