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

/// <summary>
/// Exit calls must match backend DropInsertion: a divergence judges drops that never run or
/// misses ones that do. Analysis cannot depend on a backend, so this mirrors it except for
/// shared <see cref="LocalLifetimes"/> plans and <see cref="LentValues"/> discoveries.
/// </summary>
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
                foreach(var (drop, isAwait) in Ending(flowGraphs, value.Type, awaitable: false))
                {
                    yield return new ExitDrop($"lent {local.Name}", drop, value.Node, isAwait);
                }
            }

            if(!DropsAtScopeExit(local.Type))
            {
                continue;
            }

            if(planned().Covers(declaration))
            {
                if(planned().ReleaseOf(declaration) != LifetimeRelease.None && planned().AcquiredAt(declaration) is { } acquired)
                {
                    foreach(var (drop, isAwait) in Ending(flowGraphs, local.Type, awaitable: true, results: EndedValues.IsUnread(flowGraphs, declaration, [start])))
                    {
                        yield return new ExitDrop(local.Name, drop, acquired, isAwait, declaration, planned().Reaches(local));
                    }
                }

                continue;
            }

            if(declaration.Initializer is { } initializer
                && !Moved(flowGraphs, nodes, moved => moved is LocalReferenceExpression reference && ReferenceEquals(reference.Local, local)))
            {
                foreach(var (drop, isAwait) in Ending(flowGraphs, local.Type, awaitable: true, results: EndedValues.IsUnread(flowGraphs, declaration, [start])))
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
                foreach(var (drop, isAwait) in Ending(flowGraphs, target.Type, awaitable: true, results: EndedValues.IsUnread(flowGraphs, target, element, [start])))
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
                foreach(var (drop, isAwait) in Ending(flowGraphs, value.Type, awaitable: false))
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
            foreach(var (drop, isAwait) in Ending(flowGraphs, pending.Type, awaitable: true, EndedValues.OwesResult(flowGraphs, pending)))
            {
                yield return new ExitDrop("discarded task", drop, pending.Node, isAwait);
            }
        }

        var chained = chain is null ? null : LocalLifetimes.Plan(flowGraphs, chain, chaining, tiers: tiers);
        foreach(var held in nodes.SelectMany(node => HeldOperands.Of(flowGraphs, node)).Where(held => planned().HoldsOperand(held))
            .Concat(chain is null ? [] : HeldOperands.Of(flowGraphs, chain).Where(chained!.HoldsOperand)))
        {
            foreach(var (drop, isAwait) in Ending(flowGraphs, held.Type, awaitable: false))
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
            foreach(var (drop, isAwait) in Ending(flowGraphs, receiver.Type, awaitable: false))
            {
                yield return new ExitDrop("lent receiver", drop, receiver.Node, isAwait);
            }
        }

        foreach(var receiver in nodes.SelectMany(node => FreshReceivers.At(flowGraphs, node)).Concat(chain is null ? [] : FreshReceivers.Within(flowGraphs, chain)).Where(lent.Add))
        {
            var started = planned().TaskOf(receiver) is not null;
            foreach(var (drop, isAwait) in Ending(flowGraphs, receiver.Type, awaitable: started, results: started && EndedValues.OwesResult(flowGraphs, receiver)))
            {
                yield return new ExitDrop("fresh receiver", drop, receiver.Node, isAwait);
            }
        }

        HashSet<Expression>? exposed = null;
        var offsets = new ProvenOffsets(start);
        foreach(var payload in nodes.OfType<Expression>().Where(read => !lent.Contains(read) && DropsAtScopeExit(read.Type)
            && LentValues.ResultCarrierOf(flowGraphs, read) is { } carrier && !lent.Contains(carrier) && !planned().Discarded.Contains(read)
            && (planned().EndsPayload(read, carrier) || (planned().ReleaseOf(carrier) != LifetimeRelease.None && isExposed(read)))))
        {
            foreach(var (drop, isAwait) in Ending(flowGraphs, payload.Type, awaitable: false))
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
                foreach(var (drop, isAwait) in Ending(flowGraphs, value.Type, awaitable: true, EndedValues.OwesResult(flowGraphs, value)))
                {
                    yield return new ExitDrop("discarded result", drop, value.Node, isAwait);
                }
            }

            foreach(var leaf in nodes.OfType<SwitchExpression>().SelectMany(planned().HeldLeaves))
            {
                foreach(var (drop, isAwait) in Ending(flowGraphs, leaf.Type, awaitable: false))
                {
                    yield return new ExitDrop("matched temporary", drop, leaf.Node, isAwait);
                }
            }

            var matched = nodes.OfType<SwitchExpression>().Where(choice => planned().HoldsScrutinee(choice)
                && !planned().Handoffs.Any(handoff => ReferenceEquals(handoff.Holder, choice.Scrutinee))).Select(choice => choice.Scrutinee);
            var tested = LentValues.HeldScrutinees(flowGraphs, nodes).Where(scrutinee => !lent.Contains(scrutinee));
            foreach(var scrutinee in matched.Concat(tested))
            {
                foreach(var (drop, isAwait) in Ending(flowGraphs, scrutinee.Type, awaitable: false))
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
                    foreach(var (drop, isAwait) in Ending(flowGraphs, type, awaitable: false))
                    {
                        yield return new ExitDrop(name, drop, handoff.Site.Pattern.Node, isAwait);
                    }
                }
            }

            foreach(var site in planned().ReleasedCallResults.Select(lifetime => lifetime.Site)
                .Where(site => scoped.Contains(site.Test) && planned().ReleaseOf(site.Binding) != LifetimeRelease.None))
            {
                foreach(var (drop, isAwait) in Ending(flowGraphs, site.Binding.Type, awaitable: true))
                {
                    yield return new ExitDrop(site.Binding.Name, drop, site.Pattern.Node, isAwait);
                }
            }
        }

        if(member is Method { Name: "Drop", ParametersList.Count: 0, Modifiers.IsStatic: false, DeclaringType: ConcreteType { IsIntrinsic: false } owner, DeclarationNode: { } declared } dropping
            && ReferenceEquals(dropping.Body, root))
        {
            foreach(var (slot, held) in DropStorage(owner))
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

                foreach(var (drop, _) in FieldDrops(flowGraphs.Clones, held, owner, closing: null, [], opensUnions: true, flowGraphs.UnknownDrop))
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
                : !byRef && (open || DropsAtScopeExit(type)) && !ReferenceEquals((expressed as LocalReferenceExpression)?.Local.Parameter, identity) && (!Moved(flowGraphs, nodes, moved => moved is LocalReferenceExpression { Local: var reached }
                    && (ReferenceEquals(reached, identity) || ReferenceEquals(reached.Parameter, identity)))
                    || (LocalLifetimes.EntersRelevant(flowGraphs, type) && planned().Follows(identity)
                        && planned().Narrowed(identity, LifetimeRelease.AtExit) != LifetimeRelease.None));

            var isReached = !LocalLifetimes.IsTracked(flowGraphs, type) || planned().Reaches(identity) || (chained is not null && chained.Reaches(identity));
            if(released)
            {
                foreach(var (drop, isAwait) in open ? [(flowGraphs.UnknownDrop, false)] : Ending(flowGraphs, type, awaitable: task is not null))
                {
                    yield return new ExitDrop(name, drop, at, isAwait, IsReached: isReached);
                }
            }
        }
    }

    private static IEnumerable<(InstanceStorage Slot, IMistType Held)> DropStorage(ConcreteType owner, IMistType? receiver = null, StructType? declaredOn = null)
    {
        var layout = InstanceStorage.Layout(owner);
        if(declaredOn is not null)
        {
            layout = layout.SkipWhile(layer => !ReferenceEquals(layer, declaredOn)).Skip(1);
        }

        foreach(var layer in layout)
        {
            var closing = Ancestry.SubstitutionTo(receiver ?? owner, layer, interner: null);
            foreach(var slot in InstanceStorage.Of(layer))
            {
                yield return (slot, closing?.Apply(slot.Type, interner: null) ?? slot.Type);
            }
        }
    }

    internal static IEnumerable<(string Name, Method Drop)> InheritedDropReleases(FlowGraphs flowGraphs, InvocationExpression call)
    {
        if(call.Method is not { DeclaringType: StructType declaring } method || !OwnedTypes.IsDrop(method)
            || Operands.ReceiverOf(call) is not { } receiver)
        {
            yield break;
        }

        var type = OptionalUnion.InnerType(receiver.Type) ?? receiver.Type;
        if(DefinitionOf(type) is not StructType owner || ReferenceEquals(owner, declaring))
        {
            yield break;
        }

        foreach(var (slot, held) in DropStorage(owner, type, declaring))
        {
            foreach(var (drop, _) in FieldDrops(flowGraphs.Clones, held, owner, closing: null, [], opensUnions: true, flowGraphs.UnknownDrop))
            {
                yield return (slot.Name, drop);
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
        var parameters = invocation.Parameters;

        for(var i = 0; i < invocation.Arguments.Count; i++)
        {
            if(isTarget(invocation.Arguments[i])
                && (parameters is null || i >= parameters.Count || !parameters[i].Modifier.IsRef)
                && !PassedTasks.Keeps(flowGraphs, invocation, i))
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

    private static bool DropsAtScopeExit(IMistType type)
    {
        return UnionMembers.Of(type) is { } members
            ? members.Any(DropsAtScopeExit)
            : OwnedTypes.CanCarryLinear(type) || OwnedTypes.DisciplineOf(type) == SubstructuralDiscipline.Relevant;
    }

    private static IEnumerable<(Method Drop, bool IsAwait)> Ending(FlowGraphs graphs, IMistType type, bool awaitable, bool results = false)
    {
        return Ending(graphs.Clones, type, awaitable, results, graphs.UnknownDrop);
    }

    private static IEnumerable<(Method Drop, bool IsAwait)> Ending(CloneDerivation clones, IMistType type, bool awaitable, bool results, Method? unknownDrop)
    {
        return LocalLifetimes.Members(type) is { } members
            ? members.Where(DropsAtScopeExit).SelectMany(member => Ending(clones, member, awaitable, results, unknownDrop))
            : Drops(clones, type, awaitable, [], results, opensUnions: true, unknownDrop: unknownDrop);
    }

    public static IEnumerable<(Method Drop, bool IsAwait)> Drops(CloneDerivation clones, IMistType type, bool awaitable)
    {
        return Drops(clones, type, awaitable, []);
    }

    private static IEnumerable<(Method Drop, bool IsAwait)> Drops(CloneDerivation clones,
        IMistType type, bool awaitable, HashSet<ConcreteType> visited, bool results = false, bool inherited = false, bool opensUnions = false, Method? unknownDrop = null)
    {
        if(OwnedTypes.DroppableArrayElement(type, clones) is { } element)
        {
            foreach(var member in UnionMembers.Of(element) ?? [element])
            {
                foreach(var drop in Drops(clones, member, awaitable: true, visited, opensUnions: opensUnions, unknownDrop: unknownDrop))
                {
                    yield return drop;
                }
            }

            yield break;
        }

        if(type is TypeParameter parameter && (OwnedTypes.CanBeLinear(parameter) || ClassType.IsSharedRelevant(parameter)))
        {
            yield return (unknownDrop ?? NewUnknownDrop(), false);
            yield break;
        }

        if(DefinitionOf(type) is not ConcreteType concrete || !visited.Add(concrete))
        {
            yield break;
        }

        if(concrete.IsDisposableDrop)
        {
            if(Parameterless(concrete, "Dispose") is { } dispose)
            {
                yield return (dispose, false);
            }

            yield break;
        }

        var declared = OwnedTypes.DeclaredDrop(concrete);

        if(concrete.IsIntrinsic)
        {
            if(awaitable && declared is not null && TaskResult.IsTask(type))
            {
                yield return (declared, true);

                if((results || TaskResult.IsValueTask(type)) && TaskResult.Of(type) is { } result && DropsAtScopeExit(result))
                {
                    foreach(var drop in Ending(clones, result, awaitable: results, results, unknownDrop))
                    {
                        yield return drop;
                    }
                }
            }

            yield break;
        }

        if(declared is not null)
        {
            yield return (declared, false);

            var returned = declared.ReturnType;
            while(TaskResult.Of(returned) is { } result)
            {
                returned = result;
            }

            foreach(var drop in Drops(clones, Closed(returned, concrete, type as ConstructedType), awaitable: false, visited, opensUnions: opensUnions, unknownDrop: unknownDrop))
            {
                yield return drop;
            }

            yield break;
        }

        if(!inherited && !DropsAtScopeExit(concrete))
        {
            yield break;
        }

        foreach(var slot in InstanceStorage.Of(concrete))
        {
            foreach(var drop in FieldDrops(clones, slot.Type, concrete, type as ConstructedType, visited, opensUnions, unknownDrop))
            {
                yield return drop;
            }
        }

        if((inherited || concrete.Discipline is SubstructuralDiscipline.Linear or SubstructuralDiscipline.Relevant) && concrete.BaseType is { } parent)
        {
            foreach(var drop in Drops(clones, TypeSubstitution.ForReceiver(type as ConstructedType).Apply(parent, interner: null), awaitable: false, visited, inherited: true, opensUnions: opensUnions, unknownDrop: unknownDrop))
            {
                yield return drop;
            }
        }
    }

    private static IEnumerable<(Method Drop, bool IsAwait)> FieldDrops(CloneDerivation clones,
        IMistType written, ConcreteType holder, ConstructedType? closing, HashSet<ConcreteType> visited, bool opensUnions, Method? unknownDrop)
    {
        if(opensUnions && LocalLifetimes.Members(written) is { } members)
        {
            return DropSynthesis.Droppable(clones, written)
                ? members.Where(type => DropSynthesis.Droppable(clones, type)).SelectMany(member => FieldDrops(clones, member, holder, closing, visited, opensUnions, unknownDrop))
                : [];
        }

        var held = written is TypeParameter parameter && IsDroppable(parameter) ? Closed(parameter, holder, closing) : written;

        return held is TypeParameter && written is TypeParameter declared && IsDroppable(declared)
            ? [(unknownDrop ?? NewUnknownDrop(), false)]
            : Drops(clones, held, awaitable: false, visited, opensUnions: opensUnions, unknownDrop: unknownDrop);
    }

    internal static Method NewUnknownDrop()
    {
        return new Method("Drop", UnknownType.Instance, [], default);
    }

    private static bool IsDroppable(TypeParameter parameter)
    {
        return parameter.ConstraintsList.Exists(constraint => constraint is KeywordConstraint
        {
            Kind: TypeParameterConstraintKind.Linear or TypeParameterConstraintKind.Affine or TypeParameterConstraintKind.Relevant,
        });
    }

    private static IMistType Closed(IMistType declared, MemberType definition, ConstructedType? closing)
    {
        var index = declared is TypeParameter parameter ? definition.TypeParametersList.IndexOf(parameter) : -1;

        return closing is not null && index >= 0 && index < closing.TypeArguments.Count ? closing.TypeArguments[index] : declared;
    }

    private static Method? Parameterless(MemberType type, string name)
    {
        return type.MethodsList.Find(method => method.Name == name && method.ParametersList.Count == 0 && !method.Modifiers.IsStatic);
    }

    public static Method? CloneOf(IMistType type)
    {
        return DefinitionOf(type) is MemberType member ? Parameterless(member, "Clone") ?? (member as ConcreteType)?.DerivedClone : null;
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