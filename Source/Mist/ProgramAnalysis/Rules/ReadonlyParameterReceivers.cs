using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramAnalysis.Rules;

internal readonly record struct ReadonlyParameterWrite(
    MistDiagnostic Diagnostic, LocalReferenceExpression Root, Expression Receiver, string Member)
{
    public void Report(AnalysisContext context, Expression target)
    {
        context.Report(Diagnostic, target.Node, [target], new NameValue(Member), new NameValue(ReadonlyParameterReceivers.Describe(Receiver, Root)));
    }
}

internal static class ReadonlyParameterReceivers
{
    public static (LocalReferenceExpression Root, bool CrossesViewOrCall)? PathOf(Expression? receiver)
    {
        return ReadonlyReceiverPath.PathOf(receiver, static local => local is { IsFailed: false, Parameter.Modifier.IsReadonly: true });
    }

    public static string Describe(Expression receiver, LocalReferenceExpression root)
    {
        return ReadonlyReceiverPath.Describe(receiver, root, "parameter");
    }

    /// <summary>
    /// The reference rules judge each use of a value of an owned type by the tier its holder provides, so a call
    /// or a setter on a <c>readonly ref</c> parameter of such a type is refused there (ownership-system
    /// Requirement 4.2). A <c>readonly ref</c> parameter of any other type has no tier, so the readonly rule holds
    /// it as it holds a readonly parameter passed by value (readonly-contexts Requirements 14.2 and 14.4).
    /// </summary>
    public static bool LeftToReferenceRules(LocalVariable root, CloneDerivation clones)
    {
        return root.Parameter is { Modifier.IsRef: true } && OwnedTypes.IsOwnedType(root.Type, clones);
    }

    public static ReadonlyParameterWrite? WriteThrough(Expression target, CloneDerivation clones, bool writableReference = false)
    {
        var location = Operands.Unwrapped(target);
        var name = location switch
        {
            MemberAccessExpression access => access.MemberName,
            ExtensionPropertyAccessExpression extension => extension.Property.Name,
            IndexExpression => "this[]",
            InvocationExpression { Signature.Modifiers.IsRef: true } call => call.Signature!.Name,
            _ => null,
        };

        if(name is null || (location is IndexExpression { Indexer: null } index && Indexability.IsRange(index.Index.Type)))
        {
            return null;
        }

        var receiver = ReadonlyReceiverPath.ReceiverOf(location);
        if(receiver is null || PathOf(receiver) is not { } path)
        {
            return null;
        }

        var (root, crossesViewOrCall) = path;
        if(writableReference
            || location is MemberAccessExpression { Member: FieldResult or PropertyResult { Property.Modifiers.IsRef: true } }
                or IndexExpression { Indexer: null or { Modifiers.IsRef: true } }
                or InvocationExpression
            || crossesViewOrCall)
        {
            return new ReadonlyParameterWrite(ProgramAnalysisDiagnostics.FieldAssignedOnReadonlyParameter, root, receiver, name);
        }

        var (setter, modifiers) = location switch
        {
            MemberAccessExpression { Member: PropertyResult { Property: { } property } } => (property.Setter, property.Modifiers),
            ExtensionPropertyAccessExpression { Property: var property } => (property.Setter, property.Modifiers),
            IndexExpression { Indexer: { } indexer } => (indexer.Setter, indexer.Modifiers),
            _ => default,
        };

        return LeftToReferenceRules(root.Local, clones) || ReadonlyInference.Declared(setter, modifiers).IsReadonly
            ? null
            : new ReadonlyParameterWrite(ProgramAnalysisDiagnostics.ReadonlyParameterSetsProperty, root, receiver, name);
    }
}