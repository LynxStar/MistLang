using System.Numerics;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramModel;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class PackedEnumEmitter
{
    public static readonly FlagLimit Limit = new(65535 * 8, "The C#/.NET backend's packed enum tables require array elements of at most 65535 bytes");

    public static void Emit(EnumType type, CSharpWriter writer)
    {
        var name = IdentifierSpelling.Of(MistType.StripArity(type.Name))
            + (type.TypeParametersList.Count == 0 ? "" : $"<{string.Join(", ", type.TypeParametersList.Select(DependentCarrierNames.Parameter))}>");
        var access = CarrierVisibility.Spell(type.Modifiers.Accessibility, false, type.DeclaringType, type);
        var bytes = (type.FlagWidth + 7) / 8;
        var unsafeType = TypeNames.Of("System.Runtime.CompilerServices.Unsafe");
        writer.WriteLine($"{access}struct {name} : {TypeNames.Of("System.IEquatable")}<{name}>");
        using(writer.Block())
        {
            writer.WriteLine($"[{TypeNames.Attribute("System.Runtime.InteropServices.StructLayout")}({TypeNames.Of("System.Runtime.InteropServices.LayoutKind")}.Sequential, Pack = 1, Size = {bytes})]");
            writer.WriteLine("private struct Bufferλ { public byte First; }");
            writer.WriteLine("private Bufferλ dataλ;");
            writer.WriteLine($"internal readonly byte Readλ(int index) => {unsafeType}.Add(ref {unsafeType}.AsRef(in dataλ.First), index);");
            writer.WriteLine($"internal void Writeλ(int index, byte value) => {unsafeType}.Add(ref dataλ.First, index) = value;");
            writer.WriteLine($"private static {name} Makeλ(int[] bits)");
            using(writer.Block())
            {
                writer.WriteLine($"var value = default({name});");
                writer.WriteLine("foreach(var bit in bits) value.Writeλ(bit / 8, (byte)(value.Readλ(bit / 8) | (1 << (bit % 8))));");
                writer.WriteLine("return value;");
            }

            foreach(var member in type.MembersList)
            {
                writer.WriteLine($"public static readonly {name} {EnumMemberSpelling.Of(type, member.Name)} = {Constant(member.FlagBits ?? 0)};");
            }

            if(type.FlagWidth <= 64)
            {
                writer.WriteLine($"internal static {name} FromNumberλ(ulong number)");
                using(writer.Block())
                {
                    writer.WriteLine($"var value = default({name});");
                    writer.WriteLine($"for(var i = 0; i < {bytes}; i++) value.Writeλ(i, (byte)(number >> (i * 8)));");
                    writer.WriteLine("return value;");
                }

                writer.WriteLine("internal readonly ulong Numberλ()");
                using(writer.Block())
                {
                    writer.WriteLine("ulong number = 0;");
                    writer.WriteLine($"for(var i = 0; i < {bytes}; i++) number |= (ulong)Readλ(i) << (i * 8);");
                    writer.WriteLine("return number;");
                }

                if(type.HasFlagBacking)
                {
                    var backing = TypeNameEmitter.Emit(type.UnderlyingType!);
                    writer.WriteLine($"public static implicit operator {backing}({name} value) => unchecked(({backing})value.Numberλ());");
                }
            }

            writer.WriteLine($"private static readonly {name} Maskλ = {Constant(type.OwnedFlags)};");
            writer.WriteLine($"public static {name} __CreateDefault() => {(type.MembersList.Find(member => member.IsDefault) is { } fallback ? EnumMemberSpelling.Of(type, fallback.Name) : $"default({name})")};");
            foreach(var op in new[] { "|", "&", "^" })
            {
                writer.WriteLine($"public static {name} operator {op}({name} left, {name} right)");
                using(writer.Block())
                {
                    writer.WriteLine($"var result = default({name});");
                    writer.WriteLine($"for(var i = 0; i < {bytes}; i++) result.Writeλ(i, (byte)(left.Readλ(i) {op} right.Readλ(i)));");
                    writer.WriteLine("return result;");
                }
            }

            writer.WriteLine($"public static {name} operator ~({name} value) => value ^ Maskλ;");
            writer.WriteLine($"public readonly bool Equals({name} other)");
            using(writer.Block())
            {
                writer.WriteLine($"for(var i = 0; i < {bytes}; i++) if(Readλ(i) != other.Readλ(i)) return false;");
                writer.WriteLine("return true;");
            }

            writer.WriteLine($"public override readonly bool Equals(object? other) => other is {name} value && Equals(value);");
            writer.WriteLine("public override readonly int GetHashCode()");
            using(writer.Block())
            {
                writer.WriteLine($"var hash = new {TypeNames.Of("System.HashCode")}();");
                writer.WriteLine($"for(var i = 0; i < {bytes}; i++) hash.Add(Readλ(i));");
                writer.WriteLine("return hash.ToHashCode();");
            }

            writer.WriteLine($"public static bool operator ==({name} left, {name} right) => left.Equals(right);");
            writer.WriteLine($"public static bool operator !=({name} left, {name} right) => !left.Equals(right);");
            writer.WriteLine($"private static readonly {name}[] Membersλ = new {name}[] {{ {string.Join(", ", type.MembersList.Select(member => EnumMemberSpelling.Of(type, member.Name)))} }};");
            writer.WriteLine($"private static readonly string[] Namesλ = new string[] {{ {string.Join(", ", type.MembersList.Select(member => $"\"{member.Name}\""))} }};");
            writer.WriteLine($"private static readonly int[] TextOrderλ = new int[] {{ {string.Join(", ", type.MembersList.OrderByDescending(FlagSet.Bits).Where(member => FlagSet.Bits(member) != 0).Select(member => type.MembersList.IndexOf(member)))} }};");
            writer.WriteLine("public override readonly string ToString()");
            using(writer.Block())
            {
                writer.WriteLine("for(var i = 0; i < Membersλ.Length; i++) if(this == Membersλ[i]) return Namesλ[i];");
                writer.WriteLine($"var names = new {TypeNames.Of("System.Collections.Generic.List")}<string>();");
                writer.WriteLine("var remaining = this;");
                writer.WriteLine("foreach(var i in TextOrderλ) if((remaining & Membersλ[i]) == Membersλ[i]) { names.Add(Namesλ[i]); remaining &= ~Membersλ[i]; }");
                writer.WriteLine("names.Reverse();");
                writer.WriteLine("return names.Count == 0 ? \"0\" : string.Join(\", \", names);");
            }
        }
    }

    private static string Constant(BigInteger bits)
    {
        var positions = new List<int>();
        if(bits > 0 && (bits & (bits - 1)) == 0)
        {
            positions.Add((int)bits.GetBitLength() - 1);
        }
        else
        {
            var bytes = bits.ToByteArray(isUnsigned: true, isBigEndian: false);
            for(var i = 0; i < bytes.Length; i++)
            {
                for(var bit = 0; bit < 8; bit++)
                {
                    if((bytes[i] & (1 << bit)) != 0)
                    {
                        positions.Add(i * 8 + bit);
                    }
                }
            }
        }

        return $"Makeλ(new int[] {{ {string.Join(", ", positions)} }})";
    }
}