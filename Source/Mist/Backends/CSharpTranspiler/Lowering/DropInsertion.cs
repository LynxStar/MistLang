using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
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
    /// What a value calls on the way out, or null for one with nothing to release. IDisposable, which the
    /// projector recognises on a CLR type, and Mist's Drop are the same obligation under two names.
    /// </summary>
    public static string? ExitAction(IMistType type)
    {
        if(Collapsed(type) is { } one)
        {
            return ExitAction(one);
        }

        if(ArrayPayload(type) is { } element && Droppable(element))
        {
            return "Drop";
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

        return HasEmittedDrop(type) || StoredElementToDrop(type) is not null ? "Drop" : null;
    }

    private static IMistType? ArrayPayload(IMistType type)
    {
        return OwnedTypes.DroppableArrayElement(type, CloneDemand.Clones ?? EmissionFlow.Graphs.Clones);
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
            if(Definition(current) is ConcreteType concrete && (Declares(concrete) || (concrete is not StructType && SynthesizesDrop(concrete))))
            {
                return concrete;
            }
        }

        return null;
    }

    public static string EndChain(string value, IMistType type, bool blocking, string? construction = null, bool dropsResult = false, bool awaitsDrop = false)
    {
        var closed = TypeNameEmitter.Closed(type);
        if(!ReferenceEquals(closed, type) && OwnedTypes.CanCarryLinear(type) && !Releases(closed))
        {
            return "";
        }

        if(TaskResult.Awaits(closed))
        {
            return TaskReleases.Completion(value, closed, blocking, dropsResult);
        }

        return awaitsDrop && CanAwait(closed, construction)
            ? AwaitedDrop(value, closed, construction)
            : OwedDrop(value, closed, construction) ?? $"{ScopeExitChain(value, type, construction)};";
    }

    public static string DropChain(string receiver, IMistType type, bool absentable = false, string? construction = null, bool awaits = false)
    {
        if(ResultDropEmitter.Release(receiver, type) is { } structural)
        {
            return structural;
        }

        if(Collapsed(type) is { } one)
        {
            return DropChain(receiver, one, absentable || !OwnedTypes.IsValue(one), construction);
        }

        type = TypeNameEmitter.Closed(type);
        if((IsDroppableParameter(type) || IsOwnedParameter(type)) && StoredElementToDrop(type) is null)
        {
            return LifetimeLowering.Release(receiver, ConstructionLowering.CarriesFieldState(type) ? construction : null);
        }

        if(Optional(type) is { } inner)
        {
            return DropChain(receiver, inner, absentable: true, construction);
        }

        if(ArrayPayload(type) is { } element && Droppable(element))
        {
            var item = BodyEmitter.TemporaryName();
            var release = TaskResult.Awaits(element) ? TaskReleases.Completion(item, element, blocking: true) : $"{HeldChain(item, element, null)};";
            var source = absentable ? $"({receiver} ?? System.Array.Empty<{TypeNameEmitter.Emit(element)}>())" : receiver;
            return LifetimeLowering.EndEach(source, item, release);
        }

        if(!HasEmittedDrop(type) && StoredElementToDrop(type) is { } stored)
        {
            return StoredDrop(receiver, type, stored, absentable);
        }

        if(ExitAction(type) is not { } action)
        {
            return receiver;
        }

        if(StructDrop(type) is { } drop && AsyncStructReceiver.NeedsCell(drop))
        {
            EmissionDiagnostics.RefuseImplicitDrop(drop);
            return receiver;
        }

        if(EndsThroughStep(type))
        {
            return StepCall(receiver, type, absentable, awaits && !absentable);
        }

        var arguments = construction is not null && PassesConstructionToDrop(type) ? construction : "";
        if(arguments.Length > 0)
        {
            action = ConstructionLowering.DropName(action);
        }

        if(HidesDispose(type))
        {
            receiver = $"(({TypeNames.Of("System.IDisposable")}{(absentable ? "?" : "")}){receiver})";
        }

        var access = absentable ? "?." : ".";
        var call = $"{receiver}{access}{action}({arguments})";
        var returned = TaskOfDrop(type) is { } task ? CompleteTask(ref call, task, type, awaits && !absentable) : DropReturns(type);

        return returned is not null && Owes(returned) ? EndReturned(call, type, returned, absentable) : call;
    }

    private static bool HasEmittedDrop(IMistType type)
    {
        return Declares(type) || SynthesizesDrop(type) || InheritedDrop(type) is not null;
    }

    private static IMistType? StoredElementToDrop(IMistType type)
    {
        return StoredLists.OwnedElement(type) is { } stored && OwnedTypes.DisciplineOf(stored) != SubstructuralDiscipline.Affine
            && Droppable(stored) ? stored : null;
    }

    private static string StoredDrop(string receiver, IMistType type, IMistType element, bool absentable, bool dispatch = true)
    {
        if(StoredLists.Storage(type) is { } list && !ReferenceEquals(type, list))
        {
            receiver = $"(({TypeNameEmitter.Emit(list)}{(absentable ? "?" : "")}){receiver})";
        }

        var item = BodyEmitter.TemporaryName();
        var release = TaskResult.Awaits(element) ? TaskReleases.Completion(item, element, blocking: true) : $"{HeldChain(item, element, null)};";
        if(dispatch)
        {
            return $"{StoredLists.RuntimeType()}.End({receiver}, {item} => {{ {release} }})";
        }

        var items = absentable ? $"({receiver}?.ToArray() ?? [])" : $"{receiver}.ToArray()";
        return LifetimeLowering.EndEach(items, item, release);
    }

    private static bool HidesDispose(IMistType type)
    {
        return Definition(type) is ClassType { IsDisposableDrop: true } declared
            && !OwnedTypes.Declarations(declared).Any(level => level.MethodsList.Exists(method =>
                method is { Name: "Dispose", ParametersList.Count: 0, Modifiers: { IsStatic: false, Accessibility: Accessibility.Public } }));
    }

    public static string ScopeExitChain(string receiver, IMistType type, string? construction = null)
    {
        return UnionDropEmitter.Carrier(type) is { } union && UnionDropEmitter.NarrowsAtScopeExit(union)
            ? NarrowedChain(receiver, union, UnionDropEmitter.ScopeExit, construction)
            : DropChain(receiver, type, construction: construction);
    }

    private static string HeldChain(string receiver, IMistType type, string? construction)
    {
        return UnionDropEmitter.Carrier(type) is { } union && UnionDropEmitter.NarrowsWhenHeld(union)
            ? NarrowedChain(receiver, union, UnionDropEmitter.Held, construction)
            : DropChain(receiver, type, construction: construction);
    }

    private static string NarrowedChain(string receiver, UnionType union, string release, string? construction)
    {
        return construction is not null && PassesConstructionToDrop(union)
            ? $"{receiver}.{ConstructionLowering.DropName(release)}({construction})"
            : $"{receiver}.{release}()";
    }

    private static bool PassesConstructionToDrop(IMistType type)
    {
        return (ConstructionLowering.TracksStructFields(type) && SynthesizesDrop(type))
            || ConstructionLowering.TracksDeclaredDrop(type)
            || (UnionDropEmitter.Carrier(type) is { } union && ConstructionLowering.Tracks(union) && ConstructionLowering.CarriesFieldState(union));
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

    internal static Method? StructDrop(IMistType type)
    {
        for(var definition = Definition(type) as StructType; definition is not null;)
        {
            if(definition.MethodsList.Find(OwnedTypes.IsDrop) is { } drop)
            {
                return drop;
            }

            definition = definition.BaseType is { } parent ? Definition(parent) as StructType : null;
        }

        return null;
    }

    public static ConcreteType? StorageOwner(Method method, ConcreteType emitting)
    {
        if(emitting.MethodsList.Contains(method))
        {
            return emitting;
        }

        return emitting is StructType && method is { Name: "Drop", ParametersList.Count: 0, Modifiers.IsStatic: false, DeclaringType: StructType declaring }
            && UnsafeReach.DerivesFrom(emitting, declaring) ? emitting : null;
    }

    /// <summary>
    /// The fields a DECLARED drop still owes, which is every droppable one its body does not hand on.
    /// A container's obligation does not end because the author wrote a Drop of their own -- what they
    /// wrote is what happens IN ADDITION to releasing what it holds. A field returned out is moved, so
    /// `Drop()` returning its own value releases nothing. A tracked field is released on exactly the paths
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
            var release = lifetimes.Covers(field) || LocalLifetimes.IsTracked(EmissionFlow.Graphs, field.Type)
                ? lifetimes.ReleaseOf(field)
                : body.Statements.Any(statement => Moves(statement, Field(field))) ? LifetimeRelease.None : LifetimeRelease.AtExit;

            if(release is not LifetimeRelease.None)
            {
                released.Add((field, release));
            }
        }

        return released;
    }

    public static List<(InstanceStorage Slot, LifetimeRelease Release)> ReleasedStorage(Method drop, ConcreteType type, LifetimePlan lifetimes)
    {
        if(drop is not { Name: "Drop", ParametersList.Count: 0, Body: not null })
        {
            return [];
        }

        return [.. InstanceStorage.Layout(type).SelectMany(owner => ReleasedDeclaredStorage(drop, owner, lifetimes))];
    }

    private static IEnumerable<(InstanceStorage Slot, LifetimeRelease Release)> ReleasedDeclaredStorage(Method drop, ConcreteType type, LifetimePlan lifetimes)
    {
        var fields = ReleasedFields(drop, type, lifetimes);
        var released = InstanceStorage.Of(type).Where(slot => slot.Field is not null)
            .SelectMany(slot => fields.Where(owed => ReferenceEquals(owed.Field, slot.Field)).Select(owed => (Slot: slot, owed.Release)))
            .Concat(ReleasedProperties(drop, type, lifetimes));
        return InDeclarationOrder(released, owed => owed.Slot);
    }

    public static List<InstanceStorage> StorageOwedBy(Method drop, ConcreteType type)
    {
        return drop is { Name: "Drop", ParametersList.Count: 0, Body: { } body }
            ? [.. ReleasedStorage(drop, type, LocalLifetimes.Plan(EmissionFlow.Graphs, body, drop, type)).Select(released => released.Slot)]
            : [];
    }

    private static IEnumerable<(InstanceStorage Slot, LifetimeRelease Release)> ReleasedProperties(Method drop, ConcreteType type, LifetimePlan lifetimes)
    {
        if(drop is not { Name: "Drop", ParametersList.Count: 0 } || drop.Body is not { } body)
        {
            yield break;
        }

        foreach(var slot in DroppableStorage(type).Where(slot => slot.Property is not null))
        {
            var release = lifetimes.Covers(slot.Member) ? lifetimes.ReleaseOf(slot.Member)
                : HandedThroughout.HandsOn(EmissionFlow.Graphs, body, slot.Property!) ? LifetimeRelease.None : LifetimeRelease.AtExit;
            if(release is not LifetimeRelease.None)
            {
                yield return (slot, release);
            }
        }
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
            && member is not ConcreteType { IsSupplied: true }
            && member.MethodsList.Exists(
                method => method.Name == "Drop" && method.ParametersList.Count == 0)
            ;
    }

    public static LifetimeRelease ReleaseOf(
        LocalDeclarationStatement declaration, IReadOnlyList<Statement> remainder, LifetimePlan lifetimes, bool awaitFollows = false)
    {
        if(declaration.Local.IsRef || !Releases(TypeNameEmitter.Closed(declaration.Local.Type)))
        {
            return LifetimeRelease.None;
        }

        var clones = CloneDemand.Clones ?? EmissionFlow.Graphs.Clones;
        if((awaitFollows && BodyEmitter.ResumesByCopy(declaration, lifetimes.Tiers, remainder))
            || HoldsLeaseCopy(declaration, lifetimes, lent: StructLeases.Held(declaration, lifetimes.Tiers, clones, awaitFollows).Any()))
        {
            return LifetimeRelease.AtExit;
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

    public static LifetimeRelease ReleaseOf(LocalDeclarationStatement declaration, LifetimePlan lifetimes, bool awaitFollows = false)
    {
        if(declaration.Local.IsRef)
        {
            return LifetimeRelease.None;
        }

        var lent = StructLeases.Held(declaration, lifetimes.Tiers, CloneDemand.Clones ?? EmissionFlow.Graphs.Clones, awaitFollows).Any();
        return Releases(declaration.Local.Type) && ((awaitFollows && BodyEmitter.ResumesByCopy(declaration, lifetimes.Tiers, null))
            || HoldsLeaseCopy(declaration, lifetimes, lent)) ? LifetimeRelease.AtExit : lifetimes.ReleaseOf(declaration);
    }

    private static bool HoldsLeaseCopy(LocalDeclarationStatement declaration, LifetimePlan lifetimes, bool lent)
    {
        return StructLeases.HoldsCopy(declaration, lifetimes.Tiers, CloneDemand.Clones ?? EmissionFlow.Graphs.Clones, lent);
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
    /// A statement whose discarded task must complete at scope exit. A sync conditional call
    /// completes at the statement even though the model still carries the optional task. An
    /// assignment such as `this.Pending = task;` transfers the obligation to the field.
    /// </summary>
    public static bool IsDiscardedTask(Expression expression)
    {
        return !CompletesConditionalTaskImmediately(expression) && EndedValues.AwaitedAtExit(EmissionFlow.Graphs, expression).Any();
    }

    public static bool CompletesConditionalTaskImmediately(Expression expression)
    {
        return expression is InvocationExpression
        {
            InAsyncContext: false,
            Receiver: MemberAccessExpression { IsConditional: true },
            Method: { } method,
        }
            && TaskResult.IsTask(method.ReturnType)
            && !TaskResult.IsDrop(method)
            && OptionalUnion.InnerType(expression.Type) is { } inner
            && TaskResult.IsTask(inner);
    }

    public static bool IsAwaitable(IMistType type)
    {
        return TaskResult.Awaits(type);
    }

    /// <summary>
    /// The bindings a body owes something to at its end. Read by the promotion pass as well as by
    /// emission, because an awaited one makes the enclosing method async and the binder never saw it.
    /// </summary>
    public static List<LocalDeclarationStatement> ReleasedBindings(Block body, LifetimePlan? lifetimes = null)
    {
        var released = new List<LocalDeclarationStatement>();

        Collect(body.Statements, lifetimes ?? LocalLifetimes.Plan(EmissionFlow.Graphs, body), released);

        return released;
    }

    private static void Collect(
        IReadOnlyList<Statement> statements, LifetimePlan lifetimes, List<LocalDeclarationStatement> released)
    {
        for(var i = 0; i < statements.Count; i++)
        {
            if(statements[i] is LocalDeclarationStatement declaration
                && ReleaseOf(declaration, statements.Skip(i + 1).ToList(), lifetimes) != LifetimeRelease.None)
            {
                released.Add(declaration);
            }

            foreach(var nested in Nested(statements[i]))
            {
                Collect(nested.Statements, lifetimes, released);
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
    public static List<(Parameter Parameter, LifetimeRelease Release)> ReleasedParameters(Method method, Block? body, LifetimePlan lifetimes)
    {
        return ReleasedParameters(method.ParametersList, body, lifetimes);
    }

    public static List<(Parameter Parameter, LifetimeRelease Release)> ReleasedParameters(
        IEnumerable<Parameter> parameters, object? body, LifetimePlan lifetimes)
    {
        var released = new List<(Parameter, LifetimeRelease)>();

        foreach(var parameter in parameters)
        {
            var release = LocalLifetimes.IsTracked(EmissionFlow.Graphs, parameter.Type) || lifetimes.TaskOf(parameter) is not null
                ? lifetimes.ReleaseOf(parameter)
                : parameter.Modifier is { IsRef: false, Ownership: not (OwnershipKind.Borrowed or OwnershipKind.Frozen) }
                    && (LocalLifetimes.EntersOpen(parameter.Type) ? ReleasesInstalled(parameter.Type)
                        : DropsAtScopeExit(parameter.Type) && ExitAction(parameter.Type) is not null)
                    && (lifetimes.Follows(parameter) || body is null || !((body is Expression result && Passing(parameter)(result)) || Moves(body, Passing(parameter))))
                    ? lifetimes.Narrowed(parameter, LifetimeRelease.AtExit)
                    : LifetimeRelease.None;

            if(release is not LifetimeRelease.None)
            {
                released.Add((parameter, release));
            }
        }

        return released;
    }

    public static List<(Parameter Parameter, LifetimeRelease Release)> ReleasedAheadOf(Constructor constructor, LifetimePlan lifetimes)
    {
        var released = ReleasedParameters(constructor, constructor.Body, lifetimes);
        if(constructor.Body is not { } body || !constructor.ParametersList.Exists(parameter => RelevantHandoffs.Follows(EmissionFlow.Graphs, parameter, body)))
        {
            return released;
        }

        var kept = ReleasedParameters(constructor, body, LocalLifetimes.Plan(EmissionFlow.Graphs, body, constructor))
            .Where(owed => RelevantHandoffs.Follows(EmissionFlow.Graphs, owed.Parameter, body)).Select(owed => (owed.Parameter, LifetimeRelease.AtExit));
        return [.. released.Concat(kept).OrderBy(owed => constructor.ParametersList.IndexOf(owed.Parameter))];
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
        if(ResultTransfers.Payloads(type) is { Count: > 0 } payloads)
        {
            return payloads.Any(DropsAtScopeExit);
        }

        return UnionMembers.Of(type) is { } members
            ? members.Any(DropsAtScopeExit)
            : OwnedTypes.Unwrapped(type) is not TypeParameter
                && OwnedTypes.DisciplineOf(type) is SubstructuralDiscipline.Linear or SubstructuralDiscipline.Relevant;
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
                InvocationExpression invocation => MovesThroughArguments(invocation, isTarget) || IsExplicitDrop(invocation, isTarget),
                NewExpression creation => creation.Arguments.Where((argument, i) => IsReference(argument, isTarget) && !PassedTasks.Keeps(EmissionFlow.Graphs, creation, i)).Any(),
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
    /// A BY-REFERENCE parameter does not take the value: lending is a loan and the caller still owns
    /// what it lent, so the drop stays with it.
    /// </summary>
    private static bool MovesThroughArguments(InvocationExpression invocation, Func<Expression, bool> isTarget)
    {
        var parameters = invocation.Method?.ParametersList;

        for(var i = 0; i < invocation.Arguments.Count; i++)
        {
            if(!IsReference(invocation.Arguments[i], isTarget) || PassedTasks.Keeps(EmissionFlow.Graphs, invocation, i))
            {
                continue;
            }

            if(parameters is null || i >= parameters.Count || !parameters[i].Modifier.IsRef)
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