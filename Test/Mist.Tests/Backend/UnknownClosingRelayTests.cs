using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class UnknownClosingRelayTests
{
    private readonly QualifiedFixture shape = new(withDefault: true);

    [Fact]
    public void AnUnknownClosingIsCalledThroughARelayAndEveryOtherClosingThroughItsCast()
    {
        var (type, element) = TwoClosings();
        var ofElement = new ConstructedType(shape.Contract, [element]);
        var ofUnknown = new ConstructedType(shape.Contract, [UnknownType.Instance]);
        var view = new ConstructedType(type, [UnknownType.Instance]);
        var known = new ConstructedType(type, [shape.Text]);

        var relay = Assert.Single(UnknownClosingRelays.Of(type));

        Assert.Same(shape.Slot, relay.Method);
        Assert.Equal(ofElement.FullyQualifiedName, relay.Closing.FullyQualifiedName);
        Assert.Null(QualifiedCall.ThroughSelectedDefault(view, shape.Slot, ofUnknown));
        Assert.Equal(relay.Name, QualifiedCall.Name(view, shape.Slot, ofUnknown));
        Assert.Same(shape.OfInt, QualifiedCall.ThroughSelectedDefault(view, shape.Slot, shape.OfInt));
        Assert.Null(QualifiedCall.Name(view, shape.Slot, shape.OfInt));
        Assert.Same(shape.OfText, QualifiedCall.ThroughSelectedDefault(known, shape.Slot, shape.OfText));
    }

    [Fact]
    public void TheRelayCastsToTheClosingInTheClasssOwnParameters()
    {
        var (type, element) = TwoClosings();
        var writer = new CSharpWriter();
        var emitted = false;

        UnknownClosingRelays.Emit(type, writer, new DiagnosticBag(), ref emitted);

        var closing = TypeNameEmitter.Emit(new ConstructedType(shape.Contract, [element]));
        var name = Assert.Single(UnknownClosingRelays.Of(type)).Name;
        Assert.True(emitted);
        Assert.Equal($"public U {name}(U value) => (({closing})this).Pick(value);", writer.ToString().Trim());
    }

    [Fact]
    public void AClassWhoseClosingsNameNoneOfItsParametersNeedsNoRelay()
    {
        shape.Slot.ParametersList.Add(new Parameter("value", shape.Slot.ReturnType));

        Assert.Empty(UnknownClosingRelays.Of(shape.Concrete));
    }

    private (ClassType Type, TypeParameter Element) TwoClosings()
    {
        shape.Slot.ParametersList.Add(new Parameter("value", shape.Slot.ReturnType));
        var type = shape.Fragment.Class("Two");
        var element = DeclarationFragments.Parameter(type, type.Scope, "U");
        type.BaseAbstractTypes.AddRange([new ConstructedType(shape.Contract, [element]), shape.OfInt]);
        return (type, element);
    }
}