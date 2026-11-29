using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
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

internal readonly record struct ExitDrop(string Name, Method Drop, SyntaxNode At, bool IsAwait, LocalDeclarationStatement? Declaration = null);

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

    public static IEnumerable<ExitDrop> ExitDrops(object root, object? member, IReadOnlyList<object>? nodes = null)
    {
        if(StartOf(root) is not { } start)
        {
            yield break;
        }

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
            return lifetimes ??= LocalLifetimes.Plan(start, owning, holder);
        }

        foreach(var declaration in nodes.OfType<LocalDeclarationStatement>())
        {
            var local = declaration.Local;
            foreach(var value in LentValues.LoanedBy(declaration, LocalOwnership.For(start)))
            {
                foreach(var (drop, isAwait) in Drops(value.Type, awaitable: false, []))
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
                    foreach(var (drop, isAwait) in Drops(local.Type, awaitable: true, []))
                    {
                        yield return new ExitDrop(local.Name, drop, acquired, isAwait, declaration);
                    }
                }

                continue;
            }

            if(declaration.Initializer is { } initializer
                && !Moved(nodes, moved => moved is LocalReferenceExpression reference && ReferenceEquals(reference.Local, local)))
            {
                foreach(var (drop, isAwait) in Drops(local.Type, awaitable: true, []))
                {
                    yield return new ExitDrop(local.Name, drop, initializer.Node, isAwait, declaration);
                }

                foreach(var replaced in nodes.OfType<ExpressionStatement>().Select(statement => statement.Expression).OfType<AssignmentExpression>()
                    .Where(assignment => !assignment.IsCoalescing && assignment.Target is LocalReferenceExpression target && ReferenceEquals(target.Local, local)))
                {
                    foreach(var (drop, isAwait) in Drops(local.Type, awaitable: false, []))
                    {
                        yield return new ExitDrop(local.Name, drop, replaced.Node, isAwait);
                    }
                }
            }
        }

        if(nodes.Any(EndsHeldValue))
        {
            foreach(var (assignment, _) in planned().Replacements)
            {
                foreach(var (drop, isAwait) in Drops(assignment.Target.Type, awaitable: false, []))
                {
                    yield return new ExitDrop(Named(assignment.Target), drop, assignment.Node, isAwait);
                }
            }

            foreach(var (region, bindings) in planned().Bound.Select(pair => (pair.Key, pair.Value)))
            {
                foreach(var binding in bindings.Where(binding => planned().ReleaseOf(binding) != LifetimeRelease.None))
                {
                    foreach(var (drop, isAwait) in Drops(binding.Type, awaitable: false, []))
                    {
                        yield return new ExitDrop(binding.Name, drop, NodeOf(region) ?? binding.DeclarationNode!, isAwait);
                    }
                }
            }
        }

        foreach(var node in nodes)
        {
            foreach(var tested in LentValues.CarriersOf(node).Where(carrier => LentValues.ResultCarrierOf(node) is null))
            {
                foreach(var (drop, isAwait) in Drops(tested.Type, awaitable: false, []))
                {
                    yield return new ExitDrop("tested value", drop, tested.Node, isAwait);
                }
            }

            if(LentValues.Receiver(node) is { } receiver && LocalLifetimes.IsTracked(receiver.Type))
            {
                foreach(var (drop, isAwait) in Drops(receiver.Type, awaitable: false, []))
                {
                    yield return new ExitDrop("lent receiver", drop, receiver.Node, isAwait);
                }
            }

            foreach(var (value, parameter) in LentValues.Of(node))
            {
                foreach(var (drop, isAwait) in Drops(value.Type, awaitable: false, []))
                {
                    yield return new ExitDrop($"lent {parameter.Name}", drop, value.Node, isAwait);
                }
            }

            foreach(var value in LentValues.Slotted(node))
            {
                foreach(var (drop, isAwait) in Drops(value.Type, awaitable: false, []))
                {
                    yield return new ExitDrop("lent value", drop, value.Node, isAwait);
                }
            }
        }

        var scoped = nodes.ToHashSet(ReferenceEqualityComparer.Instance);
        foreach(var site in EndedValues.Sites(start, owning ?? member).Where(site => scoped.Contains(site.At)))
        {
            foreach(var (drop, isAwait) in Drops(site.Type, awaitable: false, []))
            {
                yield return new ExitDrop(Named(site.Ended), drop, site.Ended.Node, isAwait);
            }
        }

        if(member is Method { Name: "Drop", ParametersList.Count: 0, Modifiers.IsStatic: false, DeclaringType: ConcreteType { IsIntrinsic: false } owner, DeclarationNode: { } declared } dropping
            && ReferenceEquals(dropping.Body, root))
        {
            foreach(var slot in InstanceStorage.Of(owner))
            {
                bool named(Expression moved)
                {
                    return EndedValues.Names(moved, slot.Member);
                }

                if(LocalLifetimes.IsTracked(slot.Type) ? planned().ReleaseOf(slot.Member) == LifetimeRelease.None
                    : OwnedTypes.DisciplineOf(slot.Type) is SubstructuralDiscipline.Relevant
                        ? HandedThroughout.Holds(dropping.Body!, statement => Moved([.. BodyWalker.DescendantsAndSelf(statement)], named))
                        : Moved(nodes, named))
                {
                    continue;
                }

                foreach(var (drop, _) in FieldDrops(slot.Type, owner, closing: null, []))
                {
                    yield return new ExitDrop(slot.Name, drop, declared, IsAwait: false);
                }
            }
        }

        if(owning is { DeclaringType: { } spent, DeclarationNode: { } spentAt } spender && LifetimeOwners.SpendsThis(spender)
            && planned().ReleaseOf(spender) != LifetimeRelease.None)
        {
            foreach(var (drop, isAwait) in Drops(spent, awaitable: false, []))
            {
                yield return new ExitDrop("this", drop, spentAt, isAwait);
            }
        }

        var (parameters, at) = ParametersOf(root, member);

        if(at is null)
        {
            yield break;
        }

        foreach(var (name, type, byRef, identity) in parameters)
        {
            var released = LocalLifetimes.IsTracked(type)
                ? planned().ReleaseOf(identity) != LifetimeRelease.None
                : !byRef && DropsAtScopeExit(type) && !Moved(nodes, moved => moved is LocalReferenceExpression { Local: var reached }
                    && (ReferenceEquals(reached, identity) || ReferenceEquals(reached.Parameter, identity)));

            if(released)
            {
                foreach(var (drop, isAwait) in Drops(type, awaitable: false, []))
                {
                    yield return new ExitDrop(name, drop, at, isAwait);
                }
            }
        }
    }

    private static SyntaxNode? NodeOf(object region)
    {
        return region switch
        {
            Expression expression => expression.Node,
            SwitchArm arm => arm.Node,
            Block block => block.Node,
            _ => null,
        };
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

    private static (IEnumerable<(string Name, IMistType Type, bool ByRef, object Declared)> Parameters, SyntaxNode? At) ParametersOf(object root, object? member)
    {
        return (root, member) switch
        {
            (LambdaExpression lambda, _) => (lambda.Parameters.Select(parameter => (parameter.Name, parameter.Type, parameter.IsRef, (object)parameter)), lambda.Node),
            (LocalFunctionStatement function, _) => (Declared(function.Function), function.Function.DeclarationNode),
            (_, Method method) when ReferenceEquals(method.Body, root) => (Declared(method), method.DeclarationNode),
            _ => ([], null),
        };
    }

    private static IEnumerable<(string Name, IMistType Type, bool ByRef, object Declared)> Declared(Method method)
    {
        return method.ParametersList.Select(parameter => (parameter.Name, parameter.Type, parameter.Modifier.IsRef, (object)parameter));
    }

    private static bool Moved(IReadOnlyList<object> nodes, Func<Expression, bool> isTarget)
    {
        foreach(var node in nodes)
        {
            var moved = node switch
            {
                ReturnStatement { Value: { } returned } => isTarget(returned),
                InvocationExpression invocation => MovesThroughArguments(invocation, isTarget) || IsExplicitDrop(invocation, isTarget),
                NewExpression creation => creation.Arguments.Any(argument => isTarget(argument) && !LocalLifetimes.StaysWithCaller(argument.Type, creation.Constructor)),
                _ => false,
            };

            if(moved)
            {
                return true;
            }
        }

        return false;
    }

    private static bool MovesThroughArguments(InvocationExpression invocation, Func<Expression, bool> isTarget)
    {
        var parameters = invocation.Parameters;

        for(var i = 0; i < invocation.Arguments.Count; i++)
        {
            if(isTarget(invocation.Arguments[i]) && !LocalLifetimes.StaysWithCaller(invocation.Arguments[i].Type, invocation.Method)
                && (parameters is null || i >= parameters.Count || !parameters[i].Modifier.IsRef))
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

    private static string Named(Expression target)
    {
        return target switch
        {
            LocalReferenceExpression { Local: var local } => local.Name,
            FieldReferenceExpression { Field: var field } => field.Name,
            MemberAccessExpression { Member: FieldResult { Field: var field } } => field.Name,
            _ => "replaced value",
        };
    }

    private static bool EndsHeldValue(object node)
    {
        return node switch
        {
            AssignmentExpression assignment => LocalLifetimes.IsTracked(assignment.Target.Type),
            IsPatternExpression or SwitchExpression => PatternBindings.Sites([node]).Any(site => !site.Nested && LocalLifetimes.IsTracked(site.Binding.Type)),
            _ => false,
        };
    }

    private static bool DropsAtScopeExit(IMistType type)
    {
        return UnionMembers.Of(type) is { } members
            ? members.Any(DropsAtScopeExit)
            : type is TypeParameter ? OwnedTypes.DisciplineOf(type) is SubstructuralDiscipline.Linear or SubstructuralDiscipline.Relevant
            : DefinitionOf(type) is ConcreteType { Discipline: SubstructuralDiscipline.Linear or SubstructuralDiscipline.Relevant };
    }

    public static IEnumerable<(Method Drop, bool IsAwait)> Drops(IMistType type, bool awaitable)
    {
        return Drops(type, awaitable, []);
    }

    private static IEnumerable<(Method Drop, bool IsAwait)> Drops(IMistType type, bool awaitable, HashSet<ConcreteType> visited)
    {
        if(UnionMembers.Of(type) is { } members)
        {
            foreach(var drop in members.SelectMany(member => Drops(member, awaitable, visited)))
            {
                yield return drop;
            }

            yield break;
        }

        if(type is TypeParameter parameter && IsDroppable(parameter))
        {
            yield return (UnknownDrop, false);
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

        var declared = Parameterless(concrete, "Drop");

        if(concrete.IsIntrinsic)
        {
            if(awaitable && declared is not null && TaskResult.IsTask(type))
            {
                yield return (declared, true);

                foreach(var drop in TaskResult.IsValueTask(type) && TaskResult.Of(type) is { } result ? Drops(result, awaitable: false, visited) : [])
                {
                    yield return drop;
                }
            }

            yield break;
        }

        if(declared is not null)
        {
            yield return (declared, false);

            foreach(var drop in Drops(Closed(declared.ReturnType, concrete, type as ConstructedType), awaitable: false, visited))
            {
                yield return drop;
            }

            yield break;
        }

        if(!DropSynthesis.HoldsDrops(concrete))
        {
            yield break;
        }

        foreach(var slot in InstanceStorage.Of(concrete))
        {
            foreach(var drop in FieldDrops(slot.Type, concrete, type as ConstructedType, visited))
            {
                yield return drop;
            }
        }

        if(concrete.BaseType is { } inherited)
        {
            foreach(var drop in Drops(inherited, awaitable, visited))
            {
                yield return drop;
            }
        }
    }

    private static IEnumerable<(Method Drop, bool IsAwait)> FieldDrops(IMistType stored, ConcreteType holder, ConstructedType? closing, HashSet<ConcreteType> visited)
    {
        var declaredType = stored is not TypeParameter && UnionMembers.Union(stored) is { } union && OptionalUnion.InnerType(union) is TypeParameter inner ? inner : stored;
        var held = declaredType is TypeParameter parameter && IsHeldDroppable(parameter) ? Closed(parameter, holder, closing) : stored;

        if(held is TypeParameter && declaredType is TypeParameter declared && IsHeldDroppable(declared))
        {
            yield return (UnknownDrop, false);
            yield break;
        }

        foreach(var drop in Drops(held, awaitable: false, visited))
        {
            yield return drop;
        }
    }

    private static readonly Method UnknownDrop = new("Drop", UnknownType.Instance, [], default);

    private static bool IsDroppable(TypeParameter parameter)
    {
        return parameter.ConstraintsList.Exists(constraint => constraint is KeywordConstraint
        {
            Kind: TypeParameterConstraintKind.Linear or TypeParameterConstraintKind.Affine or TypeParameterConstraintKind.Relevant,
        });
    }

    private static bool IsHeldDroppable(TypeParameter parameter)
    {
        return IsDroppable(parameter) || parameter.ConstraintsList.Exists(constraint => constraint is KeywordConstraint { Kind: TypeParameterConstraintKind.Owned });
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
        return DefinitionOf(OptionalUnion.InnerType(type) ?? type) switch
        {
            MemberType member => Parameterless(member, "Clone") ?? (member as ConcreteType)?.DerivedClone,
            TypeParameter parameter => CloneDerivation.ClonableBound(parameter) is { } bound ? Parameterless(bound, "Clone")
                : OwnedTypes.ClassBound(parameter) is { } owner ? CloneOf(owner) : null,
            _ => null,
        };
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