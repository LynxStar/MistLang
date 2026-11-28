using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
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
internal static class DropInsertion
{
    /// <summary>
    /// What a value calls on the way out, or null for one with nothing to release. A CLR type reaches
    /// it through IDisposable, which the projector already recognises, and Mist's own through a
    /// declared Drop -- the same obligation under the two names their worlds use.
    /// </summary>
    public static string? ExitAction(IMistType type)
    {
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

    /// <summary>
    /// The nearest base whose own <c>Drop</c>, declared or synthesized, a value of this type also owes: the drop the base
    /// releases its fields with, which a subclass with no droppable fields of its own inherits as its own.
    /// </summary>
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

        if(IsDroppableParameter(type))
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

    /// <summary>
    /// The release a scope's end owes, which differs from <see cref="DropChain"/> only for a union holding
    /// both a member that must drop there and one that need not.
    /// </summary>
    public static string ScopeExitChain(string receiver, IMistType type)
    {
        return UnionDropEmitter.Carrier(type) is { } union && UnionDropEmitter.NarrowsAtScopeExit(union)
            ? $"{receiver}.{UnionDropEmitter.ScopeExit}()"
            : DropChain(receiver, type);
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
    /// Whether a container gets a drop it never declared, built from the fields that have one. A type
    /// under an obligation cannot honour it without releasing what it holds, so a linear container of
    /// linear handles must drop them; the author writing no Drop is not declining, there being nothing
    /// to write that the fields do not already say.
    /// </summary>
    public static bool SynthesizesDrop(IMistType type)
    {
        return !Declares(type)
            && Definition(type) is ConcreteType concrete
            && ((DropsAtScopeExit(type) && DroppableFields(concrete).Count > 0)
                || (concrete is ClassType { IsSealed: false } && InheritedDrop(concrete) is null && Extended(concrete)))
            ;
    }

    /// <summary>
    /// The modifier of a class's own <c>Drop</c>. Every other member of a class hierarchy dispatches on the declared type
    /// (class-inheritance Requirement 6), but a value held in a slot typed as its base must still release every droppable
    /// field of its runtime type exactly once, so the drops of a hierarchy that has more than one dispatch on the receiver:
    /// the topmost is virtual (an empty one where only a subclass has fields to release, see <see cref="SynthesizesDrop"/>),
    /// and each below it overrides and ends with its base's.
    /// </summary>
    public static string DropModifier(ConcreteType type)
    {
        if(type is not ClassType)
        {
            return "";
        }

        if(InheritedDrop(type) is { } inherited)
        {
            return Extended(inherited) ? "override " : "new ";
        }

        return !type.IsSealed && Extended(type) ? "virtual " : "";
    }

    public static ConcreteType? UnsharedDrop(ConcreteType type)
    {
        return type is ClassType && OwnsDrop(type) && InheritedDrop(type) is { } inherited && (ReturnsValue(type) || ReturnsValue(inherited)) ? inherited : null;
    }

    public static bool ChainsBaseDrop(Method method)
    {
        return method is { Name: "Drop", ParametersList.Count: 0, Modifiers.IsStatic: false, DeclaringType: ClassType declaring } && InheritedDrop(declaring) is not null;
    }

    private static bool Extended(ConcreteType type)
    {
        var seen = new HashSet<ConcreteType>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<ConcreteType>(CloneDemand.SubclassesOf(type));

        while(pending.TryPop(out var subclass))
        {
            if(!seen.Add(subclass))
            {
                continue;
            }

            if(OwnsDrop(subclass))
            {
                return true;
            }

            foreach(var deeper in CloneDemand.SubclassesOf(subclass))
            {
                pending.Push(deeper);
            }
        }

        return false;
    }

    private static bool OwnsDrop(ConcreteType type)
    {
        return Declares(type) || (DropsAtScopeExit(type) && DroppableFields(type).Count > 0);
    }

    private static bool ReturnsValue(ConcreteType type)
    {
        return type.MethodsList.Find(method => method.Name == "Drop" && method.ParametersList.Count == 0) is { } drop && !OptionalUnion.IsVoid(drop.ReturnType);
    }

    /// <summary>
    /// The instance fields a synthesized drop releases, in DECLARATION order -- the reverse of the
    /// order locals drop in, because these are parts of one value rather than a sequence of bindings
    /// and the declaration is the only order they have.
    /// </summary>
    public static List<Field> DroppableFields(ConcreteType type)
    {
        return type.FieldsList
            .Where(field => !field.Modifiers.IsStatic
                && (ExitAction(field.Type) is not null || IsDroppableParameter(field.Type) || TaskResult.Awaits(field.Type)))
            .ToList();
    }

    public static bool IsDroppableParameter(IMistType type)
    {
        return (type as TypeParameter ?? Optional(type) as TypeParameter) is { } parameter
            && parameter.ConstraintsList.Exists(constraint => constraint is KeywordConstraint
            {
                Kind: TypeParameterConstraintKind.Linear
                    or TypeParameterConstraintKind.Affine
                    or TypeParameterConstraintKind.Relevant,
            });
    }

    /// <summary>
    /// A generic field is released through the runtime, which is the cost of a discipline constraint
    /// carrying no member: nothing in the emitted C# says a T has a Drop, so nothing but the runtime
    /// can find it, and a linear type with nothing to release has none.
    /// </summary>
    public static string FieldDrop(Field field)
    {
        var held = $"this.{IdentifierSpelling.Of(field.Name)}";

        if(TaskResult.Awaits(field.Type) && UnionDropEmitter.Carrier(field.Type) is null)
        {
            var present = BodyEmitter.TemporaryName();
            return TaskResult.IsTask(field.Type)
                ? $"if ({held} is {{ }} {present}) {{ {TaskReleases.Complete(present)}; }}"
                : TaskReleases.Completion(held, field.Type, blocking: true);
        }

        return $"{DropChain(held, field.Type)};";
    }

    /// <summary>
    /// The fields a DECLARED drop still owes, which is every droppable one its body does not hand on.
    /// A container's obligation does not end because the author wrote a Drop of their own -- what they
    /// wrote is what happens IN ADDITION to releasing what it holds. A field returned out is moved, so
    /// `Drop()` returning its own value releases nothing. A linear field is released on exactly the paths
    /// that leave it held, as the plan says; any other droppable one keeps the whole-body approximation.
    /// </summary>
    public static List<(Field Field, LifetimeRelease Release)> ReleasedFields(Method drop, ConcreteType type, LifetimePlan lifetimes)
    {
        if(drop is not { Name: "Drop", ParametersList.Count: 0 } || drop.Body is not { } body)
        {
            return [];
        }

        var released = new List<(Field, LifetimeRelease)>();

        foreach(var field in DroppableFields(type))
        {
            var release = LocalLifetimes.IsHeld(field.Type)
                ? lifetimes.ReleaseOf(field)
                : body.Statements.Any(statement => Moves(statement, Field(field))) ? LifetimeRelease.None : LifetimeRelease.AtExit;

            if(release is not LifetimeRelease.None)
            {
                released.Add((field, release));
            }
        }

        return released;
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
        if(!Releases(declaration.Local.Type))
        {
            return LifetimeRelease.None;
        }

        if(lifetimes.Covers(declaration))
        {
            return lifetimes.ReleaseOf(declaration);
        }

        return declaration.Initializer is not null && !remainder.Any(statement => Moves(statement, Same(declaration.Local), IsDroppableParameter(declaration.Local.Type)))
            ? LifetimeRelease.AtExit
            : LifetimeRelease.None
            ;
    }

    public static LifetimeRelease ReleaseOf(LocalVariable target, IReadOnlyList<Statement> remainder, LifetimePlan lifetimes)
    {
        if(lifetimes.Covers(target))
        {
            return lifetimes.ReleaseOf(target);
        }

        return Releases(target.Type) && !remainder.Any(statement => Moves(statement, Same(target), IsDroppableParameter(target.Type)))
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
                    && !body.Statements.Any(statement => Moves(statement, Passing(parameter), IsDroppableParameter(parameter.Type)))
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
    /// must agree on which drops run. A value of a type parameter is <paramref name="stored"/>: a store of it into a field hands
    /// it to its holder, whose drop releases every field of a droppable type parameter (<see cref="FieldDrop"/>).
    /// </summary>
    private static bool Moves(object root, Func<Expression, bool> isTarget, bool stored = false)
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
                NewExpression creation => creation.Arguments.Any(argument => IsReference(argument, isTarget)),
                AssignmentExpression { Target: not LocalReferenceExpression } assignment when stored => IsReference(assignment.Value, isTarget),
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
            if(!IsReference(invocation.Arguments[i], isTarget))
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