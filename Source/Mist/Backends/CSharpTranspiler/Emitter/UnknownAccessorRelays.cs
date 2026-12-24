using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal sealed record UnknownAccessorRelay(ClassType Owner, object Member, IMistType? Closing, LentParameter? Lent, UnknownReturn Returned, string Name)
{
    public PropertyAccessor? Suspending { get; init; }

    public LentParameter? Stored { get; init; }

    public bool IsExact => Lent is { Viewed: var viewed } && !UnknownEntries.IsObject(viewed);
}

/// <summary>
/// What <see cref="UnknownLocationRelays"/> does for a call, for an indexer whose index is held as <c>unknown</c>, for an
/// indexer or a property assigned a value held so, and for one that returns a location. C# can name none with an argument to cast, so the relay is a method. For a member
/// that returns a value it answers an object whose <c>Value</c> reads and writes the element, which leaves an assignment or a
/// compound assignment one place to name and evaluates the receiver and the index once. An accessor that awaits is a method of its
/// own, so its relay answers the task that method returns.
/// </summary>
internal static class UnknownAccessorRelays
{
    [ThreadStatic]
    private static List<UnknownAccessorRelay>? current;

    [ThreadStatic]
    private static Dictionary<Expression, Expression>? writes;

    public static IEnumerable<IMistType> Lent => current?.SelectMany(relay => new[] { relay.Lent?.Parameter.Type, relay.Stored?.Parameter.Type }).OfType<IMistType>()
        .SelectMany(type => TypeParameterOccurrences.In(type).Prepend(type)) ?? [];

    public static IDisposable Enter(IEnumerable<object> nodes)
    {
        var scope = new Scope(current, writes);
        var relays = new List<UnknownAccessorRelay>();
        var uses = nodes.OfType<Expression>().ToList();
        writes = new Dictionary<Expression, Expression>(ReferenceEqualityComparer.Instance);
        foreach(var assignment in uses.OfType<AssignmentExpression>())
        {
            _ = writes.TryAdd(assignment.Target, assignment.Value);
        }

        foreach(var use in uses.Where(use => !writes.ContainsKey(use)))
        {
            var suspending = AsyncAccessors.IsUse(use) ? AsyncAccessors.Called(use) : null;
            if(Lending(use is AssignmentExpression assignment ? assignment.Target : use, suspending) is { } lending && Find(relays, lending) is null)
            {
                relays.Add(lending with { Name = IdentifierSpelling.Generated("__accessor_lent", $"{relays.Count}") });
            }
        }

        current = relays;
        return scope;
    }

    public static bool Engages(Expression access)
    {
        return Lending(access, suspending: null) is not null;
    }

    public static UnknownAccessorRelay? Of(Expression access, PropertyAccessor? suspending = null)
    {
        return current is { Count: > 0 } relays && Lending(access, suspending) is { } lending ? Find(relays, lending) : null;
    }

    public static void Emit(ClassType type, CSharpWriter writer, ref bool anyEmitted)
    {
        foreach(var relay in current?.FindAll(each => ReferenceEquals(each.Owner, type)) ?? [])
        {
            using var closed = relay.Closing is ConstructedType closing ? TypeNameEmitter.Substituting(TypeSubstitution.ForReceiver(closing)) : null;
            var target = relay.Closing is { } selected ? $"(({TypeNameEmitter.Emit(SlotLift.Base(selected, type) ?? selected)})this)" : "this";
            TypeEmitter.SeparateMember(writer, ref anyEmitted);
            if(relay.Suspending is { } suspending)
            {
                EmitSuspending(relay, suspending, writer);
            }
            else if(relay.Member is Indexer indexer)
            {
                EmitElement(relay, indexer, target, writer);
            }
            else if(relay is { Member: Property assigned, Returned: UnknownReturn.Declared })
            {
                writer.WriteLine($"internal object {relay.Name}() => {Place(relay, assigned.Type, assigned.Getter, assigned.Setter, $"{target}.{IdentifierSpelling.Of(assigned.Name)}")};");
            }
            else if(relay.Member is Property property)
            {
                writer.WriteLine($"internal object {relay.Name}() => {UnknownReturns.Answer(relay.Returned, property.Type, $"{target}.{IdentifierSpelling.Of(property.Name)}")};");
            }
        }
    }

