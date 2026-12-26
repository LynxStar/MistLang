using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// <see cref="ConstantConversion"/> admits fitting integer constants beyond ordinary implicit conversions.
/// Refinement predicates belong to the refinement prover; this decision checks their base conversion only
/// and admits values against a predicate refused at its declaration to avoid a second complaint.
/// </summary>
internal static class Assignability
{
    public static MistDiagnostic? Judge(ValueTarget target, TypeInterner interner)
    {
        return target.RequiresIdentity ? JudgeByReference(target.From, target.To)
            : target.Value is { } value
            ? Judge(value, target.To, interner) ?? Boxing(value.Type, target.To, interner)
            : Judge(target.From, target.To, interner) ?? Boxing(target.From, target.To, interner);
    }

    public static MistDiagnostic? JudgeSlot(ValueTarget target, TypeInterner interner)
    {
        if(PriorFailure.RejectedNewtype(target.From) || PriorFailure.RejectedNewtype(target.To))
        {
            return null;
        }

        var diagnostic = Judge(target, interner);

        return diagnostic == ProgramAnalysisDiagnostics.NoImplicitConversion && !target.RequiresIdentity
            && Judge(target.From, target.To, interner) == diagnostic
            && WidensRefinement(target.Value ?? new ElementReadExpression(target.At!, target.From), target.To, interner)
                ? null
                : diagnostic;
    }

    public static bool WidensRefinement(Expression value, IMistType target, TypeInterner interner)
    {
        return ConversionClassifier.WidensRefinement(value.Type, target, interner) && TupleRefinementSites.Enters(value, target, interner);
    }

    public static MistDiagnostic? Judge(Expression value, IMistType target, TypeInterner interner)
    {
        var diagnostic = Judge(value.Type, target, interner, ConstantConversion.IntegerConstant(value));

        return diagnostic is not null && FitsTuple(value, target, interner) ? null : diagnostic;
    }

    public static SlotValue[] Reported(MistDiagnostic diagnostic, IMistType from, IMistType to, TypeInterner interner)
    {
        var types = new SlotValue[] { DiagnosticSnapshot.Type(from), DiagnosticSnapshot.Type(to) };
        return diagnostic == ProgramAnalysisDiagnostics.NoImplicitConversion ? [.. types, Remedy(from, to, interner)] : types;
    }

    public static OptionalValue Remedy(IMistType from, IMistType to, TypeInterner interner)
    {
        var combines = LiteralBinder.ArrayElementType(ConversionRelation.Unrefined(from)) is { } element && from is ConstructedType array
            && FlagsTarget.Enum(element, interner) is { } flags
            && ReferenceEquals(flags, FlagsTarget.Of(to, item => interner.GetOrCreateConstructedType(array.Definition, [item, .. array.TypeArguments.Skip(1)]), interner));

        return new OptionalValue(SlotKind.Text, combines ? new TextValue("Join the members with '|' or write 'default'") : null);
    }

    /// <summary>
    /// An operand of <c>==</c>, <c>!=</c> or a cast builds a combination only beside the enum itself or a refinement of it,
    /// so an optional one, which <see cref="Remedy"/> admits, gets no advice here.
    /// </summary>
    public static OptionalValue OperandRemedy(IMistType operand, IMistType expected, TypeInterner interner)
    {
        return FlagsTarget.Enum(expected, interner) is { } flags ? Remedy(operand, flags, interner) : new OptionalValue(SlotKind.Text, null);
    }

    internal static bool FitsTuple(Expression value, IMistType target, TypeInterner interner)
    {
        return TupleLiteralConversion.Fits(value, target, interner,
            (element, slot) => Boxing(element.Type, slot, interner) is null ? null : false);
    }

    public static MistDiagnostic? Judge(IMistType from, IMistType to, TypeInterner interner, Int128? integerConstant = null)
    {
        var kind = ConversionClassifier.Classify(from, to, interner);

        if(kind is ConversionKind.Identity or ConversionKind.Implicit or ConversionKind.Unclassified
            || AwaitsRefinementProof(from, to, interner))
        {
            return null;
        }

        if(kind == ConversionKind.Explicit)
        {
            return ProgramAnalysisDiagnostics.CastRequired;
        }

        return integerConstant is { } constant && ConstantConversion.Fits(constant, from, to)
            ? null
            : ProgramAnalysisDiagnostics.NoImplicitConversion
            ;
    }

    /// <summary>
    /// A ref struct converts to what is not one, an interface it implements or the top type, only by boxing, which
    /// ref-structs Requirement 3.11 refuses where the conversion happens. A copy to a base struct boxes nothing. Kept apart from
    /// <see cref="Judge(IMistType, IMistType, TypeInterner, Int128?)"/> because overload pairing also asks that whether a
    /// conversion exists at all. A union boxes where every constituent the ref struct enters does; one holding a ref struct is
    /// refused where it is written.
    /// </summary>
    public static MistDiagnostic? Boxing(IMistType from, IMistType to, TypeInterner interner)
    {
        if(InheritedAbstracts.Withholds(from, to))
        {
            return ProgramAnalysisDiagnostics.NoImplicitConversion;
        }

        return RefStructs.Is(from) && Boxes(from, to, interner) ? ProgramAnalysisDiagnostics.RefStructBoxed : null;
    }

