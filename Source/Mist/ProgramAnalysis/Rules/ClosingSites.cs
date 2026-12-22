using Mist.Generated;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// Where a value meets a closing that no proof site of its own visits, judged at the step the flow
/// evaluates the value: a switch arm's result, the right of <c>??</c>, an array literal's element, a tuple
/// literal's element typed by the tuple it initializes (<see cref="TupleLiteralSlots"/>), an
/// expression-bodied lambda's result, a with block's value, and a field or property initializer, a default
/// block's entry or a getter's expression body, each of which is a body root. Also which closing each capture fills, so a
/// contract naming a sibling slot reads the sibling from the closing's own argument for it, and which
/// creation an initializer entry belongs to, whose captures the entry meets by equality. And which captures stand
/// for one value wherever they are nested (<see cref="Values"/>): a call's, a method group's or a receiver's own,
/// except one written inside a type the call states, and which call each of a call's own belongs to (<see cref="CallOf"/>).
/// A capture a method's call closes with also reads the slots of the call's owner -- the receiver's type, an enclosing type,
/// an extension block -- from the substitution the binder recorded for the call. A receiver's slot the binder captured but
/// no node declares is read through its initializer once the receiver is evaluated (<see cref="ReceivedBy"/>).
/// </summary>
internal sealed class ClosingSites
{
    public readonly record struct Target(IMistType Type, SlotMeeting? Meeting, bool IsPropertyGetter = false, bool OwesRefinement = false, PlainEntry Plain = PlainEntry.None);

    public static readonly ClosingSites None = new();

    private readonly Dictionary<Expression, Target> targets = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<ReplaceExpression, List<(Expression Value, IMistType Type, SlotMeeting Meeting)>> replacements = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<SlotCapture, IReadOnlyDictionary<TypeParameter, IMistType>> closings = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<ObjectInitializerAssignment, NewExpression> creators = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<SlotCapture> values = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<SlotCapture, InvocationExpression> calls = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<SlotCapture, SyntaxNode> at = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<SlotCapture> declared = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Expression, List<(IReadOnlyDictionary<TypeParameter, IMistType> Closing, SyntaxNode At)>> received = new(ReferenceEqualityComparer.Instance);

    public IReadOnlySet<SlotCapture> Values => values;

