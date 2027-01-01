using System.Collections.Immutable;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Handling;

/// <summary>
/// Which variables each value of one member's body may be held by or be reached from. A local holds what the paths to a use of
/// it may have put there, so reassigning it ends what it held. What the member stores in its own instance is followed by
/// field name, along those paths where <see cref="IsOrdered"/> and in any order otherwise; a value stored in any other
/// object is not followed.
/// </summary>
internal sealed partial class HeldValues
{
    private readonly FlowGraphs flowGraphs;

    private static readonly ImmutableHashSet<object> Nowhere = ImmutableHashSet.Create<object>(ReferenceEqualityComparer.Instance);

    private readonly Changeability changeability;
    private readonly Func<CalledMember, HandlingSignature?> signatureOf;
    private readonly MistType? enclosing;
    private readonly Holdings entered = Holdings.Empty;
    private readonly Dictionary<object, Expression> writtenBy = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, Expression> readFrom = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, NewExpression> building = new(ReferenceEqualityComparer.Instance);

    public HeldValues(FlowGraphs flowGraphs, IReadOnlyList<object> roots, object member, MistType? enclosing, Changeability changeability, Func<CalledMember, HandlingSignature?> signatureOf,
        Func<CalledMember, HandlingEffects?>? effectsOf = null)
    {
        this.flowGraphs = flowGraphs;
        this.effectsOf = effectsOf;
        this.changeability = changeability;
        this.signatureOf = signatureOf;
        this.enclosing = enclosing;
        this.member = member;
        this.roots = roots;
        IsInstanceFollowed = member is Constructor || enclosing is StructType;
        var clauses = member is Method method ? Clauses(method, null) : null;
        HasContext = clauses is not null;

        foreach(var root in roots)
        {
            Relate(root, null, clauses);
        }

        HasAsyncCalls = IsOrdered && (member is Method { Modifiers.IsAsync: true } || Nodes.Any(MayRunLater));
        (EffectSnapshot? Exit, ImmutableArray<FieldChanges> Amid) effects = (null, []);

        foreach(var argument in roots.OfType<Expression>())
        {
            effects = Follow(argument);
        }

        IsBuiltInSight = member is Constructor;

        if(member is Constructor constructor && CalledMember.Chaining(constructor) is { } chained)
        {
            IsBuiltInSight = false;
            Keep(Evaluation.Root, WholeInstance, StoredBy(Evaluation.Root, chained));
            Link(Evaluation.Root, chained);
            Link(Evaluation.Root, WholeInstance, Misused(chained) ?? []);

            if(effectsOf?.Invoke(chained) is { } building)
            {
                var taking = InContext(chained, constructor);
                IsBuiltInSight = !HoldsInstance(links.GetValueOrDefault(WholeInstance, Held.Nothing)) && !building.MayFinishLater;
                var before = taking.Context.Count > 0 && building.Exit is { Moves: var moves } ? Moved(Evaluation.Root, entered, moves, taking) : entered;
                entered = After(Evaluation.Root, before, building.Exit);
            }
        }

        foreach(var root in roots.Where(root => root is not Expression))
        {
            effects = Follow(root);
        }

        foreach(var site in implied)
        {
            LinkImplied(site);
        }

        Effects = IsOrdered ? OrderedEffects(effects.Exit, effects.Amid) : null;
    }

    public bool IsInstanceFollowed { get; }

    public ImmutableHashSet<Held> Instance => Stored.Add(new Held(Held.This));

    public ImmutableHashSet<Held> Of(Expression expression)
    {
        return Of(Evaluation.Root, expression);
    }

    private ImmutableHashSet<Held> Of(Evaluation scope, Expression expression)
    {
        return expression.Type is ErrorType ? Held.Nothing : changeability.Narrowed(Reached(scope, expression), expression.Type);
    }

    public ImmutableHashSet<Held> ReturnedBy(object body)
    {
        return ReturnedBy(Evaluation.Root, body);
    }

    private ImmutableHashSet<Held> ReturnedBy(Evaluation scope, object body)
    {
        var returned = body is Expression result ? [result] : BodyWalker.Returns(body).Select(statement => statement.Value).OfType<Expression>();

        return Union(scope, returned);
    }

