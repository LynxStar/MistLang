using System.Collections.Immutable;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Handling;

/// <summary>
/// A member's signature is proved the first time it is asked for, together with those of what it calls. Every proof starts
/// from nothing and only grows, so members that call one another settle.
/// </summary>
internal sealed class HandlingSignatures(FlowGraphs flowGraphs, PurityInference purity, CloneDerivation clones)
{
    private readonly Dictionary<object, HandlingSignature> known = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, HashSet<object>> askedBy = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, Body> bodies = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<object> queued = new(ReferenceEqualityComparer.Instance);
    private readonly Queue<Body> pending = new();

    public Changeability Changeability { get; } = new(clones);

    public HandlingSignature Of(object member, MistType? enclosing)
    {
        Ask(member, () => [.. ReadonlyInference.Roots(member)], enclosing);
        Settle();
        return known[member];
    }

    public IReadOnlyList<HandlingUse> UsesIn(SourceRoot root)
    {
        var member = MemberOf(root);
        Ask(member, () => ReferenceEquals(member, root.Root) ? [root.Root] : [.. ReadonlyInference.Roots(member)], root.Owner);
        Settle();
        return bodies[member].Uses.GetValueOrDefault(root.Root, []);
    }

    public IEnumerable<TypeParameter?> FormattedBy(IMistType argument)
    {
        return PurityJudge.DefinitionOf(argument) is TypeParameter open ? [open]
            : purity.Formatting.DirectFormatters(flowGraphs.Clones, argument).Any(formatter => !purity.IsReadonly(formatter)) ? [null] : [];
    }

    public static object MemberOf(SourceRoot root)
    {
        return root.Member switch
        {
            Method method => method,
            Property property => PurityInference.AccessorOf(property.Getter, property.Setter, root.Root) ?? root.Root,
            Indexer indexer => PurityInference.AccessorOf(indexer.Getter, indexer.Setter, root.Root) ?? root.Root,
            _ => root.Root,
        };
    }

    private void Settle()
    {
        while(pending.TryDequeue(out var body))
        {
            _ = queued.Remove(body.Member);
            Prove(body);
        }
    }

