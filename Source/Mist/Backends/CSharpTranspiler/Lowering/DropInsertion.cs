using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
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

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// Which locals a block has to drop on the way out, and which it must not. A droppable binding that
/// still owns its value at the end of the scope is dropped there; one whose value has been MOVED
/// elsewhere is not, the new owner having taken the obligation with it.
/// <para>
/// A MOVE IS ANY USE THAT HANDS THE VALUE ON (see <see cref="Moves"/>); a relevant value's explicit
/// Drop is not one and keeps its scope-exit drop. Reading a member off it is not one either --
/// <c>f.GetFd()</c> borrows and gives back -- which is why this looks at the POSITION a reference
/// occupies rather than counting references.
/// </para>
/// </summary>
internal static partial class DropInsertion
{
    /// <summary>
    /// What a value calls on the way out, or null for one with nothing to release. A CLR type reaches
    /// it through IDisposable, which the projector already recognises, and Mist's own through a
    /// declared Drop -- the same obligation under the two names their worlds use.
    /// </summary>
    public static string? ExitAction(IMistType type)
    {
        if(Collapsed(type) is { } one)
        {
            return ExitAction(one);
        }

        if(ResultDropEmitter.Needed(type) || UnionDropEmitter.Carrier(type) is not null)
        {
            return "Drop";
        }

        if(Optional(type) is { } inner)
        {
            return ExitAction(inner);
        }

        if(Definition(type) is ConcreteType { IsDisposableDrop: true })
        {
            return "Dispose";
        }

        return Declares(type) || SynthesizesDrop(type) || InheritedDrop(type) is not null ? "Drop" : null;
    }

    public static bool ReleasesInstalled(IMistType type)
    {
        return ExitAction(type) is not null || IsDroppableParameter(type) || IsOwnedParameter(type);
    }

    private static bool IsOwnedParameter(IMistType type)
    {
        return (type as TypeParameter ?? Optional(type) as TypeParameter) is { } parameter
            && parameter.ConstraintsList.Exists(constraint => constraint is KeywordConstraint { Kind: TypeParameterConstraintKind.Owned });
    }

    public static ConcreteType? InheritedDrop(IMistType type)
    {
        for(var current = (Definition(type) as ConcreteType)?.BaseType; current is not null; current = (Definition(current) as ConcreteType)?.BaseType)
        {
            if(Definition(current) is ConcreteType concrete && (Declares(concrete) || SynthesizesDrop(concrete)))
            {
                return concrete;
            }
        }

        return null;
    }

    public static string EndChain(string value, IMistType type, bool blocking)
    {
        return TaskResult.Awaits(type) ? TaskReleases.Completion(value, type, blocking) : $"{ScopeExitChain(value, type)};";
    }

    /// <summary>
    /// The full release of a value: its own drop, and then the drop of whatever that returned, for as
    /// long as the results keep being droppable. A drop may HAND BACK what it was holding -- a box's
    /// gives up its contents -- and the obligation travels with the value, so stopping at the first
    /// call would leak exactly what the box was protecting.
    /// <para>
    /// Depth-limited because a type whose drop returns itself would otherwise chain forever. Nothing
    /// declares one, and a limit is cheaper than proving none can.
    /// </para>
    /// </summary>
    public static string DropChain(string receiver, IMistType type, int depth = 0, bool absentable = false)
    {
        if(ResultDropEmitter.Release(receiver, type) is { } structural)
        {
            return structural;
        }

        if(Collapsed(type) is { } one)
        {
            return DropChain(receiver, one, depth, absentable || !ThisTiers.IsValue(one));
        }

        if(IsDroppableParameter(type) || IsOwnedParameter(type))
        {
            return LifetimeLowering.Release(receiver);
        }

        if(Optional(type) is { } inner)
        {
            return DropChain(receiver, inner, depth, absentable: true);
        }

        if(ExitAction(type) is not { } action)
        {
            return receiver;
        }

        var call = absentable ? $"{receiver}?.{action}()" : $"{receiver}.{action}()";
        var returned = DropReturns(type);

        return depth < ChainLimit && returned is not null && ExitAction(returned) is not null
            ? DropChain($"({call})", returned, depth + 1, absentable)
            : call
            ;
    }