    public AccessDirection DirectionOf(object node)
    {
        return writtenBy.TryGetValue(node, out var assignment) && StorageLocations.ReturnedReference(node) is null
            ? SourceWrite.Access(assignment)
            : AccessDirection.Read;
    }

    public Expression? ScrutineeOf(object pattern)
    {
        return readFrom.GetValueOrDefault(pattern);
    }

    public bool IsFollowed(IReadOnlySet<object> storages)
    {
        return storages.Count > 0 && (IsInstanceFollowed || !storages.Contains(Held.This));
    }

    public IReadOnlySet<object> StoragesOf(Expression location)
    {
        var place = SourcePlace.Of(location);
        return place switch
        {
            { Local: { IsRef: true } alias } => strays.Contains(alias) ? Nowhere : aliased.GetValueOrDefault(alias, Nowhere),
            { Local: { } local } => Nowhere.Add(local),
            { Site: SpreadExpression spread } => StoragesOf(spread.Operand),
            { Self: true } or { Backing: not null } => Nowhere.Add(Held.This),
            _ when place.Field is { Modifiers.IsStatic: false } || (place.Property is { } property && IsStored(property))
                => place.Receiver is null ? Nowhere.Add(Held.This)
                    : place.Receiver is ThisExpression || OwnedTypes.IsValueHolder(place.Receiver.Type) ? StoragesOf(place.Receiver) : Nowhere,
            _ => Nowhere,
        };
    }

    public IReadOnlySet<object> HomeOf(CalledMember called)
    {
        return called switch
        {
            { Building: { } creation } => Nowhere.Add(creation),
            { Receiver: null or ThisExpression } => Nowhere.Add(Held.This),
            { Receiver: var receiver } when OwnedTypes.IsValueHolder(receiver.Type)
                => StorageLocations.NotALocation(Operands.Unwrapped(receiver)) is not null && StoragesOf(receiver).Count == 0 ? Nowhere.Add(receiver) : StoragesOf(receiver),
            _ => Nowhere,
        };
    }

    public static bool IsOnOwnInstance(CalledMember called)
    {
        return called is { Building: null, Receiver: null or ThisExpression };
    }

    public bool IsOwnCopy(Expression receiver)
    {
        return OwnedTypes.IsValueHolder(receiver.Type)
            && (IsFollowed(StoragesOf(receiver)) || StorageLocations.NotALocation(Operands.Unwrapped(receiver)) is not null);
    }

    public IEnumerable<CalledMember> CallsAt(object node)
    {
        return CallsAt(Evaluation.Root, node);
    }

    private IEnumerable<CalledMember> CallsAt(Evaluation scope, object node)
    {
        return CalledMember.Of(node, enclosing, DirectionOf, building.GetValueOrDefault(node)).Select(called => InContext(scope, called, node));
    }

    public CalledMember? SetterAt(Expression target, Expression value)
    {
        return SetterAt(Evaluation.Root, target, value);
    }

    private CalledMember? SetterAt(Evaluation scope, Expression target, Expression value)
    {
        return CalledMember.Setting(target, value, enclosing) is { } setter ? InContext(scope, setter, target) : null;
    }

