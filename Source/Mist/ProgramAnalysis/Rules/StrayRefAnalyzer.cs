using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// An argument written <c>ref</c> for a parameter not declared <c>ref</c> (ref-parameters Requirements 2.3 and 14.3).
/// Judged here because overload selection compares passing modes only between candidates, never for a lone one. A
/// constructor constraint names types alone and cannot take one by reference, so any <c>ref</c> there is stray. A call
/// of a function value is not judged: its type does not say that a .NET delegate declared the parameter <c>in</c>.
/// </summary>
internal sealed class StrayRefAnalyzer : IProgramAnalyzer
{
    public string Id => "ref-arguments";

    public void Analyze(AnalysisContext context)
    {
        foreach(var node in context.Nodes)
        {
            switch(node)
            {
                case InvocationExpression { ParameterTypes: not null, Parameters: not null } call when !context.HasFailure(call.Receiver):
                    Report(context, Of(call.Arguments, call.Parameters, call.WrittenRef));
                    break;

                case NewExpression { Constructor: { } constructor } creation:
                    Report(context, Of(creation.Arguments, constructor.ParametersList, creation.WrittenRef));
                    break;

                case NewExpression { Type: TypeParameter { HasInvalidConstraints: false } } creation when creation.WrittenRef.Contains(true) && !IsRefused(context, creation):
                    Report(context, Of(creation.Arguments, null, creation.WrittenRef));
                    break;
            }
        }

        foreach(var root in context.Bodies)
        {
            if(root is { Member: Constructor { ChainedConstructor: { } chained } constructor, Root: Expression argument })
            {
                Report(context, Of(constructor.ChainArgumentsList, chained.ParametersList, constructor.ChainWrittenRef)
                    .Where(stray => ReferenceEquals(stray.Argument, argument)));
            }
        }
    }

    private static bool IsRefused(AnalysisContext context, NewExpression creation)
    {
        return context.Nodes.Any(node => node is ErrorExpression refusal && ReferenceEquals(refusal.Node, creation.Node));
    }

    internal static IEnumerable<StrayRef> Of(
        IReadOnlyList<Expression> arguments, IReadOnlyList<Parameter>? parameters, IReadOnlyList<bool> written)
    {
        for(var i = 0; i < arguments.Count && i < written.Count; i++)
        {
            if(!written[i])
            {
                continue;
            }

            if(parameters is null)
            {
                yield return new StrayRef(arguments[i], null, i);
                continue;
            }

            var slot = ValuePack.SlotOf(parameters, arguments.Count, i);
            if(slot >= 0 && slot < parameters.Count && parameters[slot] is { Modifier.IsRef: false, IsFailed: false } parameter)
            {
                yield return new StrayRef(arguments[i], parameter, i);
            }
        }
    }

    private static void Report(AnalysisContext context, IEnumerable<StrayRef> strays)
    {
        foreach(var (argument, parameter, position) in strays)
        {
            var spelled = parameter is null ? $"parameter {position + 1} of the 'new(...)' constraint" : $"parameter '{parameter.Name}'";
            context.Report(ProgramAnalysisDiagnostics.RefOnValueParameter, argument.Node, [argument],
                new SymbolValue(parameter?.Name ?? $"#{position}", spelled));
        }
    }
}

internal readonly record struct StrayRef(Expression Argument, Parameter? Parameter, int Position);