    public static string ScopeExitChain(string receiver, IMistType type)
    {
        return UnionDropEmitter.Carrier(type) is { } union && UnionDropEmitter.NarrowsAtScopeExit(union)
            ? $"{receiver}.{UnionDropEmitter.ScopeExit}()"
            : DropChain(receiver, type);
    }

    private static IMistType? Collapsed(IMistType type)
    {
        return UnionMembers.Union(type) is not null && TypeNameEmitter.Closed(type) is var closed && UnionMembers.Union(closed) is null
            && !ReferenceEquals(closed, type)
                ? closed
                : null;
    }

    private static IMistType? Optional(IMistType type)
    {
        return UnionMembers.Union(TypeNameEmitter.Closed(type)) is { } union ? OptionalUnion.InnerType(union) : null;
    }

    private const int ChainLimit = 8;

    private static IMistType? DropReturns(IMistType type)
    {
        if(Definition(type) is not MemberType member
            || member.MethodsList.Find(
                method => method.Name == "Drop" && method.ParametersList.Count == 0) is not { } drop)
        {
            return null;
        }

        return type is ConstructedType constructed
            ? Substituted(drop.ReturnType, member, constructed)
            : drop.ReturnType
            ;
    }

    private static IMistType Substituted(
        IMistType declared, MemberType definition, ConstructedType constructed)
    {
        var index = definition.TypeParametersList.FindIndex(
            parameter => ReferenceEquals(parameter, declared));

        return index >= 0 && index < constructed.TypeArguments.Count
            ? constructed.TypeArguments[index]
            : declared
            ;
    }

    /// <summary>
    /// The storage a DECLARED drop still owes, which is every droppable slot its body does not hand on, in declaration order.
    /// A container's obligation does not end because the author wrote a Drop of their own -- what they
    /// wrote is what happens IN ADDITION to releasing what it holds. A slot returned out is moved, so
    /// `Drop()` returning its own value releases nothing. A linear slot is released on exactly the paths
    /// that leave it held, as the plan says; a relevant one, whose drop may run more than once, unless every path hands it
    /// on; any other droppable one keeps the whole-body approximation.
    /// </summary>
    public static List<(InstanceStorage Slot, LifetimeRelease Release)> ReleasedStorage(Method drop, ConcreteType type, LifetimePlan lifetimes)
    {
        if(drop is not { Name: "Drop", ParametersList.Count: 0 } || drop.Body is not { } body)
        {
            return [];
        }

        var released = new List<(InstanceStorage, LifetimeRelease)>();

        foreach(var slot in DroppableStorage(type))
        {
            var named = slot.Field is { } field ? Field(field) : Property(slot.Property!);
            var release = LocalLifetimes.IsHeld(slot.Type) ? lifetimes.ReleaseOf(slot.Member)
                : OwnedTypes.DisciplineOf(slot.Type) is SubstructuralDiscipline.Relevant ? HandedThroughout.Holds(body, statement => Moves(statement, named)) ? LifetimeRelease.None : LifetimeRelease.AtExit
                : body.Statements.Any(statement => Moves(statement, named)) ? LifetimeRelease.None : LifetimeRelease.AtExit;

            if(release is not LifetimeRelease.None)
            {
                released.Add((slot, release));
            }
        }

        return released;
    }

    public static List<(Field Field, LifetimeRelease Release)> ReleasedFields(Method drop, ConcreteType type, LifetimePlan lifetimes)
    {
        return [.. ReleasedStorage(drop, type, lifetimes).Where(released => released.Slot.Field is not null).Select(released => (released.Slot.Field!, released.Release))];
    }

    public static List<InstanceStorage> PropertiesOwedBy(Method drop, ConcreteType type)
    {
        return drop.Body is { } body
            ? [.. ReleasedStorage(drop, type, LocalLifetimes.Plan(body, drop, type)).Where(released => released.Slot.Property is not null).Select(released => released.Slot)]
            : [];
    }

    public static List<Field> FieldsOwedBy(Method drop, ConcreteType type)
    {
        return drop.Body is { } body
            ? [.. ReleasedFields(drop, type, LocalLifetimes.Plan(body, drop, type)).Select(released => released.Field)]
            : [];
    }

