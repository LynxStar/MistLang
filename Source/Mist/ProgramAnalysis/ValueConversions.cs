using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

internal enum ValueConversion
{
    Retype,
    Widen,
    Upcast,
    Present,
    Enter,
    Spread,
    EnumValue,
    EnumCopy,
    UnitType,
}

internal static class ValueConversions
{
    public static ValueConversion? Direct(IMistType from, IMistType to)
    {
        var source = Requirement.Unrefined(from);
        var target = Requirement.Unrefined(to);
        if(TypeIdentity.Same(source, target))
        {
            return ValueConversion.Retype;
        }

        if(source is ConstructedType { TypeArguments: [var element, ..] } view
            && target is ConstructedType { TypeArguments: [var destination, ..] } other
            && WellKnownTypes.HasErasedLength(view.Definition) && TypeIdentity.Same(element, destination))
        {
            if(view.Definition.FullyQualifiedName == other.Definition.FullyQualifiedName)
            {
                return ValueConversion.Retype;
            }

            if(view.Definition.FullyQualifiedName == WellKnownTypes.Span.FullyQualifiedName
                && other.Definition.FullyQualifiedName == WellKnownTypes.ReadOnlySpan.FullyQualifiedName)
            {
                return ValueConversion.Widen;
            }
        }

        if(source is FunctionType { IsPure: true } pure && target is FunctionType { IsPure: false } ordinary
            && DelegateShape.SameShape(pure, ordinary))
        {
            return ValueConversion.Retype;
        }

        if(source is MemberType narrow && target is MemberType wide && narrow.FullyQualifiedName != WellKnownTypes.Char.FullyQualifiedName
            && ConversionRelation.WidensNumerically(narrow.FullyQualifiedName, wide.FullyQualifiedName))
        {
            return ValueConversion.Widen;
        }

        if(EnumSemantics.IsObject(target) && (source is EnumType || OptionalUnion.InnerType(source) is EnumType))
        {
            return ValueConversion.Upcast;
        }

        if(source is EnumType && EnumClosings.CopySource(source) is { } original && TypeIdentity.Same(original, target))
        {
            return ValueConversion.EnumCopy;
        }

        if(EnumClosings.Underlying(source) is { } underlying && TypeIdentity.Same(underlying, target))
        {
            return ValueConversion.EnumValue;
        }

        if(OptionalUnion.IsVoid(source) && target.FullyQualifiedName == WellKnownTypes.Type.FullyQualifiedName)
        {
            return ValueConversion.UnitType;
        }

        if(source is QualifiedType || target is QualifiedType)
        {
            return Direct(source is QualifiedType input ? input.ReferentType : source,
                target is QualifiedType output ? output.ReferentType : target);
        }

        if((target is UnknownType && !OptionalUnion.IsVoid(source)) || ConversionRelation.WidensToUnknownArguments(source, target))
        {
            return ValueConversion.Upcast;
        }

        if(PurityJudge.DefinitionOf(source) is MemberType && PurityJudge.DefinitionOf(target) is MemberType
            && ConversionRelation.Inherits(source, target))
        {
            return ValueConversion.Upcast;
        }

        return null;
    }

    public static List<(ValueConversion Kind, IMistType To)>? Route(IMistType from, IMistType to)
    {
        if(Direct(from, to) is { } direct)
        {
            return [(direct, to)];
        }

        if(Requirement.Unrefined(from) is EnumType enumeration && EnumClosings.Underlying(enumeration) is { } backing
            && !TypeIdentity.Same(enumeration, backing)
            && (to is not UnionType alternatives || !alternatives.Constituents.Any(part => TypeIdentity.Same(part, enumeration)))
            && Route(backing, to) is { } rest)
        {
            return [(ValueConversion.EnumValue, backing), .. rest];
        }

        if(Requirement.Unrefined(to) is not UnionType union)
        {
            return null;
        }

        var source = Requirement.Unrefined(from);
        var payload = OptionalUnion.InnerType(union);
        if(source is UnionType parts)
        {
            return payload is null && parts.Constituents.All(part => union.Constituents.Any(held => TypeIdentity.Same(part, held)))
                ? [(ValueConversion.Spread, to)] : null;
        }

        if(!Value(source) && !Reference(source) && source is not (QualifiedType or UnknownType))
        {
            return null;
        }

        var into = payload is null ? ValueConversion.Enter : ValueConversion.Present;
        if((payload ?? Entered(from, union)) is not { } destination)
        {
            return null;
        }

        if(TypeIdentity.Same(from, destination))
        {
            return [(into, to)];
        }

        return Direct(from, destination) is { } first ? [(first, destination), (into, to)] : null;
    }

