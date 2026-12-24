using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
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
            EmitFromUnderlying(type, underlying, demand, writer);

            writer.WriteBlankLine();
            EmitToString(type, writer);

            if(type.MembersList.Find(member => member.IsDefault) is { } fallback)
            {
                writer.WriteBlankLine();
                writer.WriteLine(
                    $"public static {IdentifierSpelling.Of(type.Name)} {DefaultSynthesis.FactoryName}() => {Q(type, fallback)}{(EnumDemandEmitter.AwaitedRead(type, fallback) is { } awaited ? $" ?? {awaited}" : "")};");
            }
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