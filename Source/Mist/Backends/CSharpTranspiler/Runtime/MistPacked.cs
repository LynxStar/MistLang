namespace Mist.Backends.CSharpTranspiler.Runtime;

internal static class MistPacked
{
    internal sealed record Part(string Name, long Offset, Shape Shape);
    internal sealed record Variant(string Name, string Number);
    internal sealed record Range(string Low, string High);
    internal sealed record Shape(string Kind, long Bits, bool Signed, string Zero, Part[] Parts, Variant[] Variants, Range[] Ranges, Func<object, bool>? Test = null, Type? ValueType = null);

    internal sealed record Slot(string[] Path, Shape? Region = null, long Offset = 0, int Length = 0)
    {
        internal Slot Within(string[] path)
        {
            var (shape, offset) = (Region!, Offset);
            foreach(var name in path)
            {
                var part = Array.Find(shape.Parts, candidate => candidate.Name == name)!;
                (shape, offset) = (part.Shape, offset + part.Offset);
            }

            return this with { Region = shape, Offset = offset };
        }
    }

    private static System.Numerics.BigInteger Mask(int bits)
    {
        return (System.Numerics.BigInteger.One << bits) - 1;
    }

    internal static T Read<T>(in byte first, int length, long offset, Shape shape)
    {
        var bytes = System.Runtime.InteropServices.MemoryMarshal.CreateReadOnlySpan(ref System.Runtime.CompilerServices.Unsafe.AsRef(in first), length);
        return (T)Read(typeof(T), bytes, offset, shape);
    }

    internal static void Write<T>(ref byte first, int length, long offset, Shape shape, T value)
    {
        var bytes = System.Runtime.InteropServices.MemoryMarshal.CreateSpan(ref first, length);
        Write(typeof(T), bytes, offset, shape, value!);
    }

    private static System.Numerics.BigInteger Get(ReadOnlySpan<byte> bytes, long offset, long width)
    {
        var result = System.Numerics.BigInteger.Zero;
        for(var i = 0L; i < width; i++)
        {
            if((bytes[(int)((offset + i) / 8)] & (1 << (int)((offset + i) % 8))) != 0)
            {
                result |= System.Numerics.BigInteger.One << (int)i;
            }
        }

        return result;
    }

    private static void Put(Span<byte> bytes, long offset, long width, System.Numerics.BigInteger value)
    {
        for(var i = 0L; i < width; i++)
        {
            var bit = (byte)(1 << (int)((offset + i) % 8));
            var index = (int)((offset + i) / 8);
            bytes[index] = (value & (System.Numerics.BigInteger.One << (int)i)) == 0 ? (byte)(bytes[index] & ~bit) : (byte)(bytes[index] | bit);
        }
    }

    private static System.Reflection.MemberInfo Member(Type type, string name)
    {
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
        return (System.Reflection.MemberInfo?)type.GetField(name, flags) ?? type.GetField("<" + name + ">k__BackingField", flags)
            ?? (System.Reflection.MemberInfo?)type.GetProperty(name, flags) ?? throw new MissingFieldException(type.FullName, name);
    }

    private static Type MemberType(System.Reflection.MemberInfo member)
    {
        return member is System.Reflection.FieldInfo field ? field.FieldType : ((System.Reflection.PropertyInfo)member).PropertyType;
    }

    private static object GetMember(System.Reflection.MemberInfo member, object value)
    {
        return member is System.Reflection.FieldInfo field ? field.GetValue(value)! : ((System.Reflection.PropertyInfo)member).GetValue(value)!;
    }

    private static void SetMember(System.Reflection.MemberInfo member, object value, object part)
    {
        if(member is System.Reflection.FieldInfo field)
        {
            field.SetValue(value, part);
        }
        else
        {
            ((System.Reflection.PropertyInfo)member).SetValue(value, part);
        }
    }

    private static object VariantValue(Type type, string name)
    {
        return type.GetField(name, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)!.GetValue(null)!;
    }

