using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// An enum as a record carrying its underlying value, with one static singleton per variant.
/// <para>
/// NOT A C# ENUM, and it cannot be one. A Mist enum wraps an arbitrary readonly type -- a string, a
/// struct, a class, a union -- where a CLR enum admits only integral types, so even the integral case
/// goes through this shape rather than splitting the lowering in two.
/// </para>
/// <para>
/// A VARIANT IS NAMED BY WHICH SINGLETON IT IS, not by what its value happens to equal, and the two
/// come apart whenever a base type discards what it is constructed with. Matching on the value there
/// makes every variant answer with the first one's name, silently. <see cref="EmitFromUnderlying"/>
/// is the one that matches on VALUE, correctly: it is handed a value and has nothing else to go on.
/// </para>
/// </summary>
internal static class EnumEmitter
{
    public static void Emit(EnumType type, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var accessibility = CarrierVisibility.Spell(type.Modifiers.Accessibility, UnionSpecialization.GrantsAssemblyAccess(type), type.DeclaringType, type);
        var underlying = TypeNameEmitter.Emit(type.UnderlyingType!);

        // Sealed because the variants ARE the type's population: a C#-side subclass could mint
        // values no Mist variant names, which every emitted comparison chain assumes cannot exist.
        AttributeEmitter.EmitLines(type.DeclaredAttributesList, writer, diagnostics, onEnum: true);
        writer.WriteLine($"{accessibility}sealed record class {IdentifierSpelling.Of(type.Name)}({underlying} Value)");
        using(writer.Block())
        {
            var inlined = EnumMemberInlining.Of(type);
            var demand = EnumMemberDemand.Of(type, inlined);

            // A variant with no value was reported during construction, so the compilation is
            // already failing and Roslyn is never reached. Skipped rather than written as a
            // sentinel, which would add a C# error on generated code to a Mist error that names
            // the variant. Declared(type) keeps every other walk consistent with this one.
            foreach(var member in EnumMemberOrder.Of(type, inlined).Where(member => member.Value is not null))
            {
                writer.Write($"public static readonly {IdentifierSpelling.Of(type.Name)} {EnumMemberSpelling.Of(type, member.Name)} = ");
                if(demand is not null)
                {
                    writer.Append($"{EnumDemandEmitter.Call(type, member)};");
                }
                else
                {
                    writer.Append($"new {IdentifierSpelling.Of(type.Name)}(");
                    BodyEmitter.EmitEnumValue(member.Value!, type.UnderlyingType, inlined, demand, writer, diagnostics);
                    writer.Append(");");
                }

                writer.AppendLine();
            }

            if(demand is not null)
            {
                foreach(var member in Declared(type))
                {
                    writer.WriteBlankLine();
                    EnumDemandEmitter.Emit(type, member, inlined, demand, writer, diagnostics);
                }

                EnumDemandEmitter.EmitState(type, demand, writer);
            }

            writer.WriteBlankLine();
            writer.WriteLine(
                $"public static implicit operator {underlying}({IdentifierSpelling.Of(type.Name)} e) => e.Value;");

            writer.WriteBlankLine();
            if(type.IsFlags)
            {
                EmitSet(type, writer);
            }
            else
            {
                EmitFromUnderlying(type, underlying, demand, writer);

                writer.WriteBlankLine();
                EmitToString(type, writer);
            }

            if(type.MembersList.Find(member => member.IsDefault) is { } fallback)
            {
                writer.WriteBlankLine();
                writer.WriteLine(
                    $"public static {IdentifierSpelling.Of(type.Name)} {DefaultSynthesis.FactoryName}() => {Q(type, fallback)};");
            }
        }
    }