    public static ClosingSites Of(AnalysisContext context)
    {
        var sites = new ClosingSites();
        var bound = new List<Expression>();

        foreach(var node in context.Nodes)
        {
            switch(node)
            {
                case SwitchExpression switched:
                    foreach(var arm in switched.Arms)
                    {
                        sites.targets[arm.Result] = new Target(switched.Type, null);
                    }

                    break;

                case CoalesceExpression coalesce:
                    sites.targets[coalesce.Right] = new Target(coalesce.Type, null, OwesRefinement: true, Plain: PlainEntry.Factory);
                    break;

                case ArrayLiteralExpression literal:
                    foreach(var element in literal.Elements)
                    {
                        sites.targets[element] = new Target(literal.ElementType, null);
                    }

                    break;

                case TupleLiteralExpression { Type: ITupleType tuple } literal:
                    foreach(var (element, expected) in literal.Elements.Zip(tuple.ElementTypes))
                    {
                        if(!ReferenceEquals(element.Type, expected))
                        {
                            sites.targets[element] = new Target(expected, null);
                        }
                    }

                    break;

                case LambdaExpression { Result: { } result } lambda when ResultTarget(lambda) is { } target:
                    sites.targets[result] = new Target(target, null);
                    break;

                case NewExpression { Captures.Count: > 0 } creation:
                    foreach(var entry in creation.Initializer)
                    {
                        sites.creators[entry] = creation;
                    }

                    break;

                case WithBlockStatement ambient when !ReferenceEquals(ambient.KeyType, ambient.Value.Type):
                    sites.targets[ambient.Value] = new Target(ambient.KeyType, SlotMeeting.Fit with { Declared = ambient.KeyType, TargetSite = ambient.DeclarationNode });
                    break;

                case InvocationExpression or FunctionReferenceExpression or MemberAccessExpression or IndexExpression:
                    var owned = SlotCapture.Of(node);
                    var held = owned.Except(SlotMeeting.Inside(owned, node switch
                    {
                        InvocationExpression call => Stated(call),
                        FunctionReferenceExpression reference => reference.TypeArguments,
                        _ => null,
                    })).ToList();
                    sites.values.UnionWith(held);

                    if(node is InvocationExpression invocation)
                    {
                        foreach(var capture in held)
                        {
                            sites.calls[capture] = invocation;
                        }

                        if(invocation is { Method.TypeParametersList: { Count: > 0 } inferred, ParameterTypes: not null })
                        {
                            bound.AddRange(invocation.Arguments.SelectMany(argument => MetByBinding(argument, inferred)));
                        }
                    }

                    break;
            }

            foreach(var capture in SlotCapture.Of(node))
            {
                _ = sites.declared.Add(capture);

                if(ClosingOf(node, capture) is { } closing)
                {
                    sites.closings[capture] = closing;
                    sites.at[capture] = node switch
                    {
                        Expression written => written.Node,
                        Pattern tested => tested.Node,
                        _ => capture.Initializer.Node,
                    };
                }
            }
        }

        foreach(var part in bound)
        {
            _ = sites.targets.Remove(part);
        }

        var registry = context.Model.ConstructorConstraintClosures;
        var calls = registry.Closings.Concat(registry.OpenClosings).Where(closing => closing.Parameter.DeclaringMethod is not null)
            .DistinctBy(closing => closing.Closing.Bindings, ReferenceEqualityComparer.Instance);
        foreach(var (call, node) in calls.Select(closing => (closing.Closing.Bindings, closing.Node)))
        {
            var captures = call.Values.OfType<CapturedValue>().Select(value => value.Capture).ToList();
            foreach(var captured in captures.Where(sites.declared.Contains))
            {
                sites.closings[captured] = Owned(sites.closings.GetValueOrDefault(captured), call);
            }

            foreach(var receiver in captures.Where(captured => !sites.declared.Contains(captured)).Select(captured => captured.Initializer)
                .OfType<MemberAccessExpression>().Select(read => read.Receiver).Distinct(ReferenceEqualityComparer.Instance).Cast<Expression>())
            {
                if(!sites.received.TryGetValue(receiver, out var held))
                {
                    sites.received[receiver] = held = [];
                }

                held.Add((Owned(null, call), node));
            }
        }

        foreach(var root in context.Bodies)
        {
            if(root.Root is Expression expression && Declaration(root) is { Type: { } type, Site: var site })
            {
                var meeting = SlotMeeting.Fit with { Declared = type, TargetSite = site };
                var getter = root.Member is Property property && ReferenceEquals(expression, property.Getter?.ExpressionBody);
                sites.targets[expression] = new Target(type, meeting, IsPropertyGetter: getter, OwesRefinement: root.Member is Indexer or null, root.Member switch
                {
                    Indexer => PlainEntry.Factory,
                    null => PlainEntry.Conversion,
                    _ => PlainEntry.None,
                });
                if(HasTuple(expression))
                {
                    sites.MeetTuple(expression, type, meeting, context.Model.TypeInterner);
                }
            }
        }

        sites.FindTupleMeetings(context);

        return sites;
    }

    public Target? TargetOf(Expression value)
    {
        return targets.TryGetValue(value, out var target) ? target : null;
    }

    public bool OwesProof(object node)
    {
        return (node is Expression value && TargetOf(value) is { } target && Owes(value, target.Type, target.Meeting))
            || (node is ReplaceExpression replace && Replaced(replace).Any(element => Owes(element.Value, element.Type, element.Meeting)));
    }

    private static bool Owes(Expression value, IMistType type, SlotMeeting? meeting)
    {
        return SlotIdentity.OwesThroughOperands(value, type)
            || (meeting is not null && SlotIdentity.OwesThrough(meeting.Receiver, type, meeting.Declared, meeting.Path));
    }

    public IReadOnlyList<(Expression Value, IMistType Type, SlotMeeting Meeting)> Replaced(ReplaceExpression replace)
    {
        return replacements.GetValueOrDefault(replace) ?? [];
    }

