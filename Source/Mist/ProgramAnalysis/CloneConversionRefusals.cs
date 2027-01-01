using System.Collections.Immutable;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Storm.Runtime;

namespace Mist.ProgramAnalysis;

/// <summary>
/// Newtypes Requirements 10.4 and 10.2 require body findings to be withheld for the cast site
/// and allow private access to either type: the cloned body is not code the program writes.
/// </summary>
internal static class CloneConversionRefusals
{
    public static readonly IReadOnlyDictionary<CastOperator, ConversionRefusal> None = ImmutableDictionary<CastOperator, ConversionRefusal>.Empty;

    public static IReadOnlyDictionary<CastOperator, ConversionRefusal> Judge(
        IEnumerable<SourceRoot> conversions, Func<SourceRoot, IEnumerable<Diagnostic>> analyze)
    {
        var refusals = new Dictionary<CastOperator, ConversionRefusal>();

        foreach(var root in conversions)
        {
            var conversion = (CastOperator)root.Member!;
            var boundary = AnalysisBoundary.ForBody(root);
            var failure = conversion.BindingFailure
                ?? analyze(root).FirstOrDefault(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error
                    && diagnostic.Number != ProgramAnalysisDiagnostics.InaccessibleMember.Number
                    && boundary.Contains(diagnostic));

            if(failure is not null)
            {
                refusals[conversion] = new ConversionRefusal(failure, MemberAt(BodyWalker.DescendantsAndSelf(root.Root), failure) ?? conversion.ClonesThrough!.Name);
            }
        }

        return refusals;
    }

    internal static string? MemberAt(IEnumerable<object> nodes, Diagnostic failure)
    {
        return nodes.Select<object, (SyntaxNode? Node, string? Name)>(node => node switch
            {
                Expression expression => (expression.Node, Name: Named(expression)),
                ObjectInitializerAssignment assignment => (assignment.Node, Name: assignment.MemberName),
                _ => (Node: null, Name: null),
            })
            .Where(candidate => candidate.Node is not null && candidate.Name is not null)
            .Select(candidate => (candidate.Name, DiagnosticHelper.ResolveLocation(candidate.Node!).Location))
            .Where(candidate => candidate.Location.Contains(failure.Location))
            .OrderBy(candidate => (candidate.Location as SourceRange)?.Length ?? 0)
            .Select(candidate => candidate.Name)
            .FirstOrDefault();
    }

    private static string? Named(Expression expression)
    {
        return expression switch
        {
            FieldReferenceExpression field => field.Field.Name,
            PropertyReferenceExpression property => property.Property.Name,
            ExtensionPropertyAccessExpression extension => extension.Property.Name,
            MemberAccessExpression access => access.MemberName,
            MethodReferenceExpression reference => reference.Method.Name,
            MethodGroupExpression group => group.MemberName,
            FunctionReferenceExpression function => function.Method.Name,
            InvocationExpression { Method: { } method } => method.Name,
            _ => null,
        };
    }
}

internal sealed record ConversionRefusal(Diagnostic Failure, string Member);