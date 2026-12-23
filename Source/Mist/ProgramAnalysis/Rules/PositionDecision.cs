using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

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

    public static MistDiagnostic? Reassignment(LocalVariable target, object? member, CloneDerivation clones)
    {
        return ReadonlyKind(target, member, clones) is null ? null : ProgramAnalysisDiagnostics.ReadonlyVariableReassigned;
    }

    public static string? ReadonlyKind(LocalVariable target, object? member, CloneDerivation clones)
    {
        return ReferenceEquals(target, ExtensionReceiver(member)) && OwnedTypes.IsOwnedValue(target.Type, clones) ? "receiver" : ReadonlyKind(target);
    }

    public static LocalVariable? ExtensionReceiver(object? member)
    {
        var block = member switch
        {
            Method method => (method.SourceDeclaration ?? method).DeclaringBlock,
            Property property => property.DeclaringBlock,
            _ => null,
        };

        return block?.Receiver;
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
            _ when IsReadonlySpanElement(expression) => "this[]",
            MemberAccessExpression { Member: PropertyResult { Property: { Modifiers.ReturnsReadonlyRef: true } property } } => property.Name,
            PropertyReferenceExpression { Property: { Modifiers.ReturnsReadonlyRef: true } property } => property.Name,
            _ => null,
        };
    }

    /// <summary>
    /// The struct a property or indexer write changes, which C# therefore requires to be a variable. A setter that is
    /// readonly, or belongs to a readonly struct, is called on any value.
    /// </summary>
    public static Expression? ReceiverSet(Expression target)
    {
        var (receiver, setter, modifiers) = target switch
        {
            MemberAccessExpression { Member: PropertyResult { Property: var property }, Receiver: var holder } => (holder, property.Setter, property.Modifiers),
            IndexExpression { Indexer: { } indexer, Receiver: var holder } => (holder, indexer.Setter, indexer.Modifiers),
            _ => default,
        };

        return setter is { IsInit: false, IsClrReadonly: false } && !modifiers.IsStatic && !ReadonlyInference.Declared(setter, modifiers).IsReadonly
            && PurityJudge.DefinitionOf(receiver.Type) is not StructType { IsReadonly: true } && OwnedTypes.IsValue(Requirement.Unrefined(receiver.Type))
            ? receiver
            : null;
    }

    public static bool IsReadonlySpanElement(Expression expression)
    {
        return expression is IndexExpression index && !Indexability.IsRange(index.Index.Type)
            && Requirement.Unrefined(index.Receiver.Type) is ConstructedType { Definition.FullyQualifiedName: var name } && name == WellKnownTypes.ReadOnlySpan.FullyQualifiedName;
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