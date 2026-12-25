using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.GenericDefaultShapes;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class StampBindingFamilyTests
{
    private readonly GenericDefaultShapes shapes = new();

    private readonly ProgramModelClass model = new();

    // Bytes allocated by this thread stand for the work, because elapsed time also reads the machine's load.
    [Fact]
    public void AFamilyThatSwapsAndGrowsItsParameters_IsClosedToItsLimitWithoutClosingWhatIsKnownAgain()
    {
        var box = shapes.Type("Box");
        _ = Stampable(box, "T");
        var pair = shapes.Type("Pair");
        var (first, second) = (Stampable(pair, "K"), Stampable(pair, "V"));
        Close(pair, shapes.Integer, shapes.String);
        Close(pair, second, first);
        var grown = Construct(box, first);

        foreach(var other in new IMistType[] { second, first, grown, shapes.Integer, shapes.String, Construct(box, second), Construct(box, shapes.Integer), Construct(box, shapes.String) })
        {
            Close(pair, grown, other);
        }

        var before = GC.GetAllocatedBytesForCurrentThread();

        var closings = StampInstantiations.Close(model, [first]);

        Assert.Equal(256, closings.Count);
        Assert.InRange((GC.GetAllocatedBytesForCurrentThread() - before) / (1024 * 1024), 0, 1024);
    }

    [Fact]
    public void ANestedStructWrittenWithoutItsEnclosingArguments_IsClosedWithEachOfThem()
    {
        var buffer = shapes.Type("Buffer");
        var held = Stampable(buffer, "T");
        var nested = new StructType("Slot", "Probe", new Scope(buffer.Scope), buffer, buffer.DeclarationNode) { Modifiers = buffer.Modifiers };
        _ = Slot(nested, "K", held);
        _ = Slot(nested, "J", shapes.Integer, HandBuiltModel.Literal(shapes.Integer, 4L));
        var fill = shapes.Type("Fill");
        var element = Stampable(fill, "X");
        Close(buffer, shapes.Integer);
        Close(fill, nested);

        var closing = Assert.Single(StampInstantiations.Close(model, [element]), type => TypeParameterReach.Spelled(type).Count == 0);

        var closed = Assert.IsType<ConstructedType>(closing);
        Assert.Equal([shapes.Integer], Assert.IsType<ConstructedType>(closed.Enclosing).TypeArguments);
    }

    [Fact]
    public void ATupleOfAPack_IsClosedWithEveryPackItsDeclarationIsGiven()
    {
        var pack = Stampable(shapes.Type("Go"), "Ts");
        pack.PackKind = TypePackKind.Unbracketed;
        var domain = shapes.Type("Type");
        Close((ConcreteType)pack.DeclaringType!, new LiftedType(domain, new TypePackValue([shapes.Integer, shapes.String])));
        Close((ConcreteType)pack.DeclaringType!, new LiftedType(domain, new TypePackValue([shapes.String])));

        var closings = StampInstantiations.Close(model, [new TupleType([new SpreadType(pack)])]);

        Assert.Equal<IReadOnlyList<IMistType>>([[shapes.Integer, shapes.String], [shapes.String]],
            closings.Select(closing => Assert.IsType<TupleType>(closing).ElementTypes).OrderByDescending(elements => elements.Count));
    }

    private static TypeParameter Stampable(ConcreteType owner, string name)
    {
        var parameter = Parameter(owner, name);
        parameter.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Stampable));
        return parameter;
    }

    private void Close(ConcreteType definition, params IMistType[] arguments)
    {
        _ = model.TypeInterner.GetOrCreateConstructedType(definition, arguments);
    }
}