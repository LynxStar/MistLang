using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Resolution;

internal sealed partial class ScopeResolver
{
    public IMistType ResolveResultlessFunction(ResultlessFunctionTypeNode node, Scope scope)
    {
        switch(node)
        {
            case EmptyNamedFunctionTypeResultlessFunctionTypeNode named:
                ReportEmptyFunctionList("Func", named.Close, node, scope);
                break;
            case EmptyQualifiedFunctionTypeResultlessFunctionTypeNode qualified:
                ReportEmptyFunctionList("Standard.Func", qualified.Close, node, scope);
                break;
        }

        return ErrorType.Instance;
    }

    private void ReportEmptyFunctionList(string name, Token close, ResultlessFunctionTypeNode node, Scope scope)
    {
        if(FindGenericDefinition(name, 0, scope)?.FullyQualifiedName == WellKnownTypes.Func.FullyQualifiedName
            && (name == "Standard.Func" || !HasOtherVisibleFunc(scope)))
        {
            ReportResolutionFailure(ProgramModelDiagnostics.FunctionTypeNeedsAResult, node, null);
            return;
        }

        context.Diagnostics.ReportAtNodeTyped(ParserDiagnostics.ParseIncomplete, node, new SourceSpan(close.Span.Start, 0),
            null, new TextValue($"'{close.Lexeme}'"), new QuantityValue(close.Start.Line));
        MarkResolutionFailure();
    }

    private bool HasOtherVisibleFunc(Scope scope)
    {
        // An empty list supplies no arity to distinguish a visible user declaration from the Standard family.
        return context.ProgramModel.TypesByFQN.Values
            .Where(type => MistType.StripArity(type.Name) == "Func" && type.FullyQualifiedName != WellKnownTypes.Func.FullyQualifiedName)
            .Select(type => type.Name)
            .Distinct(StringComparer.Ordinal)
            .Any(name => TryLookupType(name, scope) is { } type && type.FullyQualifiedName != WellKnownTypes.Func.FullyQualifiedName);
    }
}