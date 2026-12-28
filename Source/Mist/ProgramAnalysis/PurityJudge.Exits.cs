using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramAnalysis;

internal readonly record struct ExitDrop(string Name, Method Drop, SyntaxNode At, bool IsAwait, LocalDeclarationStatement? Declaration = null, bool IsReached = true);

internal static partial class PurityJudge
{
    internal static IEnumerable<object> ScopeNodes(object start)
    {
        var pending = new Stack<object>();
        pending.Push(start);

        while(pending.Count > 0)
        {
            var node = pending.Pop();
            yield return node;

            if(node is LambdaExpression or LocalFunctionStatement or AsyncBlockExpression)
            {
                continue;
            }

            foreach(var child in BodyWalker.ChildrenOf(node).Reverse())
            {
                pending.Push(child);
            }
        }
    }

    public static object? NestedExitScope(object node)
    {
        return node switch
        {
            LambdaExpression or LocalFunctionStatement => node,
            AsyncBlockExpression block => block.Body,
            _ => null,
        };
    }

    public static IEnumerable<ExitDrop> ExitDropEffects(FlowGraphs flowGraphs, object root, object? member, IReadOnlyList<object>? nodes = null)
    {
        return ExitDrops(flowGraphs, root, member, nodes).Where(exit => exit is { IsAwait: false, IsReached: true });
    }

    public static IEnumerable<ExitDrop> ExitDrops(FlowGraphs flowGraphs, object root, object? member, IReadOnlyList<object>? nodes = null, LocalTiers? tiers = null)
    {
        if(StartOf(root) is not { } start)
        {
            return [];
        }

        return tiers is null
            ? flowGraphs.ExitsOf(root, member, ExitDrops(flowGraphs, root, start, member, nodes, flowGraphs.Tiers))
            : ExitDrops(flowGraphs, root, start, member, nodes, tiers);
    }

