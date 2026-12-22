using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

public sealed partial class PartlyUnknownClosingEmissionTests
{
    [Theory]
    [InlineData("literal", "((Probe.R\u01C01\u01C0Any)(object)r)[((Probe.R\u01C01\u01C0Any)(object)r).\u01C0Prop_Count - 1]")]
    [InlineData("local", "(((Probe.R\u01C01\u01C0Any)(object)r) is var __e1 ? __e1 : default)[(n is var __e2 ? ((Probe.R\u01C01\u01C0Any)(object)__e1).\u01C0Prop_Count - __e2 : default)]")]
    [InlineData("index", "(((Probe.R\u01C01\u01C0Any)(object)r) is var __e1 ? __e1 : default)[((Position)(at)).GetOffset(((Probe.R\u01C01\u01C0Any)(object)__e1).\u01C0Prop_Count)]")]
    public void AFromEndIndexSubtractsFromTheForwardedCountAndReadsItsReceiverOnce(string form, string expected)
    {
        var position = HandBuiltModel.Struct("Position");
        Expression written = form switch
        {
            "literal" => FromEnd(HandBuiltModel.Literal(slots.Int, 1), position),
            "local" => FromEnd(HandBuiltRefinements.Local(slots.Int, "n"), position),
            _ => HandBuiltRefinements.Local(position, "at"),
        };
        var (indexer, count) = Counted(ring);
        var receiver = HandBuiltRefinements.Local(slots.Closed(ring, UnknownType.Instance), "r");
        using var routes = Routed([], []);
        using var bases = SlotBases.Enter([ring], [], forwarded: Forwarding(ring, indexer, count));

        Assert.Equal(expected, PropertyPatternEmissionTests.Emit(Index(receiver, written, indexer, count, [])));
    }

    [Fact]
    public void AFromEndIndexThroughAConstraintCapturesAnElementsLocationSoItsSetterWritesTheElement()
    {
        var closing = slots.Closed(sized, UnknownType.Instance);
        var parameter = new TypeParameter("T", 0, new Scope(null), null);
        parameter.ConstraintsList.Add(new TypeConstraint(closing));
        var rows = HandBuiltRefinements.Local(slots.Closed(slots.Array, parameter, slots.Literal(2)), "rows");
        var element = new IndexExpression(HandBuiltModel.Node(), rows, HandBuiltModel.Literal(slots.Int, 0), parameter);
        var (indexer, count) = Counted(sized);
        var index = Index(element, FromEnd(HandBuiltModel.Literal(slots.Int, 1), HandBuiltModel.Struct("Position")), indexer, count, [closing]);
        var forwarded = new Dictionary<MemberType, IReadOnlyList<Forwarded>>(ReferenceEqualityComparer.Instance)
        {
            [sized] = [new Forwarded(indexer, [], ThroughConstraint: true), new Forwarded(count, [], ThroughConstraint: true)],
        };
        using var routes = Routed([], []);
        using var bases = SlotBases.Enter([sized], [], forwarded: forwarded);

        Assert.Equal(
            "MistIndexLocation<T>.Reference(new MistIndexLocation<T>(ref rows[0]) is var __e1 ? __e1 : default)"
            + "[default(Probe.ISized\u01C01\u01C0Any.\u01C0Slot_0), MistIndexLocation<T>.Reference(__e1)[default(Probe.ISized\u01C01\u01C0Any.\u01C0Slot_1)] - 1]",
            PropertyPatternEmissionTests.Emit(index));
    }

    private (Indexer Indexer, Property Count) Counted(MemberType owner)
    {
        var modifiers = new MemberModifiers { Accessibility = Accessibility.Public };
        return (new Indexer(slots.Int, [new Parameter("i", slots.Int)], modifiers) { DeclaringType = owner, Getter = new PropertyAccessor(), Setter = new PropertyAccessor() },
            new Property("Count", slots.Int, modifiers) { DeclaringType = owner, Getter = new PropertyAccessor() });
    }

    private static UnaryExpression FromEnd(Expression distance, IMistType position)
    {
        return new UnaryExpression(HandBuiltModel.Node(), UnaryOperatorKind.FromEnd, distance, position);
    }

    private IndexExpression Index(Expression receiver, Expression written, Indexer indexer, Property count, IReadOnlyList<ConstructedType> path)
    {
        return new IndexExpression(HandBuiltModel.Node(), receiver, written, slots.Int)
        {
            Indexer = indexer,
            ReceiverPath = path,
            FromEnd = new CountedIndexer(indexer, slots.Int, count) { CountPath = path },
        };
    }
}