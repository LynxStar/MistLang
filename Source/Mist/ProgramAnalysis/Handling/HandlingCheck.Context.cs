using System.Collections.Immutable;
using Mist.ProgramAnalysis.Ownership;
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
        if(!values.IsOrdered || node is not WithBlockStatement { Value: var value } scope || HeldBy(value) is not { IsEmpty: false } held || LocalTiers.Current.IsView(scope)
            || PurityJudge.DefinitionOf(value.Type) is not ConcreteType { IsIntrinsic: false, IsDisposableDrop: false } type || DropOf(type) is not { } drop
            || CalledMember.Implied(scope, drop, value.Type) is not { } called || signatureOf(called) is not { } signature)
        {
            yield break;
        }

        var changed = signature.Misuses.SelectMany(misuse => misuse.Source is InstancePart part ? Closed(misuse, called, values.HeldIn(value, part)) : [])
            .Concat(IsNamedReadonly(values.Resolved(value)) && ValueWrites.By(drop) ? held : []);

        yield return new HandlingUse(HandlingKind.Changed, [.. changed], value.Node, value.Node, value, $"call '{drop.Name}'");
    }

    private static Method? DropOf(ConcreteType type)
    {
        return OwnedTypes.DeclaredDrop(type) ?? (type.BaseType is { } parent && PurityJudge.DefinitionOf(parent) is ConcreteType { IsIntrinsic: false, IsDisposableDrop: false } inherited ? DropOf(inherited) : null);
    }
}