    private static IEnumerable<ExitDrop> ExitDrops(FlowGraphs flowGraphs, object root, object start, object? member, IReadOnlyList<object>? nodes, LocalTiers tiers)
    {
        nodes ??= ScopeNodes(start).ToList();
        LifetimePlan? lifetimes = null;
        var owning = root switch
        {
            LocalFunctionStatement function => function.Function,
            _ => member is Method { Body: { } body } method && ReferenceEquals(body, start) ? method : null,
        };
        var holder = owning is { Name: "Drop", DeclaringType: ConcreteType declaring } && declaring.MethodsList.Contains(owning) ? declaring : null;

        LifetimePlan planned()
        {
            return lifetimes ??= LocalLifetimes.Plan(flowGraphs, start, owning, holder, tiers: tiers, member: member);
        }

        foreach(var declaration in nodes.OfType<LocalDeclarationStatement>())
        {
            var local = declaration.Local;
            foreach(var value in LentValues.LoanedBy(flowGraphs, declaration, tiers))
            {
                foreach(var (drop, isAwait) in ReleaseCalls.Ending(flowGraphs, value.Type, awaitable: false))
                {
                    yield return new ExitDrop($"lent {local.Name}", drop, value.Node, isAwait);
                }
            }

            if(!ReleaseCalls.DropsAtScopeExit(local.Type))
            {
                continue;
            }

            if(planned().Covers(declaration))
            {
                if(planned().ReleaseOf(declaration) != LifetimeRelease.None && planned().AcquiredAt(declaration) is { } acquired)
                {
                    foreach(var (drop, isAwait) in ReleaseCalls.Ending(flowGraphs, local.Type, awaitable: true, results: EndedValues.IsUnread(flowGraphs, declaration, [start])))
                    {
                        yield return new ExitDrop(local.Name, drop, acquired, isAwait, declaration, planned().Reaches(local));
                    }
                }

                continue;
            }

            if(declaration.Initializer is { } initializer
                && !Moved(flowGraphs, nodes, moved => moved is LocalReferenceExpression reference && ReferenceEquals(reference.Local, local)))
            {
                foreach(var (drop, isAwait) in ReleaseCalls.Ending(flowGraphs, local.Type, awaitable: true, results: EndedValues.IsUnread(flowGraphs, declaration, [start])))
                {
                    yield return new ExitDrop(local.Name, drop, initializer.Node, isAwait, declaration);
                }
            }
        }

        foreach(var deconstruction in nodes.OfType<TupleDeconstructionStatement>().Where(statement => statement.Targets.Any(target => TaskResult.Awaits(target.Type))))
        {
            foreach(var (target, element) in TaskHolders.Elements(deconstruction).Where(pair => planned().TaskOf(pair.Target) is not null
                && planned().ReleaseOf(pair.Target) != LifetimeRelease.None))
            {
                foreach(var (drop, isAwait) in ReleaseCalls.Ending(flowGraphs, target.Type, awaitable: true, results: EndedValues.IsUnread(flowGraphs, target, element, [start])))
                {
                    yield return new ExitDrop(target.Name, drop, element.Node, isAwait);
                }
            }
        }

        var chaining = owning as Constructor;
        var chain = chaining is null ? null : ChainCalls.Of(chaining);
        var lent = new HashSet<Expression>(ReferenceEqualityComparer.Instance);
        foreach(var node in chain is null ? nodes : nodes.Append(chain))
        {
            foreach(var (value, parameter) in LentValues.Of(flowGraphs, node))
            {
                _ = lent.Add(value);
                foreach(var (drop, isAwait) in ReleaseCalls.Ending(flowGraphs, value.Type, awaitable: false))
                {
                    yield return new ExitDrop($"lent {parameter.Name}", drop, value.Node, isAwait);
                }
            }
        }

        var lambdaResult = root is LambdaExpression lambda ? EndedValues.DiscardedBy(lambda) : null;
        foreach(var pending in nodes.OfType<ExpressionStatement>().SelectMany(statement => EndedValues.AwaitedAtExit(flowGraphs, statement.Expression))
            .Where(started => !planned().Discarded.Contains(started))
            .Concat(EndedValues.AwaitedBy(flowGraphs, root) is { } awaited ? [EndedValues.Owed(flowGraphs, awaited)] : []))
        {
            foreach(var (drop, isAwait) in ReleaseCalls.Ending(flowGraphs, pending.Type, awaitable: true, EndedValues.OwesResult(flowGraphs, pending)))
            {
                yield return new ExitDrop("discarded task", drop, pending.Node, isAwait);
            }
        }

        var chained = chain is null ? null : LocalLifetimes.Plan(flowGraphs, chain, chaining, tiers: tiers);
        foreach(var held in nodes.SelectMany(node => HeldOperands.Of(flowGraphs, node)).Where(held => planned().HoldsOperand(held))
            .Concat(chain is null ? [] : HeldOperands.Of(flowGraphs, chain).Where(chained!.HoldsOperand)))
        {
            foreach(var (drop, isAwait) in ReleaseCalls.Ending(flowGraphs, held.Type, awaitable: false))
            {
                yield return new ExitDrop("held operand", drop, held.Node, isAwait);
            }
        }

        var expressed = start as Expression;
        var heldBody = expressed is not null && (root is LambdaExpression || AccessorBody(member, expressed));
        var ownership = flowGraphs.Check();
        var switchOwners = nodes.OfType<SwitchExpression>().Select(choice => ownership?.SwitchFieldOwner(choice)).OfType<Expression>();
        var receivers = nodes.Where(node => node is Statement || (heldBody && ReferenceEquals(node, start))).SelectMany(scope => LentValues.HeldReceivers(flowGraphs, scope));
        foreach(var receiver in receivers.Concat(switchOwners).DistinctBy<Expression, object>(Operands.Unwrapped, ReferenceEqualityComparer.Instance).Where(receiver => !lent.Contains(receiver)))
        {
            _ = lent.Add(Operands.Unwrapped(receiver));
            foreach(var (drop, isAwait) in ReleaseCalls.Ending(flowGraphs, receiver.Type, awaitable: false))
            {
                yield return new ExitDrop("lent receiver", drop, receiver.Node, isAwait);
            }
        }

        foreach(var receiver in nodes.SelectMany(node => FreshReceivers.At(flowGraphs, node)).Concat(chain is null ? [] : FreshReceivers.Within(flowGraphs, chain)).Where(lent.Add))
        {
            var started = planned().TaskOf(receiver) is not null;
            foreach(var (drop, isAwait) in ReleaseCalls.Ending(flowGraphs, receiver.Type, awaitable: started, results: started && EndedValues.OwesResult(flowGraphs, receiver)))
            {
                yield return new ExitDrop("fresh receiver", drop, receiver.Node, isAwait);
            }
        }

        HashSet<Expression>? exposed = null;
        var offsets = new ProvenOffsets(start);
        foreach(var payload in nodes.OfType<Expression>().Where(read => !lent.Contains(read) && ReleaseCalls.DropsAtScopeExit(read.Type)
            && LentValues.ResultCarrierOf(flowGraphs, read) is { } carrier && !lent.Contains(carrier) && !planned().Discarded.Contains(read)
            && (planned().EndsPayload(read, carrier) || (planned().ReleaseOf(carrier) != LifetimeRelease.None && isExposed(read)))))
        {
            foreach(var (drop, isAwait) in ReleaseCalls.Ending(flowGraphs, payload.Type, awaitable: false))
            {
                yield return new ExitDrop("propagated result", drop, payload.Node, isAwait);
            }
        }

        bool isExposed(Expression read)
        {
            exposed ??= nodes.SelectMany(node => HeldOperands.Exposed(flowGraphs, node, offsets)).Select(taken => LocalLifetimes.Peeled(flowGraphs, taken)).ToHashSet<Expression>(ReferenceEqualityComparer.Instance);
            return exposed.Contains(read);
        }

        if(lambdaResult is not null || (expressed is not null && EndedValues.DiscardedRoot(member, expressed) is not null)
            || nodes.Any(node => EndedValues.DiscardedBy(node) is not null || node is IsPatternExpression or SwitchArm))
        {
            var scoped = nodes.ToHashSet(ReferenceEqualityComparer.Instance);
            var ended = planned().Discarded.Where(scoped.Contains)
                .Concat(lambdaResult is null ? [] : EndedValues.EndingAt(flowGraphs, root).Select(end => end.Value)).Select(discarded => EndedValues.Owed(flowGraphs, discarded));
            foreach(var value in ended)
            {
                foreach(var (drop, isAwait) in ReleaseCalls.Ending(flowGraphs, value.Type, awaitable: true, EndedValues.OwesResult(flowGraphs, value)))
                {
                    yield return new ExitDrop("discarded result", drop, value.Node, isAwait);
                }
            }

            foreach(var leaf in nodes.OfType<SwitchExpression>().SelectMany(planned().HeldLeaves))
            {
                foreach(var (drop, isAwait) in ReleaseCalls.Ending(flowGraphs, leaf.Type, awaitable: false))
                {
                    yield return new ExitDrop("matched temporary", drop, leaf.Node, isAwait);
                }
            }

            var matched = nodes.OfType<SwitchExpression>().Where(choice => planned().HoldsScrutinee(choice)
                && !planned().Handoffs.Any(handoff => ReferenceEquals(handoff.Holder, choice.Scrutinee))).Select(choice => choice.Scrutinee);
            var tested = LentValues.HeldScrutinees(flowGraphs, nodes).Where(scrutinee => !lent.Contains(scrutinee));
            foreach(var scrutinee in matched.Concat(tested))
            {
                foreach(var (drop, isAwait) in ReleaseCalls.Ending(flowGraphs, scrutinee.Type, awaitable: false))
                {
                    yield return new ExitDrop("matched temporary", drop, scrutinee.Node, isAwait);
                }
            }

            foreach(var handoff in planned().Handoffs.Where(handoff => scoped.Contains(handoff.Site.Test)))
            {
                var released = new List<(string Name, IMistType Type)>();
                if(planned().ReleaseOf(handoff.Site.Binding) != LifetimeRelease.None)
                {
                    released.Add((handoff.Site.Binding.Name, handoff.Site.Binding.Type));
                }

                if(handoff.Temporary && planned().ReleaseOf(handoff.Holder) != LifetimeRelease.None)
                {
                    released.Add(("matched temporary", handoff.Site.Scrutinee.Type));
                }

                foreach(var (name, type) in released)
                {
                    foreach(var (drop, isAwait) in ReleaseCalls.Ending(flowGraphs, type, awaitable: false))
                    {
                        yield return new ExitDrop(name, drop, handoff.Site.Pattern.Node, isAwait);
                    }
                }
            }

            foreach(var site in planned().ReleasedCallResults.Select(lifetime => lifetime.Site)
                .Where(site => scoped.Contains(site.Test) && planned().ReleaseOf(site.Binding) != LifetimeRelease.None))
            {
                foreach(var (drop, isAwait) in ReleaseCalls.Ending(flowGraphs, site.Binding.Type, awaitable: true))
                {
                    yield return new ExitDrop(site.Binding.Name, drop, site.Pattern.Node, isAwait);
                }
            }
        }

        if(member is Method { Name: "Drop", ParametersList.Count: 0, Modifiers.IsStatic: false, DeclaringType: ConcreteType { IsIntrinsic: false } owner, DeclarationNode: { } declared } dropping
            && ReferenceEquals(dropping.Body, root))
        {
            foreach(var (slot, held) in ReleaseCalls.DropStorage(owner))
            {
                if(planned().Covers(slot.Member) ? planned().ReleaseOf(slot.Member) == LifetimeRelease.None
                    : slot.Property is { } property ? HandedThroughout.HandsOn(flowGraphs, dropping.Body!, property)
                    : LocalLifetimes.IsTracked(flowGraphs, slot.Type) ? planned().ReleaseOf(slot.Member) == LifetimeRelease.None
                    : Moved(flowGraphs, nodes, moved => moved switch
                    {
                        FieldReferenceExpression reference => ReferenceEquals(reference.Field, slot.Field),
                        MemberAccessExpression { Receiver: ThisExpression, Member: FieldResult found } => ReferenceEquals(found.Field, slot.Field),
                        _ => false,
                    }))
                {
                    continue;
                }

                foreach(var (drop, _) in ReleaseCalls.FieldDrops(flowGraphs.Clones, held, owner, closing: null, [], opensUnions: true, flowGraphs.UnknownDrop))
                {
                    yield return new ExitDrop(slot.Name, drop, declared, IsAwait: false);
                }
            }
        }

        var (parameters, at) = ParametersOf(flowGraphs, root, member);

        if(at is null)
        {
            yield break;
        }

        foreach(var (name, type, byRef, identity) in parameters)
        {
            var open = !LocalLifetimes.IsTracked(flowGraphs, type) && LocalLifetimes.EntersOpen(type);
            var task = LocalLifetimes.IsTracked(flowGraphs, type) ? null : planned().TaskOf(identity);
            var released = task is not null ? planned().ReleaseOf(identity) != LifetimeRelease.None : LocalLifetimes.IsTracked(flowGraphs, type)
                ? planned().ReleaseOf(identity) != LifetimeRelease.None || (chained is not null && chained.ReleaseOf(identity) != LifetimeRelease.None)
                : !byRef && (open || ReleaseCalls.DropsAtScopeExit(type)) && !ReferenceEquals((expressed as LocalReferenceExpression)?.Local.Parameter, identity) && (!Moved(flowGraphs, nodes, moved => moved is LocalReferenceExpression { Local: var reached }
                    && (ReferenceEquals(reached, identity) || ReferenceEquals(reached.Parameter, identity)))
                    || (LocalLifetimes.EntersRelevant(flowGraphs, type) && planned().Follows(identity)
                        && planned().Narrowed(identity, LifetimeRelease.AtExit) != LifetimeRelease.None));

            var isReached = !LocalLifetimes.IsTracked(flowGraphs, type) || planned().Reaches(identity) || (chained is not null && chained.Reaches(identity));
            if(released)
            {
                foreach(var (drop, isAwait) in open ? [(flowGraphs.UnknownDrop, false)] : ReleaseCalls.Ending(flowGraphs, type, awaitable: task is not null))
                {
                    yield return new ExitDrop(name, drop, at, isAwait, IsReached: isReached);
                }
            }
        }
    }

