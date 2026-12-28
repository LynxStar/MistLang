using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Packed;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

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

        if(EnumSemantics.IsObject(target) && !OptionalUnion.IsVoid(source))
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

        if(source.FullyQualifiedName == WellKnownTypes.Regex.FullyQualifiedName && target.FullyQualifiedName == WellKnownTypes.String.FullyQualifiedName)
        {
            return ValueConversion.RegexText;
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

        if(ConversionRelation.WidensToUnknownArguments(source, target)
            || (source is FunctionType && target is ClassType && ConversionRelation.IsWithinAsItself(source, target)))
        {
            return ValueConversion.Upcast;
        }

        if(PurityJudge.DefinitionOf(source) is MemberType && PurityJudge.DefinitionOf(target) is MemberType
            && (ConversionRelation.Inherits(source, target)
                || (target is ConstructedType { Definition: AbstractType } && MemberInheritance.Contracts(source).Any(contract => TypeIdentity.Same(contract, target)))))
        {
            return ValueConversion.Upcast;
        }

        return null;
    }

    public static bool DifferentDelegates(IMistType from, IMistType to)
    {
        return from is FunctionType source && to is FunctionType target
            && !Defaultability.ClosingComparer.Equals(source.ClrDelegateType, target.ClrDelegateType);
    }

    public static List<(ValueConversion Kind, IMistType To)>? Route(IMistType from, IMistType to,
        object? origin = null, bool explicitCast = false, IUnionRepresentation? representation = null)
    {
        var source = Requirement.Unrefined(from);
        var target = Requirement.Unrefined(to);
        if(explicitCast && PackedCasts.Packed(source, OptionalUnion.InnerType(target) ?? target) is not null)
        {
            if(PackedCasts.Refusal(source, OptionalUnion.InnerType(target) ?? target) is not null)
            {
                return null;
            }

            if(PackedStorage.IsPacked(source))
            {
                return [(ValueConversion.PackNumber, to)];
            }

            return OptionalUnion.InnerType(target) is not null ? [(ValueConversion.UnpackNumber, to)] : null;
        }

        if((explicitCast && OperatorAdmissibility.IsNumeric(source) && OperatorAdmissibility.IsNumeric(target))
            || (origin is LiteralExpression or UnaryExpression { OperatorKind: UnaryOperatorKind.Negate, Operand: LiteralExpression }
                && Requirement.IsIntegral(source) && Requirement.IsIntegral(target)
                && (Direct(from, to) is ValueConversion.Retype or ValueConversion.Widen
                    || (ConstantConversion.IntegerConstant((Expression)origin) is { } number && ConstantConversion.Fits(number, from, to)))))
        {
            return [(ValueConversion.Number, to)];
        }

        if(explicitCast && source is EnumType && EnumSemantics.Payload(source) is { } payloadType
            && OperatorAdmissibility.IsNumeric(target) && OperatorAdmissibility.IsNumeric(payloadType))
        {
            return TypeIdentity.Same(payloadType, to) ? [(ValueConversion.EnumValue, to)]
                : [(ValueConversion.EnumValue, payloadType), (ValueConversion.Number, to)];
        }

        if(CloneConversions.StorageChange(source, target))
        {
            return [(ValueConversion.Storage, to)];
        }

        if(CloneConversions.ToSource(from, to) is not null)
        {
            return [(ValueConversion.Clone, to)];
        }

        if(ConversionRelation.CloneSourceOf(from) is { } parent && CloneConversions.Backing(from) is { } field
            && (OperatorAdmissibility.IsNumeric(target) || TypeIdentity.Same(field.Type, target))
            && CloneConversions.ToSource(from, parent) is not null && Route(parent, to, explicitCast: explicitCast, representation: representation) is { } underlying)
        {
            return [(ValueConversion.Clone, parent), .. underlying];
        }

        if((source is not FunctionType || target is not FunctionType || DifferentDelegates(source, target))
            && !DelegateShape.UsesReferences(source) && !DelegateShape.UsesReferences(target)
            && DelegateShape.Of(source) is { } left && DelegateShape.Of(target) is { } right && DelegateShape.SameShape(left, right))
        {
            return [(ValueConversion.Delegate, to)];
        }

        if(Direct(from, to) is { } direct)
        {
            return [(direct, to)];
        }

        if(Requirement.Unrefined(from) is EnumType enumeration && EnumClosings.Underlying(enumeration) is { } backing
            && !TypeIdentity.Same(enumeration, backing)
            && (to is not UnionType alternatives || !alternatives.Constituents.Any(part => TypeIdentity.Same(part, enumeration)))
            && Route(backing, to, explicitCast: explicitCast, representation: representation) is { } rest)
        {
            return [(ValueConversion.EnumValue, backing), .. rest];
        }

        if(source is ITupleType input && target is ITupleType output && input.ElementTypes.Count == output.ElementTypes.Count
            && input.ElementTypes.Zip(output.ElementTypes).All(pair => Route(pair.First, pair.Second, representation: representation) is not null))
        {
            return [(ValueConversion.Tuple, to)];
        }

        if(target is not UnionType union)
        {
            return null;
        }

        var payload = OptionalUnion.InnerType(union);
        if(source is UnionType parts)
        {
            if(payload is null && parts.Constituents.All(part => union.Constituents.Any(held => TypeIdentity.Same(part, held))))
            {
                return [(ValueConversion.Spread, to)];
            }

            if(PresentSource(from, to, representation) is not null)
            {
                return [(ValueConversion.MapPresent, to)];
            }

            return OptionalUnion.InnerType(parts) is null && parts.Constituents.All(part => Route(part, to, representation: representation) is not null)
                ? [(ValueConversion.MapUnion, to)] : null;
        }

        if(OptionalUnion.IsVoid(source) && payload is not null)
        {
            return [(ValueConversion.Absent, to)];
        }

        if(!Value(source) && !Reference(source) && source is not (QualifiedType or UnknownType))
        {
            return null;
        }

        var into = payload is null ? ValueConversion.Enter : ValueConversion.Present;
        if((payload ?? Entered(UnionConversion.Bind(representation, from, union, origin as Expression), representation)) is not { } destination)
        {
            return null;
        }

        if(TypeIdentity.Same(from, destination))
        {
            return [(into, to)];
        }

        return Route(from, destination, representation: representation) is { } first ? [.. first, (into, to)] : null;
    }

    public static IMistType? GuardedPayload(IMistType type)
    {
        var source = Requirement.Unrefined(type);
        return OptionalUnion.InnerType(source) ?? (Reference(source) ? type : null);
    }

    public static IMistType? PresentSource(IMistType from, IMistType to, IUnionRepresentation? representation = null)
    {
        return OptionalUnion.InnerType(Requirement.Unrefined(from)) is { } payload
            && Requirement.Unrefined(to) is UnionType union && OptionalUnion.ContainsVoid(union)
            && Route(payload, to, representation: representation) is not null ? payload : null;
    }

    public static IMistType? Entered(UnionConversion conversion, IUnionRepresentation? representation = null)
    {
        var (from, union, entries) = conversion;
        if(!ContractImplication.HasRefinement(union) && entries.FirstOrDefault(entry => entry.Outcome == EntryOutcome.Selected) is { } selected)
        {
            return selected.Constituent;
        }

        if(union.Constituents.FirstOrDefault(part => TypeIdentity.Same(from, part)) is { } exact)
        {
            return exact;
        }

        var admitting = union.Constituents.Where(part => !OptionalUnion.IsVoid(Requirement.Unrefined(part)) && Route(from, part, representation: representation) is not null);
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

        var entry = input is UnionType && tested is FunctionType;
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