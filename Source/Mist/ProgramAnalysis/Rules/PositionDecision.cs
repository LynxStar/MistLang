using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramAnalysis.Rules;

internal static class PositionDecision
{
    public static MistDiagnostic? Coalescing(bool statementPosition)
    {
        return statementPosition ? null : ProgramAnalysisDiagnostics.CoalescingAssignmentNotAStatement;
    }

    public static MistDiagnostic? Reassignment(LocalVariable target)
    {
        return ReadonlyKind(target) is null ? null : ProgramAnalysisDiagnostics.ReadonlyVariableReassigned;
    }

    public static MistDiagnostic? Reassignment(LocalVariable target, object? member)
    {
        return ReadonlyKind(target, member) is null ? null : ProgramAnalysisDiagnostics.ReadonlyVariableReassigned;
    }

    /// <summary>
    /// An extension block's receiver of an owned value stands where <c>this</c> stands in a member of the type
    /// (<see cref="ThisTiers.ExtensionReceiver"/>), so it is as readonly as a class's <c>this</c>: rebinding or replacing it
    /// would leave the caller's value behind with no owner and give the new one none either. Only the fields of a receiver
    /// held by location (<see cref="StructReceivers.ByLocation"/>) may be written and lent.
    /// </summary>
    public static string? ReadonlyKind(LocalVariable target, object? member)
    {
        return ReferenceEquals(target, ThisTiers.ExtensionReceiver(member)) ? "receiver" : ReadonlyKind(target);
    }

    public static string? ReadonlyKind(LocalVariable target)
    {
        return target switch
        {
            { Parameter.Modifier.IsReadonly: true } => "parameter",
            { IsReadonly: true } => "local variable",
            _ => null,
        };
    }

    public static string? ReadonlyReference(Expression expression)
    {
        return expression switch
        {
            LocalReferenceExpression { Local: { IsRef: true } local } when local.IsReadonly || local.Parameter is { Modifier.IsReadonly: true } => local.Name,
            InvocationExpression { Signature: { Modifiers.ReturnsReadonlyRef: true } method } => method.Name,
            IndexExpression { Indexer.Modifiers.ReturnsReadonlyRef: true } => "this[]",
            MemberAccessExpression { Member: PropertyResult { Property: { Modifiers.ReturnsReadonlyRef: true } property } } => property.Name,
            PropertyReferenceExpression { Property: { Modifiers.ReturnsReadonlyRef: true } property } => property.Name,
            _ => null,
        };
    }

    public static string? ByReferenceArgument(ParameterModifier parameter)
    {
        return parameter.Direction switch
        {
            ByRefDirection.In => "passed by reference to an in parameter",
            _ => WritableArgument(parameter),
        };
    }

    public static string? WritableArgument(ParameterModifier parameter)
    {
        return parameter.Direction switch
        {
            ByRefDirection.Ref => "passed as a ref argument",
            ByRefDirection.Out => "passed as an out argument",
            _ => null,
        };
    }

    public static MistDiagnostic? Optional(IMistType inner)
    {
        return OptionalUnion.ContainsVoid(inner) ? ProgramAnalysisDiagnostics.OptionalOfOptional : null;
    }
}