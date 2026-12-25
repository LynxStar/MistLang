using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Backend.ValueRouteProbes;

namespace Mist.Tests.Backend;

/// <summary>
/// Which type parameters lend their witness to a struct nested in their generic (<see cref="EnclosingWitnesses"/>).
/// </summary>
[Trait("Tier", "1")]
public sealed class EnclosingWitnessDecisionTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly TypeParameter capacity;
    private readonly ConstructedType routed;
    private readonly ClassType buffer = HandBuiltModel.Class("Buffer<>");
    private readonly TypeParameter t;
    private readonly StructType cell;
    private readonly ClassType filler = HandBuiltModel.Class("Filler<>");
    private readonly TypeParameter x;

    public EnclosingWitnessDecisionTests()
    {
        var ring = (ClassType)HandBuiltSlots.Generic(HandBuiltModel.Class("Ring<>"), "Capacity", slots.Int);
        capacity = ring.TypeParametersList[0];
        routed = slots.Closed(ring, slots.Literal(5));
        t = Parameter(buffer, "T");
        x = Parameter(filler, "X");
        cell = new StructType("Cell", "Probe", new Scope(buffer.Scope), buffer, null);
        buffer.NestedTypes.Add(cell);
    }

    [Theory]
    [InlineData("stored", true)]
    [InlineData("stored in a tuple", true)]
    [InlineData("held in a static", true)]
    [InlineData("tested", false)]
    [InlineData("stack allocated", false)]
    [InlineData("passed to CLR code", false)]
    [InlineData("converted to", false)]
    [InlineData("holding no parameter", false)]
    [InlineData("no slot routed by value", false)]
    public void AParameterLendsItsWitnessToANestedStructOnlyWhereStorageOfItCanKeepOne(string shape, bool lends)
    {
        _ = GenericDefaultShapes.Slot(cell, "K", shape == "holding no parameter" ? slots.Int : t);
        using var routes = SlotRoutes.Enter(shape == "no slot routed by value" ? [] : [capacity]);
        var storage = new ArrayCreationExpression(HandBuiltModel.Node(), x, HandBuiltModel.Literal(slots.Int, 2L), x);
        filler.FieldsList.Add(new Field("Last", x, default, new MemberModifiers { IsStatic = true }) { DeclaringType = filler });
        var sensitivity = shape == "held in a static" ? SlotSensitivity.Discover([], [filler], []) : SlotSensitivity.Discover([shape == "tested" ? TestOf(x) : storage], [], []);
        List<(IHasTypeParameters, IReadOnlyList<IMistType>)> closings = [(filler, [shape == "stored in a tuple" ? new TupleType([cell, slots.Int]) : cell]), (buffer, [routed])];

        if(shape == "passed to CLR code")
        {
            var list = new ClassType("List<>", "System", new Scope(null), null, null) { Assembly = MistAssembly.Ambient };
            _ = Parameter(list, "T");
            closings.Add((list, [cell]));
        }

        if(shape == "converted to")
        {
            cell.CastOperatorsList.Add(new CastOperator(cell, new Parameter("i", slots.Int), isImplicit: true, new MemberModifiers { IsStatic = true }) { DeclaringType = cell });
        }

        var lent = EnclosingWitnesses.Lent(sensitivity, closings, [], shape == "stack allocated" ? [cell] : []);

        Assert.Equal(lends ? [t] : [], lent);
        Assert.Equal(lends ? [t, x] : [], ClosingWitnesses.Decide(sensitivity, closings, [], lent: lent).OrderBy(parameter => parameter == x));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AParameterThatStoresAStructOfALendingTypeIsWitnessedThoughTheStructMentionsNone(bool isStatic)
    {
        _ = GenericDefaultShapes.Slot(cell, "K", t);
        var plain = new StructType("Plain", "Probe", new Scope(buffer.Scope), buffer, null);
        buffer.NestedTypes.Add(plain);
        var other = HandBuiltModel.Class("Other<>");
        var y = Parameter(other, "Y");
        other.FieldsList.Add(new Field("Last", y, default, new MemberModifiers { IsStatic = isStatic }) { DeclaringType = other });
        using var routes = SlotRoutes.Enter([capacity]);
        var sensitivity = SlotSensitivity.Discover([new ArrayCreationExpression(HandBuiltModel.Node(), x, HandBuiltModel.Literal(slots.Int, 2L), x)], [other], []);
        List<(IHasTypeParameters, IReadOnlyList<IMistType>)> closings = [(filler, [cell]), (other, [plain]), (buffer, [routed])];
        var lent = EnclosingWitnesses.Lent(sensitivity, closings, [], []);

        Assert.Equal(isStatic, ClosingWitnesses.Decide(sensitivity, closings, [], lent: lent).Contains(y));
    }

    private IsPatternExpression TestOf(TypeParameter parameter)
    {
        return Is(slots, HandBuiltRefinements.Local(UnknownType.Instance, "x"), Tested(parameter, null));
    }

    private static TypeParameter Parameter(MemberType owner, string name)
    {
        var parameter = new TypeParameter(name, 0, owner.Scope, owner);
        owner.TypeParametersList.Add(parameter);
        return parameter;
    }
}