    /// <summary>
    /// Whether a call to <c>Drop</c> on this type reaches something. An INTRINSIC declaration does not:
    /// it says the target already supplies the member, and no CLR task has a Drop -- Standard declares
    /// one so a task can carry a discipline, which is a claim about Mist's type system and not about
    /// what can be called at runtime.
    /// </summary>
    private static bool Declares(IMistType type)
    {
        return Definition(type) is MemberType member
            && member is not ConcreteType { IsIntrinsic: true }
            && member.MethodsList.Exists(
                method => method.Name == "Drop" && method.ParametersList.Count == 0)
            ;
    }

    public static LifetimeRelease ReleaseOf(
        LocalDeclarationStatement declaration, IReadOnlyList<Statement> remainder, LifetimePlan lifetimes)
    {
        if(!Releases(declaration.Local.Type) || lifetimes.Lends(declaration.Local))
        {
            return LifetimeRelease.None;
        }

        if(lifetimes.Covers(declaration))
        {
            return lifetimes.ReleaseOf(declaration);
        }

        return declaration.Initializer is not null && !remainder.Any(statement => Moves(statement, Same(declaration.Local)))
            ? LifetimeRelease.AtExit
            : LifetimeRelease.None
            ;
    }

    public static LifetimeRelease ReleaseOf(LocalVariable target, IReadOnlyList<Statement> remainder, LifetimePlan lifetimes)
    {
        if(lifetimes.Lends(target))
        {
            return LifetimeRelease.None;
        }

        if(lifetimes.Covers(target))
        {
            return lifetimes.ReleaseOf(target);
        }

        return Releases(target.Type) && !remainder.Any(statement => Moves(statement, Same(target)))
            ? LifetimeRelease.AtExit
            : LifetimeRelease.None;
    }

    /// <summary>
    /// Whether a scope owes this type anything on the way out, by either route: a drop it can call, or
    /// an AWAIT. A task is relevant, so a scope holding one owes its completion the same way it owes a
    /// handle its release -- awaiting is what dropping a task means, and it is the reason a scope-exit
    /// obligation can make the enclosing method async after the fact.
    /// </summary>
    public static bool Releases(IMistType type)
    {
        return DropsAtScopeExit(type) && (TaskResult.Awaits(type) || ExitAction(type) is not null || IsDroppableParameter(type));
    }

    /// <summary>
    /// A statement that PRODUCES a task and keeps it nowhere. An assignment is not one however
    /// task-typed it is -- `this.Pending = task;` hands the task to a field, which takes the
    /// obligation with it, and hoisting it would await a value the type is still holding.
    /// </summary>
    public static bool IsDiscardedTask(Expression expression)
    {
        return (expression is InvocationExpression or AsyncExpression or AsyncBlockExpression && TaskResult.Awaits(expression.Type))
            || (expression is ReplaceExpression replace && EndedValues.IsDiscardedTask(replace))
            ;
    }

    /// <summary>
    /// The bindings a body owes something to at its end. Read by the promotion pass as well as by
    /// emission, because an awaited one makes the enclosing method async and the binder never saw it.
    /// </summary>
    public static List<LocalDeclarationStatement> ReleasedBindings(Block body, LifetimePlan? lifetimes = null)
    {
        var released = new List<LocalDeclarationStatement>();

        Collect(body.Statements, lifetimes ?? LocalLifetimes.Plan(body), released, []);

        return released;
    }

    public static List<LocalVariable> ReleasedTargets(Block body, LifetimePlan lifetimes)
    {
        var targets = new List<LocalVariable>();

        Collect(body.Statements, lifetimes, [], targets);

        return targets;
    }

    private static void Collect(
        IReadOnlyList<Statement> statements, LifetimePlan lifetimes, List<LocalDeclarationStatement> released, List<LocalVariable> targets)
    {
        for(var i = 0; i < statements.Count; i++)
        {
            if(statements[i] is LocalDeclarationStatement declaration
                && ReleaseOf(declaration, statements.Skip(i + 1).ToList(), lifetimes) != LifetimeRelease.None)
            {
                released.Add(declaration);
            }

            if(statements[i] is TupleDeconstructionStatement deconstruction)
            {
                targets.AddRange(deconstruction.Targets.Where(target => ReleaseOf(target, statements.Skip(i + 1).ToList(), lifetimes) != LifetimeRelease.None));
            }

            foreach(var nested in Nested(statements[i]))
            {
                Collect(nested.Statements, lifetimes, released, targets);
            }
        }
    }