    private static bool Boxes(IMistType from, IMistType to, TypeInterner interner)
    {
        if(RefStructs.Is(to) || Unrefined(to) is TypeParameter || ConversionClassifier.Classify(from, to, interner) != ConversionKind.Implicit)
        {
            return false;
        }

        if(ConversionClassifier.Normalized(to, interner) is not UnionType union)
        {
            return PurityJudge.DefinitionOf(to) is not StructType || !ConversionRelation.Inherits(from, Unrefined(to));
        }

        var entered = union.Constituents.Where(constituent => ConversionClassifier.IsImplicit(from, constituent, interner)).ToList();
        return entered.Count > 0 && entered.TrueForAll(constituent => Boxes(from, constituent, interner));
    }

    public static MistDiagnostic? JudgeBareReturn(IMistType result)
    {
        return ConversionRelation.Unrefined(result) is var produced && (produced is ErrorType or NotProjectedType || OptionalUnion.IsVoid(produced))
            ? null
            : ProgramAnalysisDiagnostics.ReturnNeedsValue;
    }

    public static bool Identical(IMistType left, IMistType right)
    {
        return ReferenceEquals(left, right) || ConversionRelation.IsIdentity(left, right);
    }

    public static MistDiagnostic? JudgeSwap(IMistType left, IMistType right)
    {
        return Identical(SpreadProjection.OneElement(left), SpreadProjection.OneElement(right)) ? null : ProgramAnalysisDiagnostics.SwapTypesDiffer;
    }

    public static MistDiagnostic? JudgeByReference(IMistType location, IMistType parameter)
    {
        location = ConversionRelation.Unrefined(location);
        parameter = ConversionRelation.Unrefined(parameter);

        return location is ErrorType or NotProjectedType || parameter is ErrorType or NotProjectedType || Identical(location, parameter)
            ? null : ProgramAnalysisDiagnostics.NoImplicitConversion;
    }

    public static MistDiagnostic? JudgeAbstractArgument(IMistType from, IMistType to, IMistType declared)
    {
        return RequiresErasedArgumentView(from, to, declared)
            ? ProgramAnalysisDiagnostics.NoImplicitConversion
            : null;
    }

    private static bool RequiresErasedArgumentView(IMistType from, IMistType to, IMistType declared)
    {
        var target = Ancestry.Unwrap(to);
        if(OptionalUnion.InnerType(target) is { } inner)
        {
            return RequiresErasedArgumentView(OptionalUnion.InnerType(Ancestry.Unwrap(from)) ?? from, inner,
                OptionalUnion.InnerType(Ancestry.Unwrap(declared)) ?? declared);
        }

        if(target is not ITupleType toTuple || Ancestry.Unwrap(from) is not ITupleType fromTuple
            || fromTuple.ElementTypes.Count != toTuple.ElementTypes.Count)
        {
            return AbstractCallTypes.RequiresNominalConstruction(declared, to) && RequiresUnknownView(from, to);
        }

        var declaredElements = (Ancestry.Unwrap(declared) as ITupleType)?.ElementTypes;
        for(var i = 0; i < toTuple.ElementTypes.Count; i++)
        {
            if(RequiresErasedArgumentView(fromTuple.ElementTypes[i], toTuple.ElementTypes[i], declaredElements?.ElementAtOrDefault(i) ?? declared))
            {
                return true;
            }
        }

        return false;
    }

    public static bool RequiresUnknownView(IMistType from, IMistType to)
    {
        if(Unrefined(to) is not ConstructedType { Definition: ClassType } target || !TypeParameterOccurrences.BearsUnknown(target))
        {
            return false;
        }

        var seen = new HashSet<IMistType>(ReferenceEqualityComparer.Instance);
        var pending = new Queue<IMistType>([from]);
        while(pending.TryDequeue(out var current))
        {
            var type = Unrefined(current);
            if(Identical(type, target))
            {
                return false;
            }

            if(ConversionRelation.WidensToUnknownArguments(type, target))
            {
                return true;
            }

            if(!seen.Add(type is ConstructedType construction ? construction.Definition : type))
            {
                continue;
            }

            var bases = type is TypeParameter parameter
                ? parameter.ConstraintsList.OfType<TypeConstraint>().Select(constraint => constraint.ConstraintType)
                : ConversionRelation.Bases(type);
            foreach(var @base in bases)
            {
                pending.Enqueue(@base);
            }
        }

        return false;
    }

    public static MistDiagnostic? JudgeSelection(int implicitOperatorCount)
    {
        return implicitOperatorCount > 1 ? ProgramAnalysisDiagnostics.AmbiguousImplicitConversion : null;
    }

    private static bool AwaitsRefinementProof(IMistType from, IMistType to, TypeInterner interner)
    {
        var constituents = to is UnionType union ? union.Constituents : [to];

        return constituents.Any(constituent => Comparability.IsRefused(constituent) || (constituent is RefinedType refined
            && ConversionClassifier.Classify(from, Unrefined(refined), interner) is ConversionKind.Identity or ConversionKind.Implicit));
    }

    private static IMistType Unrefined(IMistType type)
    {
        return type is RefinedType refined ? Unrefined(refined.BaseType) : type;
    }
}