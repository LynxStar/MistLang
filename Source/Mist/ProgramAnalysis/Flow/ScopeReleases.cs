using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramAnalysis.Flow;

internal sealed partial class ScopeReleases
{
    private readonly FlowGraphs graphs;
    private readonly object root;
    private readonly object start;
    private readonly object? member;
    private readonly IReadOnlyList<object> nodes;
    private readonly LocalTiers tiers;
    private readonly BodyHandoffs handoffs;
    private readonly Lazy<LifetimePlan> body;
    private readonly Chain? chain;

    private sealed record Chain(NewExpression Call, BodyHandoffs Handoffs, LifetimePlan Plan);

    public ScopeReleases(FlowGraphs graphs, object root, object start, object? member, IReadOnlyList<object> nodes, LocalTiers tiers)
    {
        this.graphs = graphs;
        this.root = root;
        this.start = start;
        this.member = member;
        this.nodes = nodes;
        this.tiers = tiers;

        var owning = root is LocalFunctionStatement function ? function.Function
            : member is Method method && ReferenceEquals(method.Body, start) ? method : null;
        var holder = owning is { Name: "Drop", DeclaringType: ConcreteType declaring } && declaring.MethodsList.Contains(owning) ? declaring : null;
        handoffs = new BodyHandoffs(graphs, start);
        body = new(() => LocalLifetimes.Plan(graphs, start, owning, holder, tiers: tiers, member: member, handoffs: handoffs));

        if(owning is Constructor constructor && ChainCalls.Of(constructor) is { } call)
        {
            var inputs = new BodyHandoffs(graphs, call);
            chain = new(call, inputs, LocalLifetimes.Plan(graphs, call, constructor, tiers: tiers, handoffs: inputs));
        }
    }

    private LifetimePlan Plan => body.Value;

    public IEnumerable<ExitValue> Values()
    {
        return Locals().Concat(Temporaries()).Concat(Storage()).Concat(Parameters());
    }

    private IEnumerable<ExitValue> Locals()
    {
        foreach(var declaration in nodes.OfType<LocalDeclarationStatement>())
        {
            var local = declaration.Local;
            foreach(var value in LentValues.LoanedBy(graphs, declaration, tiers))
            {
                yield return ExitValue.Temporary($"lent {local.Name}", value);
            }

            if(!ReleaseCalls.DropsAtScopeExit(local.Type))
            {
                continue;
            }

            var covered = Plan.Covers(declaration);
            var at = covered ? Plan.AcquiredAt(declaration) : declaration.Initializer?.Node;
            if(at is null || (covered ? Plan.ReleaseOf(declaration) == LifetimeRelease.None
                : HandedOn(moved => moved is LocalReferenceExpression reference && ReferenceEquals(reference.Local, local))))
            {
                continue;
            }

            yield return new(local, local.Name, local.Type, at, declaration, !covered || Plan.Reaches(local),
                Awaitable: true, Results: EndedValues.IsUnread(graphs, declaration, [start]));
        }

        foreach(var tuple in nodes.OfType<TupleDeconstructionStatement>().Where(statement => statement.Targets.Any(target => TaskResult.Awaits(target.Type))))
        {
            foreach(var (target, element) in TaskHolders.Elements(tuple))
            {
                if(Plan.TaskOf(target) is not null && Plan.ReleaseOf(target) != LifetimeRelease.None)
                {
                    yield return new(target, target.Name, target.Type, element.Node, Awaitable: true, Results: EndedValues.IsUnread(graphs, target, element, [start]));
                }
            }
        }
    }

    private IEnumerable<ExitValue> Storage()
    {
        if(member is not Method
            {
                Name: "Drop", ParametersList.Count: 0, Modifiers.IsStatic: false, DeclaringType: ConcreteType { IsIntrinsic: false } owner,
                DeclarationNode: { } declared, Body: { } block
            } || !ReferenceEquals(block, root))
        {
            yield break;
        }

        foreach(var (slot, held) in ReleaseCalls.DropStorage(owner))
        {
            if(Releases(block, slot))
            {
                yield return new(slot.Member, slot.Name, held, declared, Storage: owner);
            }
        }
    }

    private bool Releases(Block block, InstanceStorage slot)
    {
        if(Plan.Covers(slot.Member))
        {
            return Plan.ReleaseOf(slot.Member) != LifetimeRelease.None;
        }

        if(slot.Property is { } property)
        {
            return !HandedThroughout.HandsOn(graphs, block, property);
        }

        return !LocalLifetimes.IsTracked(graphs, slot.Type)
            && !HandedOn(moved => SourcePlace.Of(moved).OwnMember is Field field && ReferenceEquals(field, slot.Field));
    }

    private IEnumerable<ExitValue> Parameters()
    {
        if(Inputs() is not (var inputs, { } at))
        {
            yield break;
        }

        foreach(var (name, type, byRef, identity) in inputs)
        {
            var tracked = LocalLifetimes.IsTracked(graphs, type);
            var open = !tracked && LocalLifetimes.EntersOpen(type);
            var task = !tracked && Plan.TaskOf(identity) is not null;
            var released = tracked || task
                ? Plan.ReleaseOf(identity) != LifetimeRelease.None || (tracked && chain is not null && chain.Plan.ReleaseOf(identity) != LifetimeRelease.None)
                : !byRef && (open || ReleaseCalls.DropsAtScopeExit(type)) && Retained(identity, type);
            if(released)
            {
                var reached = !tracked || Plan.Reaches(identity) || chain?.Plan.Reaches(identity) == true;
                yield return new(identity, name, type, at, IsReached: reached, Awaitable: task, Open: open);
            }
        }
    }

    private bool Retained(object identity, IMistType type)
    {
        if(start is LocalReferenceExpression result && ReferenceEquals(result.Local.Parameter, identity))
        {
            return false;
        }

        return !HandedOn(moved => moved is LocalReferenceExpression { Local: var local }
                && (ReferenceEquals(local, identity) || ReferenceEquals(local.Parameter, identity)))
            || (LocalLifetimes.EntersRelevant(graphs, type) && Plan.Follows(identity)
                && Plan.Narrowed(identity, LifetimeRelease.AtExit) != LifetimeRelease.None);
    }

    private bool HandedOn(Func<Expression, bool> names)
    {
        return nodes.SelectMany(RelevantHandoffs.Direct).Any(move => names(move.Value) && move.Transfers(graphs));
    }

    private (IEnumerable<(string Name, IMistType Type, bool ByRef, object Declared)> Parameters, SyntaxNode? At) Inputs()
    {
        return (root, member) switch
        {
            (LambdaExpression lambda, _) => (lambda.Parameters.Select(parameter => (parameter.Name, parameter.Type, parameter.IsRef, (object)parameter)), lambda.Node),
            (LocalFunctionStatement function, _) => (Declared(function.Function.ParametersList), function.Function.DeclarationNode),
            (_, Method method) when ReferenceEquals(method.Body, root) => (
                OwnedReceivers.Of(graphs, method) is var (self, type) ? Declared(method.ParametersList).Prepend(("this", type, false, self)) : Declared(method.ParametersList), method.DeclarationNode),
            (_, Indexer indexer) => (Declared(indexer.ParametersList.Where(parameter => IndexHandoffs.Receives(graphs, parameter))), indexer.DeclarationNode),
            _ => ([], null),
        };
    }

    private static IEnumerable<(string Name, IMistType Type, bool ByRef, object Declared)> Declared(IEnumerable<Parameter> parameters)
    {
        return parameters.Select(parameter => (parameter.Name, parameter.Type, parameter.Modifier.IsRef, (object)parameter));
    }
}