    private static IEnumerable<Block> Nested(Statement statement)
    {
        switch(statement)
        {
            case Block block:
                yield return block;
                break;

            case IfStatement branch:
                yield return branch.ThenBranch;

                if(branch.ElseBranch is Block otherwise)
                {
                    yield return otherwise;
                }

                break;

            case WhileStatement loop:
                yield return loop.Body;
                break;

            case ForEachStatement loop:
                yield return loop.Body;
                break;

            case WithBlockStatement scope:
                yield return scope.Body;
                break;
        }
    }

    /// <summary>
    /// The parameters a body drops on its way out: an owned droppable value the caller handed over and
    /// the body did not pass on. A by-reference, frozen or borrowed linear parameter is a loan and is
    /// never one of these; a linear one is released on exactly the paths that still hold it, as the plan
    /// says, and any other droppable one keeps the whole-body approximation.
    /// </summary>
    public static List<(Parameter Parameter, LifetimeRelease Release)> ReleasedParameters(Method method, Block body, LifetimePlan lifetimes)
    {
        var released = new List<(Parameter, LifetimeRelease)>();

        foreach(var parameter in method.ParametersList)
        {
            var release = LocalLifetimes.IsHeld(parameter.Type)
                ? lifetimes.ReleaseOf(parameter)
                : parameter.Modifier is { IsRef: false, Ownership: not (OwnershipKind.Borrowed or OwnershipKind.Frozen) }
                    && DropsAtScopeExit(parameter.Type) && (ExitAction(parameter.Type) is not null || IsDroppableParameter(parameter.Type))
                    && !body.Statements.Any(statement => Moves(statement, Passing(parameter)))
                    && !(method is Constructor chain && chain.ChainArgumentsList.Exists(argument => Passing(parameter)(argument)))
                    ? LifetimeRelease.AtExit
                    : LifetimeRelease.None;

            if(release is not LifetimeRelease.None)
            {
                released.Add((parameter, release));
            }
        }

        return released;
    }

    public static List<(LocalVariable Parameter, LifetimeRelease Release)> ReleasedParameters(LambdaExpression lambda, LifetimePlan lifetimes)
    {
        return [.. lambda.Parameters.Select(parameter => (parameter, lifetimes.ReleaseOf(parameter))).Where(released => released.Item2 is not LifetimeRelease.None)];
    }

    public static LifetimeRelease ReleasedThis(Method method, Block body, LifetimePlan lifetimes)
    {
        if(!LifetimeOwners.SpendsThis(method) || method.DeclaringType is not { } type || !DropsAtScopeExit(type) || ExitAction(type) is null)
        {
            return LifetimeRelease.None;
        }

        return LocalLifetimes.IsHeld(type) ? lifetimes.ReleaseOf(method)
            : body.Statements.Any(statement => Moves(statement, candidate => candidate is ThisExpression)) ? LifetimeRelease.None
            : LifetimeRelease.AtExit;
    }

    public static (LocalVariable Receiver, LifetimeRelease Release)? ReleasedReceiver(Method method, LifetimePlan lifetimes)
    {
        return LifetimeOwners.SpentReceiver(method) is { } receiver && lifetimes.ReleaseOf(receiver) is not LifetimeRelease.None and var release
            ? (receiver, release)
            : null;
    }

    private static Func<Expression, bool> Same(LocalVariable local)
    {
        return candidate =>
            candidate is LocalReferenceExpression reference && ReferenceEquals(reference.Local, local);
    }

    private static Func<Expression, bool> Field(Field field)
    {
        return candidate => candidate switch
        {
            FieldReferenceExpression reference => ReferenceEquals(reference.Field, field),
            MemberAccessExpression { Receiver: ThisExpression, Member: FieldResult found } => ReferenceEquals(found.Field, field),
            _ => false,
        };
    }

    private static Func<Expression, bool> Property(Property property)
    {
        return candidate => candidate switch
        {
            PropertyReferenceExpression reference => ReferenceEquals(reference.Property, property),
            MemberAccessExpression { Receiver: ThisExpression, Member: PropertyResult found } => ReferenceEquals(found.Property, property),
            _ => false,
        };
    }

    private static Func<Expression, bool> Passing(Parameter parameter)
    {
        return candidate => candidate is LocalReferenceExpression { Local.Parameter: { } passed } && ReferenceEquals(passed, parameter);
    }

