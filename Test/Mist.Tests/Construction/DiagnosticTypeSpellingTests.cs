using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Construction;

[Trait("Tier", "1")]
public sealed class DiagnosticTypeSpellingTests
{
    private readonly StructType integer = new("Int32", "Standard", null, null, null);

    private ConstructedType NestedBag()
    {
        var bag = new ClassType("Bag<>", "Probe", null, null, null);
        bag.TypeParametersList.Add(new TypeParameter("Ts", 0, bag.Scope, bag) { PackKind = TypePackKind.Unbracketed });
        var domain = new ClassType("Array<,>", "Standard", null, null, null);
        var inner = new ConstructedType(bag, [new LiftedType(domain, new TypePackValue([integer]))]);
        return new ConstructedType(bag, [new LiftedType(domain, new TypePackValue([inner]))]);
    }

    [Fact]
    public void SignatureMessagesKeepNestedPackArgumentsDistinct()
    {
        var outer = NestedBag();
        var domain = new ClassType("Array<,>", "Standard", null, null, null);
        var deeper = new ConstructedType(outer.Definition, [new LiftedType(domain, new TypePackValue([outer]))]);
        Constructor[] candidates = [new("Q", outer, [new Parameter("x", outer)], default), new("Q", outer, [new Parameter("y", deeper)], default)];

        Assert.Equal("(Bag<Bag<int>>), (Bag<Bag<Bag<int>>>)", OverloadFailure.DescribeSignatures(candidates));
        Assert.Empty(OverloadFailure.PrintAlike(candidates));
        _ = Assert.Single(OverloadFailure.PrintAlike(candidates, forResolution: true));
    }

    [Fact]
    public void MessageSpellingLeavesTheStructuralSpellingAlone()
    {
        var spelled = NestedBag();

        Assert.Equal("Bag<Bag<int>>", TypeDisplay.Mist(spelled));
        Assert.Equal("[Bag<int>]", TypeDisplay.Mist(Assert.Single(spelled.TypeArguments)));
        Assert.Equal(["Bag<Bag<int>>"], TypeDisplay.Distinguished([spelled]));
        Assert.Equal("Bag<[Bag>", TypeDisplay.Structural(spelled));
    }

    [Fact]
    public void QualifiedSignaturesQualifyPackElements()
    {
        Assert.Equal("Probe.Bag<Probe.Bag<int>>", TypeDisplay.QualifiedMist(NestedBag(), null));
    }

    [Fact]
    public void MalformedParamsNamesTheWrittenPack()
    {
        var parameter = new Parameter("x", NestedBag()) { IsFlattened = true };

        Assert.Equal("its type 'Bag<Bag<int>>' cannot collect a flat argument list", ParamsModifiers.WhyMalformed(parameter));
    }

    [Fact]
    public void OperatorSignaturesSpellTheOwnerAndParameters()
    {
        var outer = NestedBag();
        var plus = new Operator(OperatorKind.Plus, outer, [new Parameter("x", outer), new Parameter("y", integer)], default);
        var candidate = new ClosedOperator(plus, outer, TypeSubstitution.Empty, [outer, integer], outer);

        Assert.Equal("Bag<Bag<int>>.operator +(Bag<Bag<int>>, int)", OperatorSelection.Describe(candidate));
    }

    [Theory]
    [InlineData(false, "Bag<Bag<int>>")]
    [InlineData(true, "Bag<[Bag<[int]>]>")]
    public void NestedPacksUseTheirDeclaredBrackets(bool bracketed, string expected)
    {
        var bag = new ClassType("Bag<>", "Probe", null, null, null);
        bag.TypeParametersList.Add(new TypeParameter("Ts", 0, bag.Scope, bag)
        {
            PackKind = bracketed ? TypePackKind.Bracketed : TypePackKind.Unbracketed,
        });
        var domain = new ClassType("Array<,>", "Standard", null, null, null);
        var inner = new ConstructedType(bag, [new LiftedType(domain, new TypePackValue([integer]))]);
        var outer = new ConstructedType(bag, [new LiftedType(domain, new TypePackValue([inner]))]);

        Assert.Equal(expected, DiagnosticSnapshot.Type(outer).Spelling);
    }

    [Theory]
    [InlineData("Standard", false, "Span<int>")]
    [InlineData("Standard", true, "Span<int, 3>")]
    [InlineData("Probe", false, "Span<int, unknown>")]
    public void OnlyAnErasedStandardSpanLengthIsOmitted(string space, bool sized, string expected)
    {
        var span = new StructType("Span<,>", space, null, null, null);
        span.TypeParametersList.Add(new TypeParameter("T", 0, span.Scope, span));
        span.TypeParametersList.Add(new TypeParameter("Length", 1, span.Scope, span) { IsDependent = true, Domain = integer });
        var closed = new ConstructedType(span, [integer, sized ? new LiftedType(integer, 3L) : UnknownType.Instance]);

        Assert.Equal(expected, DiagnosticSnapshot.Type(closed).Spelling);
    }
}