    private static void EmitElement(UnknownAccessorRelay relay, Indexer indexer, string target, CSharpWriter writer)
    {
        var key = indexer.ParametersList[0];
        var erased = relay.Lent is not null || UnknownClosingRelays.Restricted(key.Type);
        var marker = OverloadNames.Marker(indexer) is { } named ? $"{OverloadNames.MarkerArgument(named)}, " : "";
        var element = $"{target}[{marker}entered]";
        writer.WriteLine($"internal object {relay.Name}({(erased ? "object" : TypeNameEmitter.Emit(key.Type))} index)");
        using(writer.Block())
        {
            writer.WriteLine($"var entered = {Entered(relay, key, erased)};");
            writer.WriteLine($"return {(relay.Returned == UnknownReturn.Declared ? Place(relay, indexer.Type, indexer.Getter, indexer.Setter, element) : UnknownReturns.Answer(relay.Returned, indexer.Type, element))};");
        }
    }

    private static void EmitSuspending(UnknownAccessorRelay relay, PropertyAccessor accessor, CSharpWriter writer)
    {
        var (type, setter) = relay.Member is Indexer indexer ? (indexer.Type, indexer.Setter) : (((Property)relay.Member).Type, ((Property)relay.Member).Setter);
        var (hidden, written) = (UnknownClosingRelays.Restricted(type), TypeNameEmitter.Emit(type));
        var answered = hidden ? "object" : $"{TypeNames.Of("System.Threading.Tasks.Task")}<{written}>";
        var (parameters, arguments) = (new List<string>(), new List<string>());
        if(relay.Member is Indexer { ParametersList: [var key] })
        {
            parameters.Add("object index");
            arguments.Add(Entered(relay, key, erased: true));
        }

        if(ReferenceEquals(accessor, setter))
        {
            parameters.Add($"{(hidden || relay.Stored is not null ? "object" : written)} value");
            arguments.Add(Assigned(relay, type));
        }

        writer.WriteLine($"internal {answered} {relay.Name}({string.Join(", ", parameters)}) => this.{AsyncAccessors.Name(relay.Member, accessor)}({string.Join(", ", arguments)});");
    }

    private static string Entered(UnknownAccessorRelay relay, Parameter key, bool erased)
    {
        return relay.Lent is { Viewed: var viewed } ? UnknownEntries.Enter("index", viewed, key.Type) : erased ? UnknownEntries.Cast("index", key.Type) : "index";
    }

    private static string Assigned(UnknownAccessorRelay relay, IMistType type)
    {
        return relay.Stored is { } stored ? UnknownEntries.Enter("value", stored.Viewed, type) : UnknownClosingRelays.Restricted(type) ? $"({TypeNameEmitter.Emit(type)})value" : "value";
    }

    private static string Place(UnknownAccessorRelay relay, IMistType type, PropertyAccessor? getter, PropertyAccessor? setter, string element)
    {
        return UnknownEntries.Element(
            relay.Stored is not null || UnknownClosingRelays.Restricted(type) ? "object" : TypeNameEmitter.Emit(type),
            getter is null || AsyncPromotion.IsPromoted(getter) ? null : $"() => {element}",
            setter is null or { IsInit: true } || AsyncPromotion.IsPromoted(setter) ? null : $"value => {element} = {Assigned(relay, type)}");
    }