    /// <summary>
    /// Whether falling out of scope obliges a drop, which only the two disciplines that REQUIRE one do.
    /// Linear must drop exactly once and relevant at least once, so a scope holding either has to.
    /// Affine may drop at most once and unrestricted any number of times, and neither is an obligation
    /// -- affine explicitly allows forgetting, so inserting a drop there would invent a call the author
    /// declined to make.
    /// </summary>
    internal static bool DropsAtScopeExit(IMistType type)
    {
        return UnionMembers.Of(type) is { } members
            ? members.Any(DropsAtScopeExit)
            : (type is TypeParameter ? OwnedTypes.DisciplineOf(type) : ProgramAnalysis.Rules.OwnershipAnalyzer.Substructural(type))
                is SubstructuralDiscipline.Linear or SubstructuralDiscipline.Relevant;
    }

    /// <summary>
    /// The declaration behind a type. A CONSTRUCTED generic carries none of its definition's modifiers,
    /// so asking a `LinearBox of int` about its discipline answers nothing unless it is unwrapped first.
    /// </summary>
    private static IMistType Definition(IMistType type)
    {
        return type is ConstructedType constructed ? constructed.Definition : type;
    }

    /// <summary>
    /// A reference in a moving POSITION anywhere under the statement, nested lambdas and local functions
    /// aside: an argument a call or construction takes by value, a returned value, or the receiver of the
    /// value's own Drop. Walked over every node rather than a list of shapes because the purity judge,
    /// which reads what the scope's exit drops call, counts a move wherever one is written, and the two
    /// must agree on which drops run.
    /// </summary>
    private static bool Moves(object root, Func<Expression, bool> isTarget)
    {
        var pending = new Stack<object>();
        pending.Push(root);

        while(pending.Count > 0)
        {
            var node = pending.Pop();

            var moved = node switch
            {
                ReturnStatement { Value: { } returned } => IsReference(returned, isTarget),
                InvocationExpression invocation => MovesThroughArguments(invocation, isTarget) || IsExplicitDrop(invocation, isTarget)
                    || (ThisTiers.ReceiverOf(invocation) is { } receiver && IsReference(receiver, isTarget) && LocalLifetimes.ConsumesReceiver(invocation)),
                NewExpression creation => creation.Arguments.Any(argument => IsReference(argument, isTarget) && !LocalLifetimes.StaysWithCaller(argument.Type, creation.Constructor)),
                _ => false,
            };

            if(moved)
            {
                return true;
            }

            if(node is LambdaExpression or LocalFunctionStatement or AsyncBlockExpression)
            {
                continue;
            }

            foreach(var child in BodyWalker.ChildrenOf(node))
            {
                pending.Push(child);
            }
        }

        return false;
    }

    /// <summary>
    /// A BY-REFERENCE, <c>borrowed</c> or <c>frozen</c> parameter does not take the value: lending is a loan and the caller
    /// still owns what it lent, so the drop stays with it.
    /// </summary>
    private static bool MovesThroughArguments(InvocationExpression invocation, Func<Expression, bool> isTarget)
    {
        var parameters = invocation.Method?.ParametersList;

        for(var i = 0; i < invocation.Arguments.Count; i++)
        {
            if(!IsReference(invocation.Arguments[i], isTarget) || LocalLifetimes.StaysWithCaller(invocation.Arguments[i].Type, invocation.Method))
            {
                continue;
            }

            if(parameters is null || i >= parameters.Count
                || ForeignMembers.Taken(parameters[i], invocation.Method, invocation.Arguments[i], OwnedSlots.Clones) is { IsRef: false, Ownership: not (OwnershipKind.Borrowed or OwnershipKind.Frozen) })
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsExplicitDrop(InvocationExpression invocation, Func<Expression, bool> isTarget)
    {
        return invocation.Method is { Name: "Drop" }
            && invocation.Receiver is MemberAccessExpression access
            && IsReference(access.Receiver, isTarget)
            && Definition(access.Receiver.Type) is not ConcreteType { Discipline: SubstructuralDiscipline.Relevant }
            ;
    }

    private static bool IsReference(Expression expression, Func<Expression, bool> isTarget)
    {
        return isTarget(expression);
    }
}