    private void FindTupleMeetings(AnalysisContext context)
    {
        var interner = context.Model.TypeInterner;
        foreach(var node in context.Nodes)
        {
            var arguments = node switch
            {
                InvocationExpression call when call.Arguments.Any(HasTuple) => ArgumentClosing.Of(interner, call.Arguments, call.ParameterTypes,
                    call.Parameters, (call.Receiver as MemberAccessExpression)?.Receiver, call.Signature,
                    [.. call.Captures, .. (call.Receiver as MemberAccessExpression)?.Captures ?? []], Stated(call), OwnSlots.Path(call)),
                NewExpression creation when creation.Arguments.Any(HasTuple) => ArgumentClosing.Of(interner, creation.Arguments, creation.ParameterTypes,
                    creation.Constructor?.ParametersList, null, creation.Constructor, creation.Captures, Stated(creation), null),
                ObjectInitializerAssignment { IsTargetFailed: false, Add: { } add } entry when HasTuple(entry.Value) =>
                    ArgumentClosing.Of(interner, [entry.Value], entry.AddParameterTypes, add.ParametersList, null, add, CreatorOf(entry), StatedFor(entry), null),
                _ => [],
            };

            foreach(var argument in arguments.Where(argument => !argument.TypeOnly && argument.Meeting is not { Exact.Count: 0, Receiver: null, Alike: false, TargetSite: null }))
            {
                MeetTuple(argument.Value, argument.Target, argument.Meeting, interner);
            }

            switch(node)
            {
                case ObjectInitializerAssignment { IsTargetFailed: false, Add: null, TargetType: { } target } member when HasTuple(member.Value):
                    MeetTuple(member.Value, target, MemberMeeting(member), interner);
                    break;

                case LocalDeclarationStatement { Initializer: { } value, Local: var local } when HasTuple(value):
                    MeetTuple(value, local.Type, SlotMeeting.Fit with { Declared = local.Type, TargetSite = local.DeclarationNode }, interner);
                    break;

                case WithBlockStatement ambient when HasTuple(ambient.Value):
                    MeetTuple(ambient.Value, ambient.KeyType,
                        SlotMeeting.Fit with { Declared = ambient.KeyType, TargetSite = ambient.DeclarationNode }, interner);
                    break;

                case ReturnStatement { Value: { } value, TargetType: { } target } when HasTuple(value):
                    MeetTuple(value, target, SlotMeeting.Fit with { Declared = target, TargetSite = ReturnSite(value, context.MemberOf(node)) }, interner);
                    break;

                case AssignmentExpression assignment when HasTuple(assignment.Value) && StorageLocations.NotAssignable(assignment.Target) is null:
                    MeetTuple(assignment.Value, StorageClosing.Assigned(assignment, interner), StorageClosing.Meeting(assignment.Target), interner);
                    break;

                case ReplaceExpression replace when HasTuple(replace.Value) && !context.HasFailure(replace) && StorageLocations.NotAssignable(replace.Slot) is null:
                    // A replace evaluates its value before it evaluates the slot and declares the slot's captures.
                    replacements[replace] = [];
                    MeetTuple(replace.Value, replace.Slot.Type, StorageClosing.Meeting(replace.Slot), interner, replacements[replace]);
                    break;
            }
        }

        foreach(var constructor in context.Types.OfType<ConcreteType>().SelectMany(type => type.ConstructorsList))
        {
            if(constructor.ChainedConstructor is not { } chained || !constructor.ChainArgumentsList.Any(HasTuple))
            {
                continue;
            }

            foreach(var argument in ArgumentClosing.Of(interner, constructor.ChainArgumentsList, constructor.ChainParameterTypes,
                chained.ParametersList, null, chained, null, null, null).Where(argument => !argument.TypeOnly))
            {
                MeetTuple(argument.Value, argument.Target, argument.Meeting, interner);
            }
        }
    }

    private static SyntaxNode? ReturnSite(Expression value, object? member)
    {
        for(var node = value.Node.Parent; node is not null; node = node.Parent)
        {
            if(node is LambdaExpressionNode or AsyncBlockExpressionUnaryNode)
            {
                return null;
            }

            if(SlotIdentity.ReturnTypeSite(node) is { } site)
            {
                return site;
            }
        }

        return SlotIdentity.ReturnSite(member);
    }

    private static bool HasTuple(Expression value)
    {
        var written = SlotReads.Written(value);
        return written is TupleLiteralExpression || SlotIdentity.Parts(written).Any(HasTuple);
    }

