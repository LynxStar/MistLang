using System.Numerics;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramModel;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class PackedEnumEmitter
{
    public static void Emit(EnumType type, CSharpWriter writer)
    {
        var name = IdentifierSpelling.Of(type.Name);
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
            writer.WriteLine($"private static {name} Makeλ(byte[] bits)");
            using(writer.Block())
            {
                writer.WriteLine($"var value = default({name});");
                writer.WriteLine("for(var i = 0; i < bits.Length; i++) value.Writeλ(i, bits[i]);");
                writer.WriteLine("return value;");
            }

            foreach(var member in type.MembersList)
            {
                writer.WriteLine($"public static readonly {name} {EnumMemberSpelling.Of(type, member.Name)} = {Constant(member.FlagBits ?? 0)};");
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
        return $"Makeλ(new byte[] {{ {string.Join(", ", bits.ToByteArray(isUnsigned: true, isBigEndian: false))} }})";
    }
}