using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

internal static class OperatorDecision
{
    public static MistDiagnostic? Binary(
        BinaryOperatorKind kind, IMistType left, IMistType right, Func<WellKnownType, IMistType> wellKnown)
    {
        if(OperatorAdmissibility.ResultType(kind, left, right, wellKnown) is not null)
        {
            return null;
        }

        return left is UnknownType || right is UnknownType
            ? ProgramAnalysisDiagnostics.UnknownHasNoOperators : ProgramAnalysisDiagnostics.OperatorNotApplicable;
    }

    public static MistDiagnostic? Increment(IMistType target, BinaryOperatorKind kind, Func<WellKnownType, IMistType> wellKnown)
    {
        if(CompoundAssignmentBinder.Increments(target))
        {
            return Binary(kind, target, wellKnown(WellKnownTypes.Int32), wellKnown);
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
        return new SequenceValue(SlotKind.Symbol, [.. tied.Select(candidate => DiagnosticSnapshot.Symbol(candidate.Declaration, OperatorSelection.Describe(candidate)))]);
    }

    public static MistDiagnostic? Conditional(IMistType receiver)
    {
        return OptionalUnion.AdmitsConditionalAccess(receiver) ? null : ProgramAnalysisDiagnostics.ConditionalAccessOnNonOptional;
    }

    /// <summary>
    /// Judges only a left operand whose representation is a value that cannot be absent. optional-types Requirements 4.4 and
    /// 5.7 name every type without <c>void</c>, but a reference is still admitted because banked programs coalesce one, and a
    /// struct with a value-dependent parameter is a reference when it is closed over <c>unknown</c>.
    /// </summary>
    public static MistDiagnostic? Coalescing(IMistType left, bool assigns)
    {
        if(!IsAlwaysPresentValue(Requirement.Unrefined(left)))
        {
            return null;
        }

        return assigns ? ProgramAnalysisDiagnostics.CoalescingAssignmentToNonOptional : ProgramAnalysisDiagnostics.CoalescingNonOptional;
    }

    public static MistDiagnostic? Member(IMistType receiver)
    {
        return receiver is UnknownType ? ProgramAnalysisDiagnostics.UnknownHasNoMembers : null;
    }

    private static bool IsAlwaysPresentValue(IMistType type)
    {
        return type switch
        {
            ITupleType => true,
            StructType definition => !definition.TypeParametersList.Exists(parameter => parameter.IsDependent),
            ConstructedType { Enclosing: null, Definition: StructType definition } => IsAlwaysPresentValue(definition),
            _ => false,
        };
    }
}