    private ImmutableHashSet<Held> Reached(Evaluation scope, Expression expression)
    {
        switch(expression)
        {
            case LocalReferenceExpression local:
                return ReadAt(scope, local) ?? Held.Nothing;

            case InvocationExpression or AsyncBlockExpression when ReadAt(scope, expression) is { } returned:
                return returned;

            case ThisExpression or BackingFieldReferenceExpression:
                return Instance;

            case var place when IsOwnPlace(place):
                return InstanceAt(scope, place);

            case FieldReferenceExpression or LiteralExpression or TypeReferenceExpression:
                return Held.Nothing;

            case MemberAccessExpression { Member: FieldResult { Field.Modifiers.IsStatic: true } or PropertyResult { Property: { Modifiers.IsStatic: true, Getter: null or { IsAuto: true } } } }:
                return Held.Nothing;

            case SpreadSourceReadExpression read:
                return Of(scope, read.Source);

            case ElementReadExpression element:
                return (element.OwnershipSource ?? readFrom.GetValueOrDefault(element)) is { } source ? Of(scope, source) : Held.Nothing;

            case NewExpression when ResultTransfers.Source(expression) is { } payload:
                return Of(scope, payload);

            case NewExpression creation:
                return Built(scope, creation);

            case StackallocExpression or DefaultExpression:
                return Held.Nothing;

            case ArrayLiteralExpression array:
                return array.Elements.Aggregate(Held.Nothing, (held, element) => held.Union(element is SpreadExpression spread
                    ? ElementsOf(Of(scope, spread.Operand), array.Type) : Of(scope, element)));

            case IndexExpression { Indexer: null, Slice: null } slice when Indexability.IsRange(slice.Index.Type) && Indexability.ArrayElement(slice.Receiver.Type) is not null:
                return ElementsOf(Of(scope, slice.Receiver), slice.Type);

            case CloneExpression { CopiesOwnedFields: false } clone:
                return CopyCalls.Declared(clone.Type) switch
                {
                    { IsDerivedClone: true } => Held.Nothing,
                    { } declared => Resulting(scope, new CalledMember(declared, declared.Name, TypeSubstitution.ForReceiver(clone.Type as ConstructedType), [])
                    {
                        Receiver = clone.Source,
                        RunsOnInstance = true,
                        DeclaringType = declared.DeclaringType,
                        IsForeign = ForeignMembers.Is(declared),
                    }),
                    null => Of(scope, clone.Source),
                };

            case LambdaExpression lambda:
                return ((object?)lambda.Body ?? lambda.Result) is { } body ? ReturnedBy(scope, body) : Held.Nothing;

            case AsyncBlockExpression block:
                return ReturnedBy(scope, block.Body);

            case AssignmentExpression assignment:
                return Of(scope, assignment.Value);

            case ReplaceExpression replace:
                return Of(scope, replace.Slot);

            case var _ when Operands.Alternatives(expression) is { } alternatives:
                return Union(scope, alternatives);

            case var _ when Operands.Conversion(expression) is { Operator: null } conversion:
                return Union(scope, SlotCapture.Of(expression).Select(capture => capture.Initializer).Append(conversion.Operand));

            case InvocationExpression when ResultTransfers.Source(expression) is { } payload:
                return Of(scope, payload);
        }

        var called = CallsAt(scope, expression).ToList();

        return called.Count > 0
            ? called.Aggregate(Held.Nothing, (held, member) => held.Union(Resulting(scope, member, expression)))
            : Union(scope, BodyWalker.ChildrenOf(expression).OfType<Expression>());
    }

    private ImmutableHashSet<Held> ElementsOf(ImmutableHashSet<Held> held, IMistType container)
    {
        return Indexability.ArrayElement(container) is { } element ? changeability.Narrowed(held, element) : held;
    }

    private ImmutableHashSet<Held> Resulting(Evaluation scope, CalledMember called, Expression? at = null)
    {
        if(signatureOf(called) is not { } signature)
        {
            return Union(scope, called.Arguments.Select(argument => argument.Value)).Union(ReceiverOf(scope, called))
                .Union(called.Member is null && at is InvocationExpression call ? Of(scope, call.Receiver) : Held.Nothing);
        }

        return [.. signature.Results.SelectMany(result => Mapped(scope, called, result.Source, result.OnlyIf))];
    }

    private IEnumerable<Held> Mapped(Evaluation scope, CalledMember called, object source, TypeParameter? onlyIf)
    {
        var passed = source switch
        {
            InstancePart part when called.RunsOnInstance => IsOnOwnInstance(called)
                ? [.. ReceiverOf(scope, called).Select(held => held.Source is InstancePart ? held with { Source = part } : held)]
                : ReceiverOf(scope, called),
            ContextBinding or AmbientValue when TakesFromCaller(called, source)
                => called.Context.Where(given => Equals(given.Source, source)).Aggregate(Held.Nothing, (held, given) => held.Union(ContextValue(scope, given))),
            _ when IsParameterOf(called, source) => Union(scope, called.Arguments.Where(argument => ReferenceEquals(argument.Parameter, source)).Select(argument => argument.Value)),
            _ => [new Held(source)],
        };

        return changeability.Closed(onlyIf, called.Closing).SelectMany(parameter => passed.Select(held => held with { OnlyIf = held.OnlyIf ?? parameter }));
    }

