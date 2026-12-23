using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal sealed record UnknownElementRelay(ClassType Owner, Indexer Indexer, IMistType? Closing, LentParameter Key, string Name)
{
    public bool IsExact => !UnknownEntries.IsObject(Key.Viewed);
}

/// <summary>
/// An index held as <c>unknown</c> that selects an indexer typed by the closing is the indexer's form of what
/// <see cref="UnknownLocationRelays"/> does for a call. C# cannot rename an indexer, so the relay is a method that takes the index
/// and answers an object whose <c>Value</c> reads and writes the element, which leaves an assignment or a compound assignment one
/// place to name and evaluates the receiver and the index once.
/// </summary>
internal static class UnknownElementRelays
{
    [ThreadStatic]
    private static List<UnknownElementRelay>? current;

    public static IEnumerable<IMistType> Lent => current?.Select(relay => relay.Key.Parameter.Type)
        .SelectMany(type => TypeParameterOccurrences.In(type).Prepend(type)) ?? [];

    public static IDisposable Enter(IEnumerable<object> nodes)
    {
        var enclosing = current;
        var relays = new List<UnknownElementRelay>();

        foreach(var node in nodes)
        {
            if(node is IndexExpression index && Lending(index) is { } lending && Find(relays, lending) is null)
            {
                relays.Add(lending with { Name = IdentifierSpelling.Generated("__element_lent", $"{relays.Count}") });
            }
        }

        current = relays;
        return new Scope(enclosing);
    }

    public static UnknownElementRelay? Of(IndexExpression index)
    {
        return current is { Count: > 0 } relays && Lending(index) is { } lending ? Find(relays, lending) : null;
    }

    public static void Emit(ClassType type, CSharpWriter writer, ref bool anyEmitted)
    {
        foreach(var relay in current?.FindAll(each => ReferenceEquals(each.Owner, type)) ?? [])
        {
            var indexer = relay.Indexer;
            using var closed = relay.Closing is ConstructedType closing ? TypeNameEmitter.Substituting(TypeSubstitution.ForReceiver(closing)) : null;
            var target = relay.Closing is { } selected ? $"(({TypeNameEmitter.Emit(SlotLift.Base(selected, type) ?? selected)})this)" : "this";
            var marker = OverloadNames.Marker(indexer) is { } named ? $"{OverloadNames.MarkerArgument(named)}, " : "";
            var (element, hidden) = ($"{target}[{marker}entered]", UnknownClosingRelays.Restricted(indexer.Type));
            var written = TypeNameEmitter.Emit(indexer.Type);
            var place = UnknownEntries.Element(
                hidden ? "object" : written,
                indexer.Getter is null ? null : $"() => {element}",
                indexer.Setter is null or { IsInit: true } ? null : $"value => {element} = {(hidden ? $"({written})" : "")}value");
            TypeEmitter.SeparateMember(writer, ref anyEmitted);
            writer.WriteLine($"internal object {relay.Name}(object index)");
            using(writer.Block())
            {
                writer.WriteLine($"var entered = {UnknownEntries.Enter("index", relay.Key.Viewed, relay.Key.Parameter.Type)};");
                writer.WriteLine($"return {place};");
            }
        }
    }

    private static UnknownElementRelay? Lending(IndexExpression index)
    {
        if(index is not { Indexer: { ParametersList: [var key], DeclaringType: { } declaring } indexer, ParameterType: not null }
            || indexer.Modifiers is { IsRef: true } or { IsIntrinsic: true } or { IsClrProjected: true }
            || RefStructs.Is(TypeNameEmitter.Closed(indexer.Type))
            || AsyncPromotion.IsPromoted(indexer.Getter) || AsyncPromotion.IsPromoted(indexer.Setter)
            || DefaultSlots.ConcreteReceiver(index.Receiver.Type) is not ConstructedType { Definition: ClassType viewed } view
            || !UnknownViews.IsClosedWithUnknown(view)
            || (declaring as ClassType ?? (declaring is AbstractType ? viewed : null)) is not { } owner
            || UnknownLocationRelays.Viewed(owner, view) is not { } viewedBy)
        {
            return null;
        }

        var closing = UnknownLocationRelays.Closing(owner, declaring);
        var lent = new LentParameter(key, viewedBy.Apply(UnknownLocationRelays.Written(closing, key.Type), interner: null), IsCollected: false);
        return UnknownLocationRelays.IsEntered([index.Index], lent, lent.Viewed, closing) ? new UnknownElementRelay(owner, indexer, closing, lent, "") : null;
    }

    private static UnknownElementRelay? Find(List<UnknownElementRelay> relays, UnknownElementRelay lending)
    {
        return relays.Find(relay => ReferenceEquals(relay.Owner, lending.Owner) && ReferenceEquals(relay.Indexer, lending.Indexer)
            && ContextKeys.Same(relay.Key.Viewed, lending.Key.Viewed));
    }

    private sealed class Scope(List<UnknownElementRelay>? enclosing) : IDisposable
    {
        public void Dispose()
        {
            current = enclosing;
        }
    }
}