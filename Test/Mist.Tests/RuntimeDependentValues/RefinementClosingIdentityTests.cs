using Mist.ProgramAnalysis.Facts;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.RuntimeDependentValues;

[Trait("Tier", "1")]
public sealed class RefinementClosingIdentityTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly FlowGraphs graphs = new();
    private readonly FactReading reading;
    private readonly TypeParameter bound;
    private readonly TypeParameter open;
    private readonly RefinedType below;
    private readonly ClassType box = HandBuiltModel.Class("Box<>");

    public RefinementClosingIdentityTests()
    {
        reading = new FactReading(graphs);
        bound = slots.Dependent("N");
        open = slots.Dependent("M");
        below = new RefinedType(slots.Int, HandBuiltModel.Node(), "Below<>") { ComparedParameters = [bound] };
        box.TypeParametersList.Add(new TypeParameter("T", 0, box.Scope, box));
    }

    private IMistType Below(IMistType closing)
    {
        return TypeSubstitution.ForParameters([bound], [closing]).Apply(below, slots.Refinements.Built.Interner);
    }

    private IMistType Holding(string shape, IMistType closing)
    {
        var interner = slots.Refinements.Built.Interner;
        var held = Below(closing);

        return shape switch
        {
            "class" => slots.Closed(box, held),
            "nested class" => slots.Closed(box, slots.Closed(box, held)),
            "tuple" => interner.GetOrCreateTupleType([held, slots.Int]),
            "union" => interner.GetOrCreateUnionType([held, slots.Refinements.String]),
            "function" => interner.GetOrCreateFunctionType([held], slots.Int),
            "lease" => slots.Closed(box, new QualifiedType(slots.Closed(box, held), OwnershipKind.Borrowed)),
            _ => throw new InvalidOperationException(shape),
        };
    }

    private UnprovenSlot? Judge(FactState state, IMistType source, IMistType target)
    {
        return SlotIdentity.Judge(state, HandBuiltRefinements.Local(source, "held"), target, reading);
    }

    [Theory]
    [InlineData("class")]
    [InlineData("nested class")]
    [InlineData("tuple")]
    [InlineData("union")]
    [InlineData("function")]
    [InlineData("lease")]
    public void TwoLiteralClosingsAreTwoTypes(string shape)
    {
        var three = Holding(shape, slots.Literal(3));
        var fifty = Holding(shape, slots.Literal(50));

        Assert.Equal(ConversionKind.None, ConversionClassifier.Classify(fifty, three));
        Assert.Equal(ConversionKind.Identity, ConversionClassifier.Classify(three, Holding(shape, slots.Literal(3))));
    }

    [Theory]
    [InlineData("class")]
    [InlineData("nested class")]
    [InlineData("tuple")]
    [InlineData("union")]
    [InlineData("function")]
    public void ASymbolicClosingFitsALiteralOneOnlyWhereTheFactsProveIt(string shape)
    {
        var source = Holding(shape, open);
        var target = Holding(shape, slots.Literal(3));
        var value = graphs.FactValues.Create(slots.Int, "M", HandBuiltModel.Node());
        var bindings = FactState.Empty with { Bindings = Bindings.Empty.Set(open, value) };
        var proven = bindings with { Bag = bindings.Bag.Add(new Fact(new Term(value).Subtract(new Term(3)), Relation.Equal)) };

        Assert.True(SlotIdentity.Owes(source, target));
        Assert.Equal(("M", "3"), (Judge(bindings, source, target)?.Left, Judge(bindings, source, target)?.Right));
        Assert.Null(Judge(proven, source, target));
        Assert.Null(Judge(bindings, source, Holding(shape, open)));
    }

    [Fact]
    public void TwoCapturesFitOnlyWhereTheyHoldOneValue()
    {
        var first = slots.Capture(new LocalVariable("n", slots.Int));
        var second = slots.Capture(new LocalVariable("n", slots.Int));
        var held = graphs.FactValues.Create(slots.Int, "n", HandBuiltModel.Node());
        var source = Holding("class", first.Value);
        var target = Holding("class", second.Value);
        var same = FactState.Empty with { Bindings = Bindings.Empty.Set(first, held).Set(second, held) };
        var nested = FactState.Empty with { Bindings = Bindings.Empty.Set(second, held) };
        var rewritten = FactState.Empty with { Bindings = same.Bindings.Set(second, graphs.FactValues.Create(slots.Int, "n", HandBuiltModel.Node())) };

        Assert.Null(Judge(same, source, target));
        Assert.NotNull(Judge(rewritten, source, target));
        Assert.Null(Judge(nested, source, target));
        Assert.NotNull(Judge(nested, source, Holding("class", slots.Literal(3))));
    }

    [Theory]
    [InlineData("class")]
    [InlineData("nested class")]
    [InlineData("tuple")]
    [InlineData("union")]
    [InlineData("function")]
    public void TwoParametersOfOneNameFitOnlyWhereTheyHoldOneValue(string shape)
    {
        var shadowing = slots.Dependent(open.Name);
        var source = Holding(shape, shadowing);
        var target = Holding(shape, open);
        var held = graphs.FactValues.Create(slots.Int, open.Name, HandBuiltModel.Node());
        var apart = FactState.Empty with { Bindings = Bindings.Empty.Set(open, held).Set(shadowing, graphs.FactValues.Create(slots.Int, open.Name, HandBuiltModel.Node())) };
        var one = FactState.Empty with { Bindings = Bindings.Empty.Set(open, held).Set(shadowing, held) };

        Assert.True(SlotIdentity.Owes(source, target));
        Assert.Equal(("earlier value of M", "M"), (Judge(apart, source, target)?.Left, Judge(apart, source, target)?.Right));
        Assert.Null(Judge(one, source, target));
    }

    [Theory]
    [InlineData("class")]
    [InlineData("nested class")]
    [InlineData("tuple")]
    [InlineData("union")]
    [InlineData("function")]
    public void AnOpenRefinementFitsAClosedOneOnlyWhereTheFactsProveIt(string shape)
    {
        var closed = Holding(shape, slots.Literal(3));
        var own = Holding(shape, bound);
        var value = graphs.FactValues.Create(slots.Int, bound.Name, HandBuiltModel.Node());
        var bindings = FactState.Empty with { Bindings = Bindings.Empty.Set(bound, value) };
        var proven = bindings with { Bag = bindings.Bag.Add(new Fact(new Term(value).Subtract(new Term(3)), Relation.Equal)) };

        Assert.NotNull(Judge(bindings, closed, own));
        Assert.NotNull(Judge(bindings, own, closed));
        Assert.Null(Judge(proven, closed, own));
        Assert.Null(Judge(proven, own, closed));
        Assert.False(SlotIdentity.Owes(own, Holding(shape, bound)));
    }

    [Fact]
    public void ARefinementStandingAlone_IsLeftToTheProver()
    {
        Assert.False(SlotIdentity.Owes(Below(open), Below(slots.Literal(3))));
    }

    [Fact]
    public void AClosedRefinementDisplaysItsArguments()
    {
        var alias = new TypeAlias("Below<>", "Probe", box.Scope, null, new Generated.TypeAliasDeclarationNode());
        var parameter = new TypeParameter("N", 0, alias.Scope, alias) { IsDependent = true };
        alias.TypeParametersList.Add(parameter);
        var declared = new RefinedType(slots.Int, HandBuiltModel.Node(), "Below<>") { ComparedParameters = [parameter] };

        var closed = TypeSubstitution.ForParameters([parameter], [slots.Literal(3)]).Apply(declared, interner: null);

        Assert.Equal("Box<Below<3>>", TypeDisplay.Mist(slots.Closed(box, closed)));
        Assert.Equal("Below", TypeDisplay.Mist(declared));
    }
}