    private static bool AccessorBody(object? member, Expression body)
    {
        var (getter, setter) = member switch
        {
            Property property => (property.Getter, property.Setter),
            Indexer indexer => (indexer.Getter, indexer.Setter),
            PropertyAccessor accessor => (accessor, null),
            _ => (null, null),
        };

        return ReferenceEquals(getter?.ExpressionBody, body) || ReferenceEquals(setter?.ExpressionBody, body);
    }

    private static object? StartOf(object root)
    {
        return root switch
        {
            LambdaExpression lambda => (object?)lambda.Body ?? lambda.Result,
            LocalFunctionStatement function => function.Body,
            _ => root,
        };
    }

    private static (IEnumerable<(string Name, IMistType Type, bool ByRef, object Declared)> Parameters, SyntaxNode? At) ParametersOf(FlowGraphs flowGraphs, object root, object? member)
    {
        return (root, member) switch
        {
            (LambdaExpression lambda, _) => (lambda.Parameters.Select(parameter => (parameter.Name, parameter.Type, parameter.IsRef, (object)parameter)), lambda.Node),
            (LocalFunctionStatement function, _) => (Declared(function.Function.ParametersList), function.Function.DeclarationNode),
            (_, Method method) when ReferenceEquals(method.Body, root) => (
                OwnedReceivers.Of(flowGraphs, method) is var (self, type) ? Declared(method.ParametersList).Prepend(("this", type, false, self)) : Declared(method.ParametersList), method.DeclarationNode),
            (_, Indexer indexer) => (Declared(indexer.ParametersList.Where(parameter => IndexHandoffs.Receives(flowGraphs, parameter))), indexer.DeclarationNode),
            _ => ([], null),
        };
    }

