using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

public sealed class UnknownCovariantWideningTests
{
    [Fact]
    [Trait("Tier", "1")]
    public void AClassGenericWidensToItsUnknownArgumentForm()
    {
        var f = new Fixture();

        Assert.True(ConversionRelation.IsWithin(f.Close(f.List, f.Integer), f.Close(f.List, UnknownType.Instance)));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void TheWideningIsKeyedOnUnknownAndNotOnOtherSupertypes()
    {
        var f = new Fixture();
        var wide = f.Built.Type("Int64");

        Assert.True(ConversionRelation.IsWithin(f.Integer, wide));
        Assert.False(ConversionRelation.IsWithin(f.Close(f.List, f.Integer), f.Close(f.List, wide)));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void TheWideningRunsOneWayOnly()
    {
        var f = new Fixture();

        Assert.False(ConversionRelation.IsWithin(f.Close(f.List, UnknownType.Instance), f.Close(f.List, f.Integer)));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AStructGenericDoesNotWiden()
    {
        var f = new Fixture();
        var box = new StructType("MyBox<>", "Probe", new Scope(null), null, null);
        _ = DeclarationFragments.Parameter(box, box.Scope, "T");

        Assert.False(ConversionRelation.IsWithin(f.Close(box, f.Integer), f.Close(box, UnknownType.Instance)));
    }

    /// <summary>
    /// The widened receiver binds <c>T</c> to <c>unknown</c>, so the read yields the top type and not the
    /// erased original.
    /// </summary>
    [Fact]
    [Trait("Tier", "2")]
    public void AMemberReadThroughAWidenedReceiverYieldsUnknown()
    {
        var f = new Fixture();
        _ = BindingFragments.Member(f.List, "GetAt", f.List.TypeParametersList[0], f.Integer);
        var types = new TypeResolutionFragments();
        _ = types.Binding.Local("widened", f.Close(f.List, UnknownType.Instance));

        var call = Assert.IsType<InvocationExpression>(types.Declare("var read = widened.GetAt(0);").Initializer);

        _ = Assert.IsType<UnknownType>(call.Type);
    }

    private sealed class Fixture
    {
        public HandBuiltModel Built { get; } = new();

        public ClassType List { get; }

        public IMistType Integer => Built.Type("Int32");

        public Fixture()
        {
            List = HandBuiltModel.Class("MyList<>");
            _ = DeclarationFragments.Parameter(List, List.Scope, "T");
        }

        public IMistType Close(IMistType definition, IMistType argument)
        {
            return Built.Interner.GetOrCreateConstructedType(definition, [argument]);
        }
    }
}