    public static IMistType? PresentSource(IMistType from, IMistType to)
    {
        return OptionalUnion.InnerType(Requirement.Unrefined(from)) is { } payload
            && Requirement.Unrefined(to) is UnionType union && OptionalUnion.ContainsVoid(union)
            && Route(payload, to) is not null ? payload : null;
    }

    public static IMistType? Entered(IMistType from, UnionType union)
    {
        if(union.Constituents.FirstOrDefault(part => TypeIdentity.Same(from, part)) is { } exact)
        {
            return exact;
        }

        var admitting = union.Constituents.Where(part => !OptionalUnion.IsVoid(Requirement.Unrefined(part)) && Direct(from, part) is not null);
        return admitting.Take(2).ToArray() is [var only] ? only : null;
    }

    public static bool Preserves(IMistType source, IMistType target)
    {
        return Direct(source, target) is ValueConversion.Retype or ValueConversion.Upcast;
    }

    public static IEnumerable<ValueProbe> Probes(IMistType source, IMistType target)
    {
        var input = Requirement.Unrefined(source);
        var tested = Requirement.Unrefined(target);
        if(tested is UnionType alternatives)
        {
            return alternatives.Constituents.SelectMany(part => Probes(source, part));
        }

        var entry = input is UnionType union && tested is FunctionType function
            && union.Constituents.Select(Requirement.Unrefined).OfType<FunctionType>()
                .Any(other => other.IsPure != function.IsPure && DelegateShape.SameShape(other, function));
        return [new(tested, OptionalUnion.IsVoid(tested), entry, [.. LengthTests(tested)])];
    }

    private static IEnumerable<LengthTest> LengthTests(IMistType type)
    {
        if(RequiredLength(type) is { } length)
        {
            yield return new([], length);
        }
        else if(Requirement.Unrefined(type) is ITupleType tuple)
        {
            foreach(var (index, element) in tuple.ElementTypes.Index())
            {
                foreach(var test in LengthTests(element))
                {
                    yield return test with { Path = [index, .. test.Path] };
                }
            }
        }
    }

    public static int? RequiredLength(IMistType type)
    {
        return Requirement.Unrefined(type) is ConstructedType { Definition: var definition, TypeArguments: [_, LiftedType literal] }
            && Lengths.IsIndexable(definition) && (literal.Value is int || (literal.Value is long length && length is >= 0 and <= int.MaxValue))
            ? Convert.ToInt32(literal.Value, System.Globalization.CultureInfo.InvariantCulture) : null;
    }

    public static bool? KnownTest(IMistType source, IMistType target, bool varies)
    {
        if(Preserves(source, target))
        {
            return true;
        }

        return varies && Value(Requirement.Unrefined(source)) && Value(Requirement.Unrefined(target)) ? false : null;
    }

    private static bool Primitive(IMistType type)
    {
        return type is MemberType { TypeParametersList.Count: 0 }
            && WellKnownTypes.PrimitiveTypes.Any(known => known != WellKnownTypes.Regex && known.FullyQualifiedName == type.FullyQualifiedName);
    }

    private static bool Value(IMistType type)
    {
        return !OptionalUnion.IsVoid(type) && (type is ITupleType or EnumType || Primitive(type)
            || (PurityJudge.DefinitionOf(type) is StructType && !TaskResult.IsTask(type)));
    }

    private static bool Reference(IMistType type)
    {
        return !OptionalUnion.IsVoid(type) && (type is FunctionType || TaskResult.IsTask(type)
            || PurityJudge.DefinitionOf(type) is ClassType or AbstractType);
    }
}