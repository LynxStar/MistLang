using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal static class UnknownUnions
{
    public static string? Widening(IMistType from, IMistType? to, string value)
    {
        return Reading(from, to) is var (opening, closing) ? $"{opening}{value}{closing}" : null;
    }

    public static (string Opening, string Closing)? Reading(IMistType? from, IMistType? to)
    {
        if(from is null || !Widens(from, to))
        {
            return null;
        }

        return OptionalUnion.InnerType(Unaliased(to!)) is not null ? ReadingPresent(from)
            : Carrier(from) is not null ? ("(", ").Payload")
            : HeldUnions.Reading;
    }

    private static (string Opening, string Closing) ReadingPresent(IMistType from)
    {
        if(Carrier(from) is null)
        {
            return PresentOnly(HeldUnions.Reading);
        }

        var held = BodyEmitter.TemporaryName();
        return TaggedOptional.VoidArm(from) is { } tag ? ("((", $") is {{ Is{tag}: false }} {held} ? {held}.Payload : null)") : ("(", ").Payload");
    }

    private static (string Opening, string Closing) PresentOnly((string Opening, string Closing) reading)
    {
        var held = BodyEmitter.TemporaryName();
        return ($"({reading.Opening}", $"{reading.Closing} is var {held} && {held} is {TypeNames.Of(WellKnownTypes.Void.FullyQualifiedName)} ? null : {held})");
    }

    /// <summary>
    /// The object a value read through a view holds. The runtime binder answers such a read as the closing stores it, which is a
    /// union's carrier where the closing fills the parameter with one.
    /// </summary>
    public static (string Opening, string Closing)? ReadingView(IMistType type)
    {
        if(!HeldUnions.IsViewed || !HoldsUnknown(type))
        {
            return null;
        }

        var (opening, closing) = HeldUnions.Reading;
        var reading = ($"{opening}(object)(", $"){closing}");
        return HoldsOptionalUnknown(type) ? PresentOnly(reading) : reading;
    }

    public static (string Opening, string Closing)? ReadingView(Expression value)
    {
        return HeldUnions.IsViewed && value is not SwitchExpression && DynamicOperands.Is(value) ? ReadingView(value.Type) : null;
    }

    public static bool Widens(IMistType from, IMistType? to)
    {
        return to is not null && HoldsUnknown(to) && (Carrier(from) is not null || HeldUnions.Boxes(Unaliased(from)));
    }

    public static bool HoldsUnknown(IMistType type)
    {
        var plain = Unaliased(type);
        return (OptionalUnion.InnerType(plain) is { } present ? Unaliased(present) : plain) is UnknownType;
    }

    // An optional of unknown is null where it is absent, and a type that holds void is asked about the void that null stands for.
    // Unknown holds no void (unknown-type 4.2), and neither it nor an optional of it has a default in C#, so a parameter closed with either answers no.
    public static string WithVoid(string value, IMistType? subject, IMistType asked)
    {
        if(!AsksAbsent(subject, asked))
        {
            return value;
        }

        var absent = $"(object){TypeNames.Of(WellKnownTypes.Void.FullyQualifiedName)}.Instance";
        if(Unaliased(asked) is not TypeParameter parameter)
        {
            return $"{value} ?? {absent}";
        }

        var name = TypeNameEmitter.Emit(parameter);
        return $"{value} ?? ((object)default({name}) is null ? null : {absent})";
    }

    public static bool AsksAbsent(IMistType? subject, IMistType? asked)
    {
        return subject is not null && asked is not null && HoldsOptionalUnknown(subject)
            && (Unaliased(asked) is TypeParameter parameter ? HeldUnions.AdmitsVoid(parameter) : HoldsOptionalUnknown(asked) || TaggedOptional.VoidArm(asked) is not null);
    }

    private static bool HoldsOptionalUnknown(IMistType type)
    {
        return OptionalUnion.InnerType(Unaliased(type)) is { } present && Unaliased(present) is UnknownType;
    }

    public static string? Entering(Expression value, IMistType? slot, string text)
    {
        return Reading(value, slot) is var (opening, closing) ? $"{opening}{text}{closing}" : null;
    }

    public static (string Opening, string Closing)? Reading(Expression value, IMistType? slot)
    {
        var selected = NullableCarriers.Of(value);
        var from = selected ?? (value is ImplicitConversionExpression conversion ? conversion.TargetType : value.Type);
        return Reading(from, slot) is var (opening, closing)
            ? (opening, selected is not null && closing.StartsWith(").", StringComparison.Ordinal) ? closing.Replace(".", "?.", StringComparison.Ordinal) : closing)
            : slot is not null && HoldsUnknown(slot) && !HandedTuples.IsHandedWhole(value) ? ReadingView(value) : null;
    }

    public static UnionType? Carrier(IMistType type)
    {
        return Unaliased(type) is UnionType union && !OptionalUnion.IsOptional(union) ? union : null;
    }

    public static TypeTestPattern? Asked(Pattern pattern)
    {
        var test = pattern switch
        {
            TypeTestPattern tested => tested,
            PropertyPattern { Subpatterns.Count: 0, TypeTest: { Refinement: null, TestsAbsence: false } heading } property
                => new TypeTestPattern(property.Node, heading.NarrowedType, property.Binding ?? heading.Binding),
            _ => null,
        };

        return test is not null && Carrier(test.NarrowedType) is not null ? test : null;
    }

    // An unknown holds the payload itself; narrowing rebuilds only its carrier and never clones that payload.
    public static string Test(TypeTestPattern pattern, string value, IMistType? subject, Func<Pattern, string, string> condition)
    {
        var union = Carrier(pattern.NarrowedType)!;
        var carrier = TypeNameEmitter.Emit(union);
        var parts = union.Constituents.Select((constituent, i) =>
        {
            var name = $"__part{i}";
            var binding = new LocalVariable(name, constituent);
            var testedType = Unaliased(constituent);
            var tested = new TypeTestPattern(pattern.Node, testedType, binding,
                refinement: RefinementPattern.Compose(testedType, pattern.Node, static refined => refined.Predicate));
            var entry = UnionEntry.Factory(constituent, union) is { } factory
                ? $"{factory}({name})"
                : $"(({carrier})({name}))";
            return $"{condition(tested, "__payload")} ? {entry} : ";
        });
        var bindingText = pattern.Binding is { } bound ? $" {LocalNames.Of(bound)}" : "";
        var rebuilt = $"(({TypeNames.Of("System.Func")}<object, {carrier}?>)(__payload => __payload is {carrier} __carried ? __carried : "
            + string.Concat(parts) + $"default({carrier}?)))({WithVoid(value, subject, union)})";
        return $"{rebuilt} is {carrier}{bindingText}";
    }

    private static IMistType Unaliased(IMistType type)
    {
        return TypeNameEmitter.Closed(type) is TypeAlias { AliasedType: { } aliased } ? Unaliased(aliased) : TypeNameEmitter.Closed(type);
    }
}