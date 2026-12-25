using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// An enum as a struct that holds only WHICH variant it is, numbered so that storage of all zero bits is the
/// default one. The variants' values are static, because an underlying type may be a string, a class or a union and
/// a value may be computed when the program runs.
/// <para>
/// A VARIANT IS NAMED BY ITS NUMBER, not by what its value happens to equal, and the two come apart whenever a base
/// type discards what it is constructed with. <see cref="EmitFromUnderlying"/> is the one that matches on VALUE: it is
/// handed a value and has nothing else to go on.
/// </para>
/// <para>
/// The variants are written ahead of the values, so code a value runs can name any variant. A value that is not
/// constant sits in a box, and one read before it is made fails there instead of passing for zero.
/// </para>
/// </summary>
internal static class EnumEmitter
{
    private static readonly string Number = IdentifierSpelling.Generated("number", "");

    public static void Emit(EnumType type, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var accessibility = CarrierVisibility.Spell(type.Modifiers.Accessibility, UnionSpecialization.GrantsAssemblyAccess(type), type.DeclaringType, type);
        var underlying = TypeNameEmitter.Emit(type.UnderlyingType!);
        var name = IdentifierSpelling.Of(type.Name);
        var storage = EnumNumbers.Storage(type);

        AttributeEmitter.EmitLines(type.DeclaredAttributesList, writer, diagnostics, onEnum: true);
        writer.WriteLine($"{accessibility}readonly struct {name} : {TypeNames.Of("System.IEquatable")}<{name}>{(EnumObjects.Used() ? $", {EnumObjects.Marker()}" : "")}");
        using(writer.Block())
        {
            var inlined = EnumMemberInlining.Of(type);
            var demand = EnumMemberDemand.Of(type, inlined);

            writer.WriteLine($"private {storage} {Number} {{ get; init; }}");
            writer.WriteBlankLine();

            foreach(var member in Declared(type))
            {
                writer.WriteLine($"public static readonly {name} {EnumMemberSpelling.Of(type, member.Name)} = new {name} {{ {Number} = {EnumNumbers.Of(type, member)} }};");
            }

            writer.WriteBlankLine();

            // A variant with no value was reported during construction, so the compilation is
            // already failing and Roslyn is never reached. Skipped rather than written as a
            // sentinel, which would add a C# error on generated code to a Mist error that names
            // the variant. Declared(type) keeps every other walk consistent with this one.
            foreach(var member in EnumMemberOrder.Of(type, inlined).Where(member => member.Value is not null))
            {
                EmitHeld(type, member, inlined, demand, writer, diagnostics);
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
            EmitValue(type, underlying, demand, writer);

            writer.WriteBlankLine();
            writer.WriteLine($"public static implicit operator {underlying}({name} e) => e.Value;");

            writer.WriteBlankLine();
            EmitFromUnderlying(type, underlying, demand, writer);

            writer.WriteBlankLine();
            EmitConstructor(type, underlying, writer);

            if(EnumObjects.Used())
            {
                writer.WriteBlankLine();
                writer.WriteLine($"uint {EnumObjects.Marker()}.Number => {Number};");
            }

            writer.WriteBlankLine();
            EmitEquality(type, name, underlying, writer);

            writer.WriteBlankLine();
            EmitToString(type, writer);

            if(type.MembersList.Find(member => member.IsDefault) is { } fallback)
            {
                writer.WriteBlankLine();
                writer.WriteLine($"public static {name} {DefaultSynthesis.FactoryName}() => {EnumDemandEmitter.AwaitedRead(type, fallback) ?? Q(type, fallback)};");
            }
        }
    }

    public static string HeldType(EnumType type)
    {
        return $"{TypeNames.Of("System.Runtime.CompilerServices.StrongBox")}<{TypeNameEmitter.Emit(type.UnderlyingType!)}>";
    }

    public static string HeldName(EnumMember member)
    {
        return IdentifierSpelling.Generated(member.Name, "Held");
    }

    private static void EmitHeld(
        EnumType type, EnumMember member, IReadOnlySet<MemberAccessExpression> inlined, EnumMemberDemand? demand, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(demand is not null)
        {
            writer.WriteLine($"internal static readonly {HeldType(type)}? {HeldName(member)} = {EnumDemandEmitter.Call(type, member)};");
            return;
        }

        var boxed = IsBoxed(type, demand);
        writer.Write($"private static readonly {(boxed ? $"{HeldType(type)}?" : TypeNameEmitter.Emit(type.UnderlyingType!))} {HeldName(member)} = {(boxed ? $"new {HeldType(type)}(" : "")}");
        BodyEmitter.EmitEnumValue(member.Value!, type.UnderlyingType, inlined, demand, writer, diagnostics);
        writer.Append(boxed ? ");" : ";");
        writer.AppendLine();
    }

    private static void EmitValue(EnumType type, string underlying, EnumMemberDemand? demand, CSharpWriter writer)
    {
        writer.WriteLine($"public {underlying} Value => {Number} switch");
        writer.WriteLine("{");
        writer.Indent();

        foreach(var member in Declared(type).Where(member => EnumNumbers.Of(type, member) != 0))
        {
            writer.WriteLine($"{EnumNumbers.Of(type, member)} => {held(member)},");
        }

        writer.WriteLine($"_ => {(EnumNumbers.Zero(type) is { } zero ? held(zero) : "default!")},");
        writer.Dedent();
        writer.WriteLine("};");

        string held(EnumMember member)
        {
            return EnumDemandEmitter.AwaitedHeld(type, member) is { } awaited ? $"({Held(type, member)} ?? {awaited}).Value"
                : IsBoxed(type, demand) ? $"{Held(type, member)}!.Value"
                : Held(type, member);
        }
    }

    private static void EmitFromUnderlying(EnumType type, string underlying, EnumMemberDemand? demand, CSharpWriter writer)
    {
        writer.WriteLine($"public static explicit operator {IdentifierSpelling.Of(type.Name)}?({underlying} value)");
        using(writer.Block())
        {
            foreach(var member in Declared(type))
            {
                var compared = demand?.Waits is not null ? $"({Held(type, member)} ?? {EnumDemandEmitter.Making(member, demand)}).Value"
                    : IsBoxed(type, demand) ? $"{Held(type, member)}!.Value"
                    : Held(type, member);
                writer.WriteLine($"if(Equals(value, {compared})) return {Q(type, member)};");
            }

            writer.WriteLine("return null;");
        }
    }

    private static void EmitConstructor(EnumType type, string underlying, CSharpWriter writer)
    {
        var name = IdentifierSpelling.Of(type.Name);
        var refused = $"throw new {TypeNames.Of("System.Text.Json.JsonException")}(\"The value is no variant of the enum '{type.Name}'.\")";
        var constructor = $"[{TypeNames.Attribute("System.Text.Json.Serialization.JsonConstructor")}]";
        if(HoldsConstants(type))
        {
            writer.WriteLine(constructor);
            writer.WriteLine($"public {name}({underlying} value) => this = ({name}?)value ?? {refused};");
            return;
        }

        var read = IdentifierSpelling.Generated("Read", "");
        var written = IdentifierSpelling.Generated("Written", "");
        var byText = ReadsByText(type.UnderlyingType!);

        writer.WriteLine($"public {name}({underlying} value) : this(value, null) {{ }}");
        writer.WriteBlankLine();
        writer.WriteLine(constructor);
        writer.WriteLine($"private {name}({underlying} value, string? {written}) => this = {read}(value, {written}) ?? {refused};");
        writer.WriteBlankLine();
        EmitWritten(underlying, read, written, byText, writer);
        writer.WriteBlankLine();

        string text(string value)
        {
            return byText ? $"{TypeNames.Of("System.Text.Json.JsonSerializer")}.Serialize<{underlying}>({value})" : value;
        }

        writer.WriteLine($"private static {name}? {read}({underlying} value, string? member)");
        using(writer.Block())
        {
            writer.WriteLine($"if(member is null && ({name}?)value is {{ }} equal) return equal;");
            writer.WriteLine($"var read = {text("value")};");
            writer.WriteLine($"{name}? found = null;");
            foreach(var member in Declared(type))
            {
                writer.WriteLine($"if((member is null || member == \"{member.Name}\") && Equals({text($"{Q(type, member)}.Value")}, read)) {{ if(found is not null) return null; found = {Q(type, member)}; }}");
            }

            writer.WriteLine("return found;");
        }
    }

    /// <summary>
    /// The variant's name, in the JSON of an enum with computed values, where the value alone would read back as another
    /// variant or as none. A class is read back here with the default options, which may refuse a value the caller's own
    /// options write, and then only the value is written.
    /// </summary>
    private static void EmitWritten(string underlying, string read, string written, bool byText, CSharpWriter writer)
    {
        var serializer = TypeNames.Of("System.Text.Json.JsonSerializer");
        var value = byText ? $"{serializer}.Deserialize<{underlying}>({serializer}.Serialize<{underlying}>(Value))!" : "Value";
        var name = $"{read}({value}, null)?.{Number} == {Number} ? null : ToString()";

        writer.WriteLine($"[{TypeNames.Attribute("System.Text.Json.Serialization.JsonInclude")}]");
        writer.WriteLine($"[{TypeNames.Attribute("System.Text.Json.Serialization.JsonPropertyName")}(\"Member\")]");
        writer.WriteLine($"[{TypeNames.Attribute("System.Text.Json.Serialization.JsonIgnore")}(Condition = {TypeNames.Of("System.Text.Json.Serialization.JsonIgnoreCondition")}.WhenWritingNull)]");
        writer.WriteLine($"private string? {written} {(byText ? $"{{ get {{ try {{ return {name}; }} catch {{ return null; }} }} }}" : $"=> {name};")}");
    }

    // A class that is read from JSON is a new object, which equals no variant's own where the class defines no equality.
    public static bool ReadsByText(IMistType underlying)
    {
        var held = BodyEmitter.Unaliased(TypeNameEmitter.Closed(underlying));
        return held switch
        {
            UnionType union => union.Constituents.Any(ReadsByText),
            StructType { Assembly.HasMistSource: false } => false,
            _ => !IntegralConstant.IsIntegral(held) && !OptionalUnion.IsVoid(held) && held.FullyQualifiedName is not ("System.String" or "Standard.String"),
        };
    }

    private static bool HoldsConstants(EnumType type)
    {
        return Declared(type).All(member => member.Value is LiteralExpression);
    }

    // MIST0167 keeps two constants from being equal, so only values that are computed have to be compared.
    private static void EmitEquality(EnumType type, string name, string underlying, CSharpWriter writer)
    {
        var comparer = $"{TypeNames.Of("System.Collections.Generic.EqualityComparer")}<{underlying}>.Default";
        var (equal, hash) = HoldsConstants(type)
            ? ("", $"{Number}.GetHashCode()")
            : ($" || {comparer}.Equals(Value, other.Value)", $"Value is {{ }} value ? {comparer}.GetHashCode(value) : 0");

        writer.WriteLine($"public bool Equals({name} other) => {Number} == other.{Number}{equal};");
        writer.WriteBlankLine();
        writer.WriteLine($"public override bool Equals(object? other) => other is {name} variant && Equals(variant);");
        writer.WriteBlankLine();
        writer.WriteLine($"public override int GetHashCode() => {hash};");
        writer.WriteBlankLine();
        writer.WriteLine($"public static bool operator ==({name} left, {name} right) => left.Equals(right);");
        writer.WriteBlankLine();
        writer.WriteLine($"public static bool operator !=({name} left, {name} right) => !left.Equals(right);");
    }

    private static void EmitToString(EnumType type, CSharpWriter writer)
    {
        writer.WriteLine($"public override string ToString() => {Number} switch");
        writer.WriteLine("{");
        writer.Indent();

        foreach(var member in Declared(type).Where(member => EnumNumbers.Of(type, member) != 0))
        {
            writer.WriteLine($"{EnumNumbers.Of(type, member)} => \"{member.Name}\",");
        }

        writer.WriteLine($"_ => \"{EnumNumbers.Zero(type)?.Name}\",");
        writer.Dedent();
        writer.WriteLine("};");
    }

    private static bool IsBoxed(EnumType type, EnumMemberDemand? demand)
    {
        return demand is not null || !type.MembersList.TrueForAll(member => EnumMemberInlining.HasNoEffect(member.Value));
    }

    private static string Held(EnumType type, EnumMember member)
    {
        return $"{TypeNameEmitter.EmitNamed(type)}.{HeldName(member)}";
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