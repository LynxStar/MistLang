using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

/// <summary>
/// The calls that lend a caller's location to an async member's cell (<see cref="Cells"/>) while their task is held past the
/// call. The location stays lent until the task completes, which the flow judges; what is refused here is the C# backend's
/// shortfall: it writes a cell back through a delegate the task runs when it ends, and a delegate cannot hold a <c>ref</c>
/// parameter, a <c>ref</c> local, a location passed by location or a struct's <c>this</c>, so such a lend would complete the
/// task at the call rather than where it is awaited (<see cref="LiftOperands.Located"/>). A task that leaves its scope
/// while it holds the location is the flow's refusal (MIST0601), which names the mistake, so the shortfall is not reported
/// beside it.
/// </summary>
internal sealed class HeldCellLends(AnalysisContext context, ThisTiers tiers)
{
    private const string Reason = "the backend writes a cell back through a delegate, which cannot hold this location, so the call must be awaited where it is made";

    private readonly Dictionary<object, Dictionary<object, object>> parents = new(ReferenceEqualityComparer.Instance);

    public void Judge(InvocationExpression invocation)
    {
        if(invocation.Method is not { } callee)
        {
            return;
        }

        var declaration = callee.SourceDeclaration ?? callee;
        var clones = context.Model.Clones;
        var member = context.MemberOf(invocation);

        if(Cells.HoldsThis(declaration, tiers, clones) && ThisTiers.ReceiverOf(invocation) is var receiver && Uncapturable(receiver, member))
        {
            Report(invocation, receiver ?? invocation, receiver is null ? "this" : OwnershipFlow.Spelled(receiver));
        }

        var parameters = invocation.Parameters ?? [];
        for(var i = 0; declaration.Modifiers.IsAsync && i < invocation.Arguments.Count && i < parameters.Count; i++)
        {
            var parameter = i < declaration.ParametersList.Count ? declaration.ParametersList[i] : parameters[i];
            var location = SlotBorrowArguments.Location(invocation.Arguments[i]);
            if(Cells.Holds(parameter, clones) && !FreshLeaves.All(invocation.Arguments[i]) && Uncapturable(location, member))
            {
                Report(invocation, invocation.Arguments[i], OwnershipFlow.Spelled(location));
            }
        }
    }

    private void Report(InvocationExpression invocation, Expression at, string? subject)
    {
        var root = context.RootOf(invocation) ?? invocation;
        if(!parents.TryGetValue(root, out var known))
        {
            parents[root] = known = OwnershipAnalyzer.Parents(root);
        }

        var home = TaskHomes.Of(invocation, known);
        if(at.Node is { } node && home.Kind != TaskHomeKind.Now && !Escapes(home, root, known))
        {
            context.Report(ProgramAnalysisDiagnostics.LentLocationInAsync, node, [at], new NameValue(subject ?? "the argument"), new EnumValue(Reason));
        }
    }

    private static bool Escapes(TaskHome home, object root, IReadOnlyDictionary<object, object> parents)
    {
        return home.Kind == TaskHomeKind.Escapes || (home is { Kind: TaskHomeKind.Holder, Holder: { } holder }
            && BodyWalker.DescendantsAndSelf(root).OfType<LocalReferenceExpression>()
                .Any(read => ReferenceEquals(read.Local, holder) && TaskHomes.Of(read, parents).Kind == TaskHomeKind.Escapes));
    }

    private bool Uncapturable(Expression? location, object? member)
    {
        var current = location is null ? null : OwnershipAnalyzer.Unwrapped(location);
        while(current is MemberAccessExpression { Member: FieldResult { Field.Modifiers.IsStatic: false }, Receiver: var holder } && ThisTiers.IsValue(Requirement.Unrefined(holder.Type)))
        {
            current = OwnershipAnalyzer.Unwrapped(holder);
        }

        var celled = member is Method method && Cells.HoldsThis(method, tiers, context.Model.Clones);
        return current switch
        {
            null => !celled,
            ThisExpression self => ThisTiers.IsValue(Requirement.Unrefined(self.Type)) && !celled,
            FieldReferenceExpression { Field: { Modifiers.IsStatic: false, DeclaringType: StructType } } => !celled,
            LocalReferenceExpression { Local: var local } => !Celled(local, member) && LiftOperands.Located(local, member, context, tiers) is not null,
            _ => false,
        };
    }

    private bool Celled(LocalVariable local, object? member)
    {
        return local.Parameter is { } parameter && member is Method method && Cells.Of(method, context.Model.Clones).Contains(parameter);
    }
}