    /// <summary>
    /// What <paramref name="unseen"/>, recorded on the called member's signature, is here. What a constructor hands on of the
    /// object it builds is what it was given for it, which its signature names as well.
    /// </summary>
    public IEnumerable<Held> HandedOn(CalledMember called, IEnumerable<Held> unseen)
    {
        return unseen.SelectMany(handed => handed.Source switch
        {
            InstancePart when called.Building is { } building => called.Member is Constructor ? [] : Of(building),
            InstancePart => Mapped(Evaluation.Root, called, handed.Source, handed.OnlyIf),
            var source when ReferenceEquals(source, Held.Anything) => [handed],
            var source when IsParameterOf(called, source) => Mapped(Evaluation.Root, called, source, handed.OnlyIf),
            _ => [],
        });
    }

    private static bool IsParameterOf(CalledMember called, object source)
    {
        return called.Member is PropertyAccessor ? source is not (null or InstancePart or AmbientValue)
            : source is Parameter parameter && called.Member is Method method && method.ParametersList.Contains(parameter);
    }

    private ImmutableHashSet<Held> ReceiverOf(Evaluation scope, CalledMember called)
    {
        return called.Receiver is { } receiver ? Of(scope, receiver) : called.RunsOnInstance ? Instance : Held.Nothing;
    }

    private ImmutableHashSet<Held> Union(Evaluation scope, IEnumerable<Expression> values)
    {
        return values.Aggregate(Held.Nothing, (held, value) => held.Union(Of(scope, value)));
    }

    private void Relate(object node, Expression? scrutinee, Ambient? ambient)
    {
        RelateContext(node, ambient);

        if(node is FunctionReferenceExpression or PropertySubpattern or ListPattern or IndexExpression or CloneExpression or ForEachStatement)
        {
            implied.Add(node);
        }

        SourceWrite.Record(writtenBy, node, includeSpread: false);
        switch(node)
        {
            case ForEachStatement { ElementConversion: { } conversion } loop:
                ReadFrom(conversion, loop.Collection);
                break;

            case TupleDeconstructionStatement deconstruction:
                foreach(var conversion in deconstruction.ElementConversions.OfType<ImplicitConversionExpression>())
                {
                    ReadFrom(conversion, deconstruction.Initializer);
                }

                break;

            case NewExpression creation:
                foreach(var entry in creation.Initializer)
                {
                    building[entry] = creation;
                }

                break;

            case Pattern or PropertySubpattern or ListPatternElement when scrutinee is not null:
                readFrom[node] = scrutinee;
                break;
        }

        foreach(var child in BodyWalker.ChildrenOf(node))
        {
            Relate(child, node switch
            {
                IsPatternExpression test when child is Pattern => test.Scrutinee,
                SwitchExpression match when child is SwitchArm => match.Scrutinee,
                Pattern or PropertySubpattern or ListPatternElement => scrutinee,
                SwitchArm when child is Pattern => scrutinee,
                _ => null,
            }, node switch
            {
                WithBlockStatement block when ReferenceEquals(child, block.Body) => new Ambient(block.KeyType, block.Value, null, ambient),
                LambdaExpression lambda => new Ambient(null, null, null, ambient) { Lambda = lambda },
                LocalFunctionStatement function => Clauses(function.Function, new Ambient(null, null, null, ambient, function.Function)),
                _ => ambient,
            });
        }
    }

    private void ReadFrom(ImplicitConversionExpression conversion, Expression source)
    {
        foreach(var element in BodyWalker.DescendantsAndSelf(conversion).OfType<ElementReadExpression>())
        {
            readFrom[element] = source;
        }
    }
}