    /// <summary>
    /// Exploration (specs/packed-structs/explore-values.md): a set enum keeps the record shape, so no other part of
    /// the emitter learns a second kind of Mist enum, and every value is one shared object per number so that the
    /// reference comparisons emitted for a Mist enum stay right. A finished version stores the number itself.
    /// </summary>
    private static void EmitSet(EnumType type, CSharpWriter writer)
    {
        var name = IdentifierSpelling.Of(type.Name);
        var members = Declared(type).Where(member => member.Value is LiteralExpression { Value: int }).ToList();
        var all = members.Aggregate(0, (bits, member) => bits | (int)((LiteralExpression)member.Value!).Value!);

        writer.WriteLine($"private static readonly System.Collections.Concurrent.ConcurrentDictionary<int, {name}> __sets = new();");
        writer.WriteBlankLine();
        writer.WriteLine($"private static {name} __Of(int value)");
        using(writer.Block())
        {
            foreach(var member in members)
            {
                writer.WriteLine($"if(value == {Q(type, member)}.Value) return {Q(type, member)};");
            }

            writer.WriteLine($"return __sets.GetOrAdd(value, static bits => new {name}(bits));");
        }

        writer.WriteBlankLine();
        writer.WriteLine($"public static explicit operator {name}?(int value) => (value & ~{all}) != 0 ? null : __Of(value);");
        writer.WriteLine($"public static {name} operator |({name} left, {name} right) => __Of(left.Value | right.Value);");
        writer.WriteLine($"public static {name} operator &({name} left, {name} right) => __Of(left.Value & right.Value);");
        writer.WriteLine($"public static {name} operator ~({name} value) => __Of(~value.Value);");
        writer.WriteLine($"public static bool operator ==({name}? left, int right) => left is not null && left.Value == right;");
        writer.WriteLine($"public static bool operator !=({name}? left, int right) => !(left == right);");
        writer.WriteLine($"public static {name} With({name} value, {name} flags, bool on) => on ? value | flags : value & ~flags;");
        writer.WriteLine($"public static bool Change(ref {name} location, {name} flags, bool on)");
        using(writer.Block())
        {
            writer.WriteLine("location = With(location, flags, on);");
            writer.WriteLine("return on;");
        }

        writer.WriteBlankLine();
        writer.WriteLine("public override string ToString()");
        using(writer.Block())
        {
            foreach(var member in members)
            {
                writer.WriteLine($"if(Value == {Q(type, member)}.Value) return \"{member.Name}\";");
            }

            writer.WriteLine("var rest = Value;");
            writer.WriteLine("var text = \"\";");
            foreach(var member in FlagSet.FlagMembers(type))
            {
                writer.WriteLine($"if((rest & {Q(type, member)}.Value) != 0) {{ text = text.Length == 0 ? \"{member.Name}\" : text + \", {member.Name}\"; rest &= ~{Q(type, member)}.Value; }}");
            }

            writer.WriteLine("return rest == 0 && text.Length > 0 ? text : Value.ToString(System.Globalization.CultureInfo.InvariantCulture);");
        }
    }

    private static void EmitFromUnderlying(EnumType type, string underlying, EnumMemberDemand? demand, CSharpWriter writer)
    {
        writer.WriteLine($"public static explicit operator {IdentifierSpelling.Of(type.Name)}?({underlying} value)");
        using(writer.Block())
        {
            foreach(var member in Declared(type))
            {
                var compared = demand?.Waits is null ? Q(type, member) : $"({Q(type, member)} ?? {EnumDemandEmitter.Read(member, demand)})";
                writer.WriteLine($"if(Equals(value, {compared}.Value)) return {Q(type, member)};");
            }

            writer.WriteLine("return null;");
        }
    }

    private static void EmitToString(EnumType type, CSharpWriter writer)
    {
        writer.WriteLine("public override string ToString()");
        using(writer.Block())
        {
            foreach(var member in Declared(type))
            {
                writer.WriteLine(
                    $"if(ReferenceEquals(this, {Q(type, member)})) return \"{member.Name}\";");
            }

            // Object.ToString's nullable CLR contract is weaker than Mist's nonoptional string result.
            var proof = InvariantCulture.Fixes(type.UnderlyingType!) ? "!" : "";
            writer.WriteLine($"return {InvariantCulture.ObjectText("Value", type.UnderlyingType!)}{proof};");
        }
    }

    private static string Q(EnumType type, EnumMember member)
    {
        return $"{TypeNameEmitter.EmitNamed(type)}.{EnumMemberSpelling.Of(type, member.Name)}";
    }

    private static IEnumerable<EnumMember> Declared(EnumType type)
    {
        return type.MembersList.Where(member => member.Value is not null);
    }
}