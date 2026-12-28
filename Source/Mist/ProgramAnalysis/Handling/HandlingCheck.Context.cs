using Mist.ProgramAnalysis.Content;
using System.Collections.Immutable;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Handling;

internal sealed partial class HandlingCheck
{
    private IEnumerable<HandlingUse> PassesContext(object node)
    {
        if(!values.IsOrdered || ((node as Expression) ?? (node as ObjectInitializerAssignment)?.Value ?? (node as ForEachStatement)?.Collection ?? values.ScrutineeOf(node)) is not { } at)
        {
            yield break;
        }

        foreach(var called in node is FunctionReferenceExpression ? CalledMember.ClosedAt(node, null).Select(named => values.InContext(named, node))
            : values.CallsAt(node).Concat(values.ImpliedCalls(node)).Concat(SettersAt(node)))
        {
            foreach(var (given, misuse, held) in MisusedContext(called))
            {
                yield return Passed(called, new HandedArgument(given.Value ?? at, given.Source, "", IsByWritableReference: false), held, misuse.Kind) with
                {
                    At = SiteOf(node, at),
                    Site = SiteOf(node, at),
                    IsInOwnInstance = values.HomeOf(called).Count > 0 && !signatureOf(called)!.Misuses.Contains(misuse),
                };
            }
        }
    }

    public IEnumerable<Misuse> MisusedByChain()
    {
        return member is Constructor constructor && CalledMember.Chaining(constructor) is { } chained
            ? MisusedContext(values.InContext(chained, constructor)).SelectMany(use => use.Held.Select(held => new Misuse(held.Source, use.Misuse.Kind, held.OnlyIf))) : [];
    }

    private IEnumerable<(HandedContext Given, Misuse Misuse, ImmutableHashSet<Held> Held)> MisusedContext(CalledMember called)
    {
        return called.Context.Where(given => !changeability.IsGoverned(given.Value?.Type ?? given.Key))
            .SelectMany(given => signatureOf(called)!.MisusesOf(given.Source, values.IsFollowed(values.HomeOf(called))).OrderBy(misuse => misuse.Kind)
                .Select(misuse => (given, misuse, Closed(misuse, called, values.HeldBy(given)))));
    }

    /// <summary>
    /// The <c>Drop</c> a <c>with</c> block runs on its value when it ends. A value built around a readonly one is judged by the
    /// field that holds it, since a guard may change what is its own. One that a readonly variable names is changed by any write.
    /// </summary>
    private IEnumerable<HandlingUse> DropsContext(object node)
    {
        if(!values.IsOrdered || node is not WithBlockStatement { Value: var value } scope || HeldBy(value) is not { IsEmpty: false } held || flowGraphs.Tiers.IsView(flowGraphs, scope)
            || PurityJudge.DefinitionOf(value.Type) is not ConcreteType { IsIntrinsic: false, IsDisposableDrop: false } type || DropOf(type) is not { } drop
            || CalledMember.Implied(scope, drop, value.Type) is not { } called || signatureOf(called) is not { } signature)
        {
            yield break;
        }

        var changed = signature.Misuses.SelectMany(misuse => misuse.Source is InstancePart part ? Closed(misuse, called, values.HeldIn(value, part)) : [])
            .Concat(IsNamedReadonly(values.Resolved(value)) && ValueWrites.By(flowGraphs, drop) ? held : []);

        yield return new HandlingUse(HandlingKind.Changed, [.. changed], value.Node, value.Node, value, $"call '{drop.Name}'");
    }

    /// <summary>
    /// What a <c>Drop</c> that runs where a scope ends takes from context, which is what is ambient around that scope: a
    /// <c>with</c> block no longer offers its own value when it drops it.
    /// </summary>
    private IEnumerable<HandlingUse> DropsInContext(object node)
    {
        var scope = PurityJudge.NestedExitScope(node) ?? (roots.Contains(node, ReferenceEqualityComparer.Instance) ? node : null);
        var exits = (scope is null ? [] : PurityJudge.ExitDropEffects(flowGraphs, scope, member))
            .Where(exit => exit.Declaration?.Initializer is not null).Select(exit => (exit.Drop, At: (object)exit.Declaration!, Value: exit.Declaration!.Initializer!));

        foreach(var (drop, at, value) in node is WithBlockStatement block ? DropsOf(flowGraphs, block).Select(drop => (drop, At: node, block.Value)) : exits)
        {
            if(CalledMember.Implied(at, drop, value.Type) is not { } called || signatureOf(called) is null)
            {
                continue;
            }

            foreach(var (given, misuse, held) in MisusedContext(values.InContext(called with { Receiver = value }, at)))
            {
                yield return Passed(called, new HandedArgument(given.Value ?? value, given.Source, "", IsByWritableReference: false), held, misuse.Kind) with { At = value.Node, Site = value.Node };
            }
        }
    }

    private static IEnumerable<Method> DropsOf(FlowGraphs flowGraphs, WithBlockStatement scope)
    {
        return flowGraphs.Tiers.IsView(flowGraphs, scope) ? []
            : ReleaseCalls.Drops(flowGraphs.Clones, scope.Value.Type, awaitable: false).Select(ending => ending.Drop)
                .Union(PurityJudge.DefinitionOf(scope.Value.Type) is ConcreteType { IsIntrinsic: false, IsDisposableDrop: false } type && DropOf(type) is { } drop ? [drop] : []);
    }

    private static Method? DropOf(ConcreteType type)
    {
        return OwnedTypes.DeclaredDrop(type) ?? (type.BaseType is { } parent && PurityJudge.DefinitionOf(parent) is ConcreteType { IsIntrinsic: false, IsDisposableDrop: false } inherited ? DropOf(inherited) : null);
    }
}