    private void Prove(Body body)
    {
        foreach(var function in body.Functions)
        {
            _ = known.TryAdd(function.Function, HandlingSignature.Nothing);
        }

        var takesContext = false;

        HandlingSignature? signatureOf(CalledMember called)
        {
            if(called.IsForeign || called.IsAbstract || SourceBodies.IsTrusted(called.Member) || called.Member is not (Method { Body: not null } or PropertyAccessor { Body: not null } or PropertyAccessor { ExpressionBody: not null }))
            {
                return null;
            }

            if(!askedBy.TryGetValue(called.Member, out var asking))
            {
                askedBy[called.Member] = asking = new HashSet<object>(ReferenceEqualityComparer.Instance);
            }

            _ = asking.Add(body.Member);
            Ask(called.Member, () => [.. ReadonlyInference.Roots(called.Member)], called.DeclaringType);
            takesContext |= known[called.Member].Ambient.Count > 0;
            return known[called.Member];
        }

        var followed = new Dictionary<object, HeldValues?>(ReferenceEqualityComparer.Instance);

        HeldValues? bodyOf(CalledMember called)
        {
            if(signatureOf(called) is null || followed.ContainsKey(called.Member!))
            {
                return called.Member is null ? null : followed.GetValueOrDefault(called.Member);
            }

            followed[called.Member!] = null;
            return followed[called.Member!] = new HeldValues(flowGraphs, [.. ReadonlyInference.Roots(called.Member!)], called.Member!, called.DeclaringType, Changeability, signatureOf, bodyOf);
        }

        var values = new HeldValues(flowGraphs, body.Roots, body.Member, body.Enclosing, Changeability, signatureOf);
        var check = new HandlingCheck(flowGraphs, body.Member, body.Roots, values, purity, Changeability, signatureOf, FormattedBy);
        var uses = body.Roots.ToDictionary(root => root, root => check.Of(root).ToList(), ReferenceEqualityComparer.Instance);
        var unseen = check.Unseen;
        var isContextual = values.HasContext || takesContext;
        var inOrder = isContextual || (body.Member is Constructor && values.HasMoves && !values.Stored.IsEmpty)
            ? new HeldValues(flowGraphs, body.Roots, body.Member, body.Enclosing, Changeability, signatureOf, bodyOf) : null;
        var ordered = inOrder is null ? null : new HandlingCheck(flowGraphs, body.Member, body.Roots, inOrder, purity, Changeability, signatureOf, FormattedBy);
        body.Uses = body.Roots.ToDictionary(root => root, IReadOnlyList<HandlingUse> (root) => [.. uses[root].Concat(ordered?.Of(root) ?? []).Where(use => !use.Held.IsEmpty)], ReferenceEqualityComparer.Instance);
        ImmutableHashSet<Misuse> misuses = [.. ordered?.MisusedByChain() ?? [], .. body.Uses.Values.SelectMany(uses => uses).Where(use => !use.IsInOwnInstance).SelectMany(use => use.Held.Select(held => new Misuse(held.Source, use.Kind, held.OnlyIf)))];

        foreach(var function in body.Functions)
        {
            var own = Captures.OwnNames(function.Parameters, Captures.Inside(function));
            Publish(function.Function, new HandlingSignature(misuses, [.. values.ReturnedBy(function.Body).Union(inOrder is null || !isContextual ? [] : inOrder.ReturnedBy(function.Body).Where(held => held.Source is ContextBinding or AmbientValue)).Where(held => held.Source is not LocalVariable local || !own.Contains(local))], values.Linked, []));
        }

        var handed = (body.Member as PropertyAccessor)?.ValueParameter;
        var results = body.Member is Constructor ? [] : body.Roots.SelectMany(returnedBy);
        Publish(body.Member, new HandlingSignature([.. misuses.Where(misuse => misuse.Source is not AmbientValue { Function: not null })], outside(results), [.. values.Linked.Union(isContextual ? inOrder!.LeftAtExit : []).SelectMany(placed => outside([placed.Held]).Select(held => placed with { Held = held }))], outside(unseen.Union(values.LinkedTo(unseen.Select(held => held.Source).OfType<InstancePart>())))));

        ImmutableHashSet<Held> returnedBy(object returning)
        {
            return isContextual ? values.ReturnedBy(returning).Union(inOrder!.ReturnedBy(returning)) : values.ReturnedBy(returning);
        }

        ImmutableHashSet<Held> outside(IEnumerable<Held> held)
        {
            return [.. values.Passed(held).Where(value => value.Source is not LocalVariable local || ReferenceEquals(local, handed))];
        }
    }

    private void Publish(object member, HandlingSignature proved)
    {
        if(known[member].Same(proved))
        {
            return;
        }

        known[member] = proved;

        foreach(var caller in askedBy.GetValueOrDefault(member) ?? [])
        {
            Enqueue(bodies[caller]);
        }
    }

    private void Ask(object member, Func<IReadOnlyList<object>> roots, MistType? enclosing)
    {
        if(known.TryAdd(member, HandlingSignature.Nothing))
        {
            bodies[member] = new Body(member, roots(), enclosing);
            Enqueue(bodies[member]);
        }
    }

    private void Enqueue(Body body)
    {
        if(queued.Add(body.Member))
        {
            pending.Enqueue(body);
        }
    }

    private sealed class Body(object member, IReadOnlyList<object> roots, MistType? enclosing)
    {
        public object Member { get; } = member;

        public IReadOnlyList<object> Roots { get; } = roots;

        public MistType? Enclosing { get; } = enclosing;

        public IReadOnlyList<LocalFunctionStatement> Functions { get; } = [.. roots.SelectMany(BodyWalker.DescendantsAndSelf).OfType<LocalFunctionStatement>()];

        public IReadOnlyDictionary<object, IReadOnlyList<HandlingUse>> Uses { get; set; } = new Dictionary<object, IReadOnlyList<HandlingUse>>();
    }
}