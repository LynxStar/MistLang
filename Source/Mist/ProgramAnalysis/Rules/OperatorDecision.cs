using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

internal static class OperatorDecision
{
    public static MistDiagnostic? Binary(
        BinaryOperatorKind kind, IMistType left, IMistType right, Func<WellKnownType, IMistType> wellKnown, TypeInterner? interner = null,
        IReadOnlyList<Int128?>? constants = null)
    {
        if(OperatorAdmissibility.ResultType(kind, left, right, wellKnown, interner, constants) is not null)
        {
            return null;
        }

        return left is UnknownType || right is UnknownType
            ? ProgramAnalysisDiagnostics.UnknownHasNoOperators : ProgramAnalysisDiagnostics.OperatorNotApplicable;
    }

    public static OptionalValue Remedy(BinaryOperatorKind kind, IMistType left, IMistType right, TypeInterner interner)
    {
        if(BitwiseOperators.IsBinary(kind) && (EnumClosings.Declared(OperatorAdmissibility.Underlying(left)) is not null || EnumClosings.Declared(OperatorAdmissibility.Underlying(right)) is not null))
        {
            return new OptionalValue(SlotKind.Text, new TextValue("Use a packed enum for flags"));
        }

        if(kind is not (BinaryOperatorKind.Equal or BinaryOperatorKind.NotEqual))
        {
            return new OptionalValue(SlotKind.Text, null);
        }

        var ofLeft = Assignability.OperandRemedy(left, right, interner);

        return ofLeft.Value is null ? Assignability.OperandRemedy(right, left, interner) : ofLeft;
    }

    public static MistDiagnostic? Increment(IMistType target, BinaryOperatorKind kind, Func<WellKnownType, IMistType> wellKnown)
    {
        if(CompoundAssignmentBinder.Increments(target))
        {
            return Binary(kind, target, wellKnown(WellKnownTypes.Int32), wellKnown, constants: [null, 1]);
        }

        return target is UnknownType ? ProgramAnalysisDiagnostics.UnknownHasNoOperators : ProgramAnalysisDiagnostics.OperatorNotApplicable;
    }

    public static MistDiagnostic? Unary(UnaryOperatorKind kind, IMistType operand)
    {
        if(OperatorAdmissibility.UnaryResultType(kind, operand) is not null)
        {
            return null;
        }

        return operand is UnknownType
            ? ProgramAnalysisDiagnostics.UnknownHasNoOperators : ProgramAnalysisDiagnostics.OperatorNotApplicable;
    }

    /// <summary>
    /// Operator ties use the method-call diagnostic (standard-library Requirement 14.2). Qualify candidates
    /// by owner because distinct owners can declare identical parameter lists.
    /// </summary>
    public static MistDiagnostic? Tie(IReadOnlyList<ClosedOperator> tied)
    {
        return tied.Count > 1 ? ProgramModelDiagnostics.AmbiguousOverload : null;
    }

    public static SymbolValue Callee(IReadOnlyList<ClosedOperator> tied, string spelling)
    {
        return new SymbolValue(string.Join("|", tied.Select(candidate => DiagnosticSnapshot.Symbol(candidate.Declaration, "").Identity)), spelling);
    }

    public static SequenceValue Signatures(IReadOnlyList<ClosedOperator> tied)
    {
        return new SequenceValue(SlotKind.Symbol, [.. tied.Zip(OperatorSelection.DescribeTied(tied), (candidate, spelled) => DiagnosticSnapshot.Symbol(candidate.Declaration, spelled))]);
    }

    public static MistDiagnostic? Conditional(IMistType receiver)
    {
        return OptionalUnion.AdmitsConditionalAccess(receiver) ? null : ProgramAnalysisDiagnostics.ConditionalAccessOnNonOptional;
    }

    /// <summary>
    /// optional-types Requirements 4.4 and 5.7 name every left operand whose type has no <c>void</c>. This judges only a
    /// struct, a tuple or a union, because banked programs coalesce a reference, and it admits those that programs do coalesce:
    /// the CLR <c>Nullable</c>, which can be absent; a struct closed over <c>unknown</c>, which is a reference view, so one
    /// with a value-dependent parameter is never judged; a union with a type parameter, which a closing can make optional;
    /// and <c>Void</c> under <c>??</c>, though not under <c>??=</c>.
    /// </summary>
    public static MistDiagnostic? Coalescing(IMistType left, bool assigns)
    {
        var type = Requirement.Unrefined(left);

        if(!IsJudgedValue(type) || (!assigns && OptionalUnion.IsVoid(type)))
        {
            return null;
        }

        return assigns ? ProgramAnalysisDiagnostics.CoalescingAssignmentToNonOptional : ProgramAnalysisDiagnostics.CoalescingNonOptional;
    }

    public static MistDiagnostic? Member(IMistType receiver)
    {
        return receiver is UnknownType ? ProgramAnalysisDiagnostics.UnknownHasNoMembers : null;
    }

    private static bool IsJudgedValue(IMistType type)
    {
        return type switch
        {
            ITupleType => true,
            UnionType union => !union.Constituents.Any(MayBeVoid),
            StructType definition => !definition.TypeParametersList.Exists(parameter => parameter.IsDependent),
            ConstructedType { Definition: StructType { ClrMetadataName: "System.Nullable`1" } } => false,
            ConstructedType { Enclosing: null, Definition: StructType definition } => IsJudgedValue(definition) && !TypeParameterOccurrences.BearsUnknown(type),
            _ => false,
        };
    }

    private static bool MayBeVoid(IMistType constituent)
    {
        return Requirement.Unrefined(constituent) switch
        {
            IQualifiedType qualified => MayBeVoid(qualified.ReferentType),
            UnionType union => union.Constituents.Any(MayBeVoid),
            TypeParameter or ErrorType or NotProjectedType => true,
            var type => OptionalUnion.IsVoid(type),
        };
    }
}