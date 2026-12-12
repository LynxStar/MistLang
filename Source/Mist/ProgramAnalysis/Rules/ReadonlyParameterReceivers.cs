using Mist.Common.Diagnostics;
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
    public static LocalReferenceExpression? RootOf(Expression? receiver)
    {
        return ReadonlyReceiverPath.RootOf(receiver, IsParameter, followValueCalls: false);
    }

    public static string Describe(Expression receiver, LocalReferenceExpression root)
    {
        return ReadonlyReceiverPath.Describe(receiver, root, "parameter");
    }

    public static ReadonlyParameterWrite? WriteThrough(Expression target, bool writableReference = false)
    {
        var location = Operands.Unwrapped(target);
        var receiver = ReadonlyReceiverPath.ReceiverOf(location, followValueCalls: false);
        if(receiver is null || RootOf(receiver) is not { } root)
        {
            return null;
        }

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

        if(writableReference
            || location is MemberAccessExpression { Member: FieldResult or PropertyResult { Property.Modifiers.IsRef: true } }
                or IndexExpression { Indexer: null or { Modifiers.IsRef: true } }
                or InvocationExpression
            || ReadonlyReceiverPath.CrossesView(receiver))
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

    private static bool IsParameter(LocalVariable local)
    {
        return local is { IsFailed: false, Parameter.Modifier.IsReadonly: true };
    }
}