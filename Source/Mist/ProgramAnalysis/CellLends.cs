using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

/// <summary>
/// The calls that copy a caller's location into an async member's cell (<see cref="Cells"/>), each judged by
/// <see cref="LentLocationDecision.CellLend"/>. A cell the caller already holds, its own cell parameter or the receiver of a
/// member that holds it in a cell, is passed on as itself and copies nothing, and a fresh value has no other holder, so
/// neither is judged.
/// </summary>
internal sealed class CellLends(AnalysisContext context, ThisTiers tiers)
{
    private readonly Dictionary<object, Dictionary<object, object>> parents = new(ReferenceEqualityComparer.Instance);
    private HashSet<Parameter>? celled;

    public void Judge(InvocationExpression invocation)
    {
        if(invocation.Method is not { } callee)
        {
            return;
        }

        var declaration = callee.SourceDeclaration ?? callee;
        var clones = context.Model.Clones;
        if(Cells.HoldsThis(declaration, tiers, clones) && ThisTiers.ReceiverOf(invocation) is var receiver && !Passed(receiver, invocation))
        {
            Report(invocation, receiver ?? invocation, receiver);
        }

        var parameters = invocation.Parameters ?? [];
        for(var i = 0; declaration.Modifiers.IsAsync && i < invocation.Arguments.Count && i < parameters.Count; i++)
        {
            var parameter = i < declaration.ParametersList.Count ? declaration.ParametersList[i] : parameters[i];
            if(Cells.Holds(parameter, clones) && !Passed(invocation.Arguments[i], invocation))
            {
                Report(invocation, invocation.Arguments[i], SlotBorrowArguments.Location(invocation.Arguments[i]));
            }
        }
    }

    private void Report(InvocationExpression invocation, Expression at, Expression? location)
    {
        var root = context.RootOf(invocation) ?? invocation;
        if(!parents.TryGetValue(root, out var known))
        {
            parents[root] = known = OwnershipAnalyzer.Parents(root);
        }

        if(at.Node is { } node && LentLocationDecision.CellLend(invocation, location ?? invocation, known) is { } reason)
        {
            context.Report(
                ProgramAnalysisDiagnostics.LentLocationInAsync, node, [at], new NameValue(location is null ? "this" : OwnershipFlow.Spelled(location) ?? "the argument"),
                new EnumValue(reason));
        }
    }

    private bool Passed(Expression? lent, InvocationExpression invocation)
    {
        if(lent is not null && FreshLeaves.All(lent))
        {
            return true;
        }

        var member = context.MemberOf(invocation) as Method;
        var holdsThis = member is not null && Cells.HoldsThis(member, tiers, context.Model.Clones);
        return (lent is null ? null : OwnershipAnalyzer.Unwrapped(lent)) switch
        {
            null or ThisExpression => holdsThis,
            LocalReferenceExpression { Local: var local } => (holdsThis && ReferenceEquals(local, ThisTiers.ValueReceiver(member)))
                || (local.Parameter is { } parameter && Celled().Contains(parameter)),
            _ => false,
        };
    }

    private HashSet<Parameter> Celled()
    {
        return celled ??= context.Types.OfType<MemberType>().SelectMany(type => type.EnumerateDelegates())
            .Concat(context.Extensions.SelectMany(block => block.MethodsList))
            .Concat(context.Nodes.OfType<LocalFunctionStatement>().Select(local => local.Function))
            .SelectMany(callable => Cells.Of(callable, context.Model.Clones))
            .ToHashSet<Parameter>(ReferenceEqualityComparer.Instance);
    }
}