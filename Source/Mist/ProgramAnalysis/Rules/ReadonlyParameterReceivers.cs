using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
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
    public static (LocalReferenceExpression Root, bool CrossesView)? PathOf(Expression? receiver)
    {
        var crossesView = false;
        var needsView = false;
        while(receiver is not null)
        {
            var current = Operands.Unwrapped(receiver);
            if(current is LocalReferenceExpression root)
            {
                return !needsView && root.Local is { IsFailed: false, Parameter.Modifier.IsReadonly: true }
                    ? (root, crossesView)
                    : null;
            }

            if(ReadonlyReceiverPath.IsView(current))
            {
                crossesView = true;
                needsView = false;
            }
            else if(current is InvocationExpression)
            {
                // A by-value result keeps the readonly path only if its receiver is already reached through a view.
                needsView = true;
            }

            receiver = ReadonlyReceiverPath.ReceiverOf(current);
        }

        return null;
    }

    public static string Describe(Expression receiver, LocalReferenceExpression root)
    {
        return ReadonlyReceiverPath.Describe(receiver, root, "parameter");
    }

    public static ReadonlyParameterWrite? WriteThrough(Expression target, bool writableReference = false)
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

        var (root, crossesView) = path;
        if(writableReference
            || location is MemberAccessExpression { Member: FieldResult or PropertyResult { Property.Modifiers.IsRef: true } }
                or IndexExpression { Indexer: null or { Modifiers.IsRef: true } }
                or InvocationExpression
            || crossesView)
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

        return root.Local.Parameter!.Modifier.IsRef || ReadonlyInference.Declared(setter, modifiers).IsReadonly
            ? null
            : new ReadonlyParameterWrite(ProgramAnalysisDiagnostics.ReadonlyParameterSetsProperty, root, receiver, name);
    }
}