    private static UnknownAccessorRelay? Lending(Expression access, PropertyAccessor? suspending)
    {
        return access switch
        {
            IndexExpression { Indexer: { ParametersList: [var key], Modifiers: { IsIntrinsic: false, IsClrProjected: false } } indexer, ParameterType: not null } index
                when !RefStructs.Is(TypeNameEmitter.Closed(indexer.Type)) && (suspending is null || ConstructionLowering.ConstructionSetter(indexer) != suspending) =>
                Lending(index.Receiver.Type, indexer.DeclaringType, indexer, UnknownReturns.Of(indexer.Modifiers, index.Type, isConditional: false), (key, index.Index), Written(access, indexer.Type))
                    is { } lending ? lending with { Suspending = suspending } : null,
            MemberAccessExpression { Member: PropertyResult { Property: { Modifiers: { IsRef: true, IsStatic: false, IsIntrinsic: false, IsClrProjected: false } } property } } read
                when !AsyncPromotion.IsPromoted(property.Getter) =>
                Lending(read.Receiver.Type, property.DeclaringType, property, UnknownReturns.Of(property.Modifiers, read.Type, read.IsConditional), null),
            MemberAccessExpression { Member: PropertyResult { Property: { Modifiers: { IsRef: false, IsStatic: false, IsIntrinsic: false, IsClrProjected: false } } property } } written
                when Written(access, property.Type) is { } assigned && (suspending is null || ConstructionLowering.ConstructionSetter(property) != suspending) =>
                Lending(written.Receiver.Type, property.DeclaringType, property, UnknownReturn.Declared, null, assigned) is { } lending ? lending with { Suspending = suspending } : null,
            _ => null,
        };
    }

    private static (Parameter Parameter, Expression Value)? Written(Expression access, IMistType type)
    {
        return writes?.GetValueOrDefault(access) is { } value ? (new Parameter("value", type), value) : null;
    }

    private static UnknownAccessorRelay? Lending(
        IMistType receiver, MemberType? declaring, object member, UnknownReturn returned, (Parameter Parameter, Expression Value)? key,
        (Parameter Parameter, Expression Value)? assigned = null)
    {
        if(DefaultSlots.ConcreteReceiver(receiver) is not ConstructedType { Definition: ClassType viewed } view
            || !UnknownViews.IsClosedWithUnknown(view)
            || (declaring as ClassType ?? (declaring is AbstractType ? viewed : null)) is not { } owner)
        {
            return null;
        }

        var closing = UnknownLocationRelays.Closing(owner, declaring);
        var viewedBy = key is null && assigned is null ? null : UnknownLocationRelays.Viewed(owner, view);
        var (lent, stored) = (Entering(key, viewedBy, closing), returned == UnknownReturn.Declared ? Entering(assigned, viewedBy, closing) : null);
        return lent is null && stored is null && returned == UnknownReturn.Declared ? null : new UnknownAccessorRelay(owner, member, closing, lent, returned, "") { Stored = stored };
    }

    private static LentParameter? Entering((Parameter Parameter, Expression Value)? handed, TypeSubstitution? viewedBy, IMistType? closing)
    {
        if(handed is not var (parameter, value) || viewedBy is null)
        {
            return null;
        }

        var entering = new LentParameter(parameter, viewedBy.Apply(UnknownLocationRelays.Written(closing, parameter.Type), interner: null), IsCollected: false);
        return UnknownLocationRelays.IsEntered([value], entering, entering.Viewed, closing) ? entering : null;
    }

    private static UnknownAccessorRelay? Find(List<UnknownAccessorRelay> relays, UnknownAccessorRelay lending)
    {
        return relays.Find(relay => ReferenceEquals(relay.Owner, lending.Owner) && ReferenceEquals(relay.Member, lending.Member) && relay.Returned == lending.Returned
            && ReferenceEquals(relay.Suspending, lending.Suspending)
            && IsSame(relay.Lent, lending.Lent) && IsSame(relay.Stored, lending.Stored));
    }

    private static bool IsSame(LentParameter? entered, LentParameter? entering)
    {
        return entering is null ? entered is null : entered is not null && ContextKeys.Same(entered.Viewed, entering.Viewed);
    }

    private sealed class Scope(List<UnknownAccessorRelay>? enclosing, Dictionary<Expression, Expression>? enclosingWrites) : IDisposable
    {
        public void Dispose()
        {
            (current, writes) = (enclosing, enclosingWrites);
        }
    }
}