    private static bool SameVariant(Type type, object left, object right)
    {
        var position = type.GetProperty("numberλ", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        return position is null ? Equals(left, right) : Equals(position.GetValue(left), position.GetValue(right));
    }

    private static object Read(Type type, ReadOnlySpan<byte> bytes, long offset, Shape shape)
    {
        if(shape.Kind == "struct")
        {
            var value = System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(type);
            foreach(var part in shape.Parts)
            {
                var member = Member(type, part.Name);
                SetMember(member, value, Read(MemberType(member), bytes, offset + part.Offset, part.Shape));
            }

            return value;
        }

        var bits = Get(bytes, offset, shape.Bits) ^ System.Numerics.BigInteger.Parse(shape.Zero, System.Globalization.CultureInfo.InvariantCulture);
        var number = shape.Signed && (bits & (System.Numerics.BigInteger.One << (int)(shape.Bits - 1))) != 0 ? bits - (System.Numerics.BigInteger.One << (int)shape.Bits) : bits;
        if(shape.Kind == "enum")
        {
            foreach(var variant in shape.Variants)
            {
                if(number == System.Numerics.BigInteger.Parse(variant.Number, System.Globalization.CultureInfo.InvariantCulture))
                {
                    return VariantValue(type, variant.Name);
                }
            }

            return VariantValue(type, shape.Variants[0].Name);
        }

        return shape.Kind switch
        {
            "bool" => bits != 0,
            "float" => BitConverter.Int32BitsToSingle(unchecked((int)(uint)bits)),
            "double" => BitConverter.Int64BitsToDouble(unchecked((long)(ulong)bits)),
            "decimal" => new decimal(new[] { unchecked((int)(uint)(bits & uint.MaxValue)), unchecked((int)(uint)((bits >> 32) & uint.MaxValue)), unchecked((int)(uint)((bits >> 64) & uint.MaxValue)), unchecked((int)(uint)((bits >> 96) & uint.MaxValue)) }),
            _ when type == typeof(char) => (char)(ushort)number,
            _ when type == typeof(ulong) => (ulong)number,
            _ when type == typeof(uint) => (uint)number,
            _ when type == typeof(ushort) => (ushort)number,
            _ when type == typeof(byte) => (byte)number,
            _ when type == typeof(long) => (long)number,
            _ when type == typeof(int) => (int)number,
            _ when type == typeof(short) => (short)number,
            _ when type == typeof(sbyte) => (sbyte)number,
            _ => throw new InvalidOperationException(type.FullName)
        };
    }

    private static void Write(Type type, Span<byte> bytes, long offset, Shape shape, object value)
    {
        if(shape.Kind == "struct")
        {
            foreach(var part in shape.Parts)
            {
                var member = Member(type, part.Name);
                Write(MemberType(member), bytes, offset + part.Offset, part.Shape, GetMember(member, value));
            }

            return;
        }

        System.Numerics.BigInteger number;
        if(shape.Kind == "enum")
        {
            var variant = Array.Find(shape.Variants, candidate => SameVariant(type, value, VariantValue(type, candidate.Name)))!;
            number = System.Numerics.BigInteger.Parse(variant.Number, System.Globalization.CultureInfo.InvariantCulture);
        }
        else if(shape.Kind == "decimal")
        {
            number = 0;
            var words = decimal.GetBits((decimal)value);
            for(var i = 0; i < words.Length; i++)
            {
                number |= (System.Numerics.BigInteger)unchecked((uint)words[i]) << (32 * i);
            }
        }
        else
        {
            number = shape.Kind switch
            {
                "bool" => (bool)value ? 1 : 0,
                "float" => unchecked((uint)BitConverter.SingleToInt32Bits((float)value)),
                "double" => unchecked((ulong)BitConverter.DoubleToInt64Bits((double)value)),
                _ when value is char character => character,
                _ when value is ulong unsigned => unsigned,
                _ => Convert.ToInt64(value, System.Globalization.CultureInfo.InvariantCulture)
            };
        }

        Put(bytes, offset, shape.Bits, (number & Mask((int)shape.Bits)) ^ System.Numerics.BigInteger.Parse(shape.Zero, System.Globalization.CultureInfo.InvariantCulture));
    }

    private static object PutPath(object owner, string[] path, int index, object value)
    {
        var member = Member(owner.GetType(), path[index]);
        var part = index + 1 == path.Length ? value : PutPath(GetMember(member, owner), path, index + 1, value);
        SetMember(member, owner, part);
        return owner;
    }

    private static object GetPath(object owner, string[] path)
    {
        foreach(var name in path)
        {
            owner = GetMember(Member(owner.GetType(), name), owner);
        }

        return owner;
    }

    internal static TValue Set<T, TValue>(ref T owner, Slot slot, TValue value)
    {
        WriteSlot(ref owner, slot, value);
        return value;
    }

    internal static TValue Get<T, TValue>(ref T owner, Slot slot)
    {
        return ReadSlot<T, TValue>(ref owner, slot);
    }

    internal static void Swap<TLeft, TRight, TValue>(ref TLeft left, Slot? leftSlot, ref TRight right, Slot? rightSlot)
    {
        var first = ReadSlot<TLeft, TValue>(ref left, leftSlot);
        var second = ReadSlot<TRight, TValue>(ref right, rightSlot);
        WriteSlot(ref left, leftSlot, second);
        WriteSlot(ref right, rightSlot, first);
    }

    internal static TValue Replace<T, TValue>(TValue value, ref T owner, Slot slot)
    {
        var old = ReadSlot<T, TValue>(ref owner, slot);
        WriteSlot(ref owner, slot, value);
        return old;
    }

    private static TValue ReadSlot<T, TValue>(ref T owner, Slot? slot)
    {
        return slot is null ? (TValue)(object)owner!
            : slot.Region is null ? (TValue)GetPath(owner!, slot.Path)
            : Read<TValue>(in System.Runtime.CompilerServices.Unsafe.As<T, byte>(ref owner), slot.Length, slot.Offset, slot.Region);
    }

    private static void WriteSlot<T, TValue>(ref T owner, Slot? slot, TValue value)
    {
        if(slot?.Region is not null)
        {
            Write(ref System.Runtime.CompilerServices.Unsafe.As<T, byte>(ref owner), slot.Length, slot.Offset, slot.Region, value);
            return;
        }

        // Re-read the containing value at each store because both operands can share its bytes.
        owner = slot is null ? (T)(object)value! : (T)PutPath(owner!, slot.Path, 0, value!);
    }

    internal static ulong Number<T>(T value, Shape shape)
    {
        var bytes = new byte[(shape.Bits + 7) / 8];
        Write(typeof(T), bytes, 0, shape, value!);
        Natural(bytes, 0, shape);
        return (ulong)new System.Numerics.BigInteger(bytes, isUnsigned: true, isBigEndian: false);
    }

    private static void Natural(Span<byte> bytes, long offset, Shape shape)
    {
        if(shape.Kind == "struct")
        {
            foreach(var part in shape.Parts)
            {
                Natural(bytes, offset + part.Offset, part.Shape);
            }
        }
        else
        {
            Put(bytes, offset, shape.Bits, Get(bytes, offset, shape.Bits) ^ System.Numerics.BigInteger.Parse(shape.Zero, System.Globalization.CultureInfo.InvariantCulture));
        }
    }

    private static bool Valid(ReadOnlySpan<byte> bytes, long offset, Shape shape)
    {
        if(shape.Kind == "struct")
        {
            foreach(var part in shape.Parts)
            {
                if(!Valid(bytes, offset + part.Offset, part.Shape))
                {
                    return false;
                }
            }
        }
        else
        {
            var bits = Get(bytes, offset, shape.Bits);
            var number = shape.Signed && (bits & (System.Numerics.BigInteger.One << (int)(shape.Bits - 1))) != 0 ? bits - (System.Numerics.BigInteger.One << (int)shape.Bits) : bits;
            if(shape.Kind == "enum" && !Array.Exists(shape.Variants, variant => number == System.Numerics.BigInteger.Parse(variant.Number, System.Globalization.CultureInfo.InvariantCulture)))
            {
                return false;
            }

            if((shape.Kind == "decimal" && ((bits >> 96) & 0x7F00FFFF) != 0) || (shape.Kind == "decimal" && ((bits >> 112) & 255) > 28))
            {
                return false;
            }

            if(shape.Ranges.Length > 0 && !Array.Exists(shape.Ranges, range => number >= System.Numerics.BigInteger.Parse(range.Low, System.Globalization.CultureInfo.InvariantCulture) && number <= System.Numerics.BigInteger.Parse(range.High, System.Globalization.CultureInfo.InvariantCulture)))
            {
                return false;
            }
        }

        if(shape.Test is not null)
        {
            var stored = new byte[(shape.Bits + 7) / 8];
            Put(stored, 0, shape.Bits, Get(bytes, offset, shape.Bits));
            Natural(stored, 0, shape);
            return shape.Test(Read(shape.ValueType!, stored, 0, shape));
        }

        return true;
    }

    internal static T? From<T>(ulong number, Shape shape) where T : struct
    {
        if(shape.Bits < 64 && number >> (int)shape.Bits != 0)
        {
            return null;
        }

        var bytes = new byte[8];
        Put(bytes, 0, 64, number);
        if(!Valid(bytes, 0, shape))
        {
            return null;
        }

        Natural(bytes, 0, shape);
        return (T)Read(typeof(T), bytes, 0, shape);
    }

    internal static bool Equal<T>(T left, T right, Shape shape)
    {
        return Equal(typeof(T), left!, right!, shape, false);
    }

    private static bool Equal(Type type, object left, object right, Shape shape, bool useOperator)
    {
        if(useOperator && type.GetMethod("op_Equality", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public, new[] { type, type }) is { } equality)
        {
            return (bool)equality.Invoke(null, new[] { left, right })!;
        }

        if(shape.Kind == "struct")
        {
            foreach(var part in shape.Parts)
            {
                var member = Member(type, part.Name);
                if(!Equal(MemberType(member), GetMember(member, left), GetMember(member, right), part.Shape, true))
                {
                    return false;
                }
            }

            return true;
        }

        return type == typeof(float) ? (float)left == (float)right : type == typeof(double) ? (double)left == (double)right : Equals(left, right);
    }

    internal static int Hash<T>(T value, Shape shape)
    {
        return Hash(typeof(T), value!, shape);
    }

    private static int Hash(Type type, object value, Shape shape, bool useOperator = false)
    {
        if(shape.Kind != "struct")
        {
            return value.GetHashCode();
        }

        if(useOperator && type.GetMethod("op_Equality", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public, new[] { type, type }) is not null)
        {
            return 0;
        }

        var hash = new HashCode();
        foreach(var part in shape.Parts)
        {
            var member = Member(type, part.Name);
            hash.Add(Hash(MemberType(member), GetMember(member, value), part.Shape, true));
        }

        return hash.ToHashCode();
    }
}