    private void MeetTuple(Expression value, IMistType target, SlotMeeting meeting, TypeInterner interner,
        List<(Expression Value, IMistType Type, SlotMeeting Meeting)>? deferred = null)
    {
        var written = SlotReads.Written(value);
        if(written is TupleLiteralExpression literal && TupleLiteralSlots.Expected(target, literal.Elements.Count, interner) is { } expected)
        {
            var declared = TupleLiteralSlots.Expected(meeting.Declared, literal.Elements.Count, interner);
            for(var i = 0; i < literal.Elements.Count; i++)
            {
                var element = literal.Elements[i];
                var met = meeting with { Declared = declared?[i] };
                if(!ReferenceEquals(element.Type, expected[i]) || met.Receiver is not null || SlotIdentity.OwesThroughOperands(element, expected[i]))
                {
                    if(deferred is null)
                    {
                        targets[element] = new Target(expected[i], met);
                    }
                    else
                    {
                        _ = targets.Remove(element);
                        if(Owes(element, expected[i], met))
                        {
                            deferred.Add((element, expected[i], met));
                        }
                    }
                }

                MeetTuple(element, expected[i], met, interner, deferred);
            }

            return;
        }

        foreach(var part in SlotIdentity.Parts(written))
        {
            MeetTuple(part, target, meeting, interner, deferred);
        }
    }

    public SlotMeeting MemberMeeting(ObjectInitializerAssignment entry)
    {
        var (type, site) = StorageClosing.Declaration(entry.Member);
        var exact = CreatorOf(entry);
        return new SlotMeeting(exact)
        {
            Inner = SlotMeeting.Inside(exact, StatedFor(entry)),
            Declared = type,
            TargetSite = site,
        };
    }

    public IReadOnlyList<SlotCapture> CreatorOf(ObjectInitializerAssignment entry)
    {
        return creators.GetValueOrDefault(entry)?.Captures ?? [];
    }

    public IReadOnlyList<IMistType>? StatedFor(ObjectInitializerAssignment entry)
    {
        return creators.GetValueOrDefault(entry) is { } creation ? Stated(creation) : null;
    }

    public static IReadOnlyList<IMistType>? Stated(InvocationExpression call)
    {
        return (call.Receiver as MemberAccessExpression)?.TypeArguments ?? (call.Receiver as MethodReferenceExpression)?.TypeArguments;
    }

    public static IReadOnlyList<IMistType>? Stated(NewExpression creation)
    {
        return (SlotReads.Plain(creation.Type) as ConstructedType)?.TypeArguments;
    }

    public InvocationExpression? CallOf(SlotCapture capture)
    {
        return calls.GetValueOrDefault(capture);
    }

    public IReadOnlyDictionary<TypeParameter, IMistType>? ClosingOf(SlotCapture capture)
    {
        return closings.GetValueOrDefault(capture);
    }

    public bool Declares(SlotCapture capture)
    {
        return declared.Contains(capture);
    }

    public IReadOnlyList<(IReadOnlyDictionary<TypeParameter, IMistType> Closing, SyntaxNode At)> ReceivedBy(Expression receiver)
    {
        return received.GetValueOrDefault(receiver) ?? [];
    }

    public SyntaxNode? SiteOf(SlotCapture capture)
    {
        return at.GetValueOrDefault(capture);
    }

    public static IMistType? ResultTarget(LambdaExpression lambda)
    {
        if(lambda.Type is not IFunctionType function)
        {
            return null;
        }

        var declared = lambda.IsAsync ? TaskResult.Of(function.ReturnType) ?? function.ReturnType : function.ReturnType;

        return OptionalUnion.IsVoid(declared) ? null : declared;
    }

    private static (IMistType? Type, SyntaxNode? Site) Declaration(SourceRoot root)
    {
        return root.Member switch
        {
            Field field when ReferenceEquals(root.Root, field.Initializer) => (field.Type, field.DeclarationNode),
            Property property when ReferenceEquals(root.Root, property.Initializer) || ReferenceEquals(root.Root, property.Getter?.ExpressionBody)
                => (property.Type, property.DeclarationNode),
            Indexer indexer when ReferenceEquals(root.Root, indexer.Getter?.ExpressionBody) => (indexer.Type, indexer.DeclarationNode),
            null when root.Initializes is { } field => (field.Type, field.DeclarationNode),
            _ => default,
        };
    }

    // A switch or ?? passed where a call infers the method's parameter is typed with that open parameter, so its arms and right
    // operand meet the binding the call infers, through the argument's own operands (SlotIdentity.Judge), and not the open type.
    private static IEnumerable<Expression> MetByBinding(Expression value, IReadOnlyList<TypeParameter> inferred)
    {
        var written = SlotReads.Written(value);

        return written is SwitchExpression or CoalesceExpression && TypeParameterOccurrences.In(written.Type).Overlaps(inferred)
            ? SlotIdentity.Parts(written).SelectMany(part => MetByBinding(part, inferred).Prepend(part))
            : [];
    }

    private static Dictionary<TypeParameter, IMistType> Owned(IReadOnlyDictionary<TypeParameter, IMistType>? own, IReadOnlyDictionary<TypeParameter, IMistType> call)
    {
        var closing = new Dictionary<TypeParameter, IMistType>(own ?? new Dictionary<TypeParameter, IMistType>(), ReferenceEqualityComparer.Instance);
        foreach(var (parameter, argument) in call)
        {
            _ = closing.TryAdd(parameter, argument);
        }

        return closing;
    }

    private static IReadOnlyDictionary<TypeParameter, IMistType>? ClosingOf(object node, SlotCapture capture)
    {
        foreach(var (parameters, arguments) in Closings(node))
        {
            if(arguments.Any(argument => ReferenceEquals(argument, capture.Value)))
            {
                return parameters.Zip(arguments).ToDictionary(pair => pair.First, pair => pair.Second, ReferenceEqualityComparer.Instance as IEqualityComparer<TypeParameter>);
            }
        }

        return null;
    }

    private static IEnumerable<(IReadOnlyList<TypeParameter> Parameters, IReadOnlyList<IMistType> Arguments)> Closings(object node)
    {
        IEnumerable<IMistType> written = node switch
        {
            LocalDeclarationStatement declaration => [declaration.Local.Type],
            NewExpression creation => [creation.Type],
            ArrayCreationExpression array => [array.Type],
            StackallocExpression stack => [stack.Type],
            TypeTestPattern test => [test.NarrowedType],
            CastExpression cast => [cast.TargetType],
            AsExpression conversion => [conversion.TargetType],
            DefaultExpression defaulted => [defaulted.Type],
            ForEachStatement loop => [loop.Variable.Type],
            TupleDeconstructionStatement deconstruction => [.. deconstruction.Targets.Select(target => target.Type)],
            WithBlockStatement ambient => [ambient.KeyType],
            FunctionReferenceExpression reference => [.. reference.ClosedParameterTypes, .. reference.ClosedReturnType is { } returned ? [returned] : Array.Empty<IMistType>()],
            MemberAccessExpression { Receiver: TypeReferenceExpression typed } => [typed.ReferencedType],
            InvocationExpression call => [
                .. call.Receiver is MemberAccessExpression { Receiver: TypeReferenceExpression owner } ? [owner.ReferencedType] : Array.Empty<IMistType>(),
                .. call.ParameterTypes ?? [], .. (call.Receiver as MemberAccessExpression)?.TypeArguments ?? []],
            _ => [],
        };

        if(node is InvocationExpression { Method: { TypeParametersList.Count: > 0 } method, Receiver: MemberAccessExpression { TypeArguments.Count: > 0 } receiver }
            && method.TypeParametersList.Count == receiver.TypeArguments.Count)
        {
            yield return (method.TypeParametersList, receiver.TypeArguments);
        }

        if(node is FunctionReferenceExpression { Method.TypeParametersList: { Count: > 0 } parameters, TypeArguments: var arguments } && parameters.Count == arguments.Count)
        {
            yield return (parameters, arguments);
        }

        foreach(var type in written)
        {
            foreach(var closing in Constructed(type))
            {
                yield return closing;
            }
        }
    }

    private static IEnumerable<(IReadOnlyList<TypeParameter>, IReadOnlyList<IMistType>)> Constructed(IMistType type)
    {
        switch(type)
        {
            case ConstructedType { Definition: IHasTypeParameters declared } constructed when declared.TypeParametersList.Count == constructed.TypeArguments.Count:
                yield return (declared.TypeParametersList, constructed.TypeArguments);
                foreach(var argument in constructed.TypeArguments.SelectMany(Constructed))
                {
                    yield return argument;
                }

                break;

            case UnionType union:
                foreach(var constituent in union.Constituents.SelectMany(Constructed))
                {
                    yield return constituent;
                }

                break;

            case RefinedType refined:
                foreach(var beneath in Constructed(refined.BaseType))
                {
                    yield return beneath;
                }

                break;
        }
    }
}