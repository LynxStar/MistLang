using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

internal sealed class FlagReadAnalyzer : IProgramAnalyzer
{
    public string Id => "flag-read";

    public void Analyze(AnalysisContext context)
    {
        var arguments = SourceAttributes.Of(context.Types, context.Extensions)
            .SelectMany(attribute => attribute.PositionalArguments.Concat(attribute.NamedArguments.Select(argument => argument.Value)))
            .ToArray();
        foreach(var argument in arguments)
        {
            var unsupported = BodyWalker.DescendantsAndSelf(argument).OfType<Expression>().FirstOrDefault(expression =>
                EnumClosings.Declared(PackedStorage.Unwrap(expression.Type)) is { Packing: not null, WhyNotAmbient: { } whyNot } && whyNot() is not null);
            if(unsupported is not null)
            {
                context.Report(ProgramAnalysisDiagnostics.InvalidPackedStorage, unsupported.Node, [unsupported],
                    new TextValue("C# attribute arguments cannot hold this packed enum because its representation is a struct"));
            }
        }

        var attributes = arguments.SelectMany(BodyWalker.DescendantsAndSelf);
        foreach(var node in context.Nodes.Concat(attributes).Distinct())
        {
            if(node is Expression expression && Refusal(expression) is { } reason)
            {
                context.Report(ProgramAnalysisDiagnostics.LegacyFlagsSyntax, expression.Node, [expression], new TextValue(reason));
            }
        }
    }

    internal static string? Refusal(Expression expression)
    {
        return expression switch
        {
            FlagReadExpression => "Bracket flag tests are removed; write 'x is E.Member', or '(x & wanted) == wanted' for a variable mask",
            CompoundAssignmentExpression { Value: FlagChangeExpression } => "Bracket flag updates are removed; write 'x |= wanted' to turn flags on or 'x &= ~wanted' to turn them off",
            FlagsLiteralExpression => "Array literals are not flags values; join members with '|' or write 'default'",
            _ => null,
        };
    }
}