    private static IEnumerable<(string Name, IMistType Type, bool ByRef, object Declared)> Declared(IEnumerable<Parameter> parameters)
    {
        return parameters.Select(parameter => (parameter.Name, parameter.Type, parameter.Modifier.IsRef, (object)parameter));
    }

    private static bool Moved(FlowGraphs flowGraphs, IReadOnlyList<object> nodes, Func<Expression, bool> isTarget)
    {
        return nodes.Any(node => Moves(flowGraphs, node, isTarget));
    }

    internal static bool Moves(FlowGraphs flowGraphs, object node, Func<Expression, bool> isTarget)
    {
        return node switch
        {
            ReturnStatement { Value: { } returned } => isTarget(returned),
            InvocationExpression invocation => MovesThroughArguments(flowGraphs, invocation, isTarget) || IsExplicitDrop(invocation, isTarget),
            NewExpression creation => creation.Arguments.Where((argument, i) => isTarget(argument) && !PassedTasks.Keeps(flowGraphs, creation, i)).Any(),
            _ => false,
        };
    }

    private static bool MovesThroughArguments(FlowGraphs flowGraphs, InvocationExpression invocation, Func<Expression, bool> isTarget)
    {
        foreach(var input in ArgumentInput.Of(invocation))
        {
            if(isTarget(input.Source)
                && !input.Modifier.IsRef
                && !PassedTasks.Keeps(flowGraphs, invocation, input.Index))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsExplicitDrop(InvocationExpression invocation, Func<Expression, bool> isTarget)
    {
        return invocation.Method is { Name: "Drop" }
            && invocation.Receiver is MemberAccessExpression { Receiver: var receiver }
            && isTarget(receiver)
            && DefinitionOf(receiver.Type) is not ConcreteType { Discipline: SubstructuralDiscipline.Relevant };
    }

    public static IEnumerable<(Method Drop, bool IsAwait)> Drops(CloneDerivation clones, IMistType type, bool awaitable)
    {
        return ReleaseCalls.Drops(clones, type, awaitable);
    }

    public static Method? CloneOf(IMistType type)
    {
        return CopyCalls.Declared(type);
    }

    public static IMistType DefinitionOf(IMistType type)
    {
        return type switch
        {
            ConstructedType constructed => DefinitionOf(constructed.Definition),
            TypeAlias { AliasedType: { } aliased } => DefinitionOf(aliased),
            RefinedType refined => DefinitionOf(refined.BaseType),
            _ => type,
        };
    }
}