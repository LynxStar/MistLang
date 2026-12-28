using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

using static Mist.Tests.Helpers.HandBuiltRefinements;

namespace Mist.Tests.ProgramAnalysis;

public sealed class StampabilityAdmissionTests
{
    [Theory]
    [Trait("Tier", "1")]
    [InlineData("Int32")]
    [InlineData("Boolean")]
    [InlineData("Char")]
    [InlineData("Index")]
    [InlineData("Point")]
    [InlineData("Nested")]
    public void AStampableElementHasNoReasonForRefusal(string shape)
    {
        static StructType primitive(string name)
        {
            return new(name, "Standard", null, null, null) { Modifiers = new MemberModifiers { IsIntrinsic = true } };
        }

        var integer = primitive("Int32");
        var boolean = primitive("Boolean");
        var point = HandBuiltModel.Struct("Point");
        point.FieldsList.Add(new Field("x", integer, default, new MemberModifiers()));
        point.FieldsList.Add(new Field("y", integer, default, new MemberModifiers()));
        var nested = HandBuiltModel.Struct("Nested");
        nested.FieldsList.Add(new Field("point", point, default, new MemberModifiers()));
        nested.FieldsList.Add(new Field("flag", boolean, default, new MemberModifiers()));
        IMistType element = shape switch
        {
            "Int32" => integer,
            "Boolean" => boolean,
            "Point" => point,
            "Nested" => nested,
            _ => primitive(shape),
        };

        Assert.Null(Stampability.WhyNotStampable(element));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void PopulatedArraysAndUnresolvedElementTypesOweNoStampabilityProof()
    {
        var h = new HandBuiltRefinements();
        var dog = HandBuiltModel.Class("Dog");
        var value = new NewExpression(HandBuiltModel.Node(), dog, [], null, [], []);
        var literal = new ArrayLiteralExpression(HandBuiltModel.Node(), dog, [value], DogArray(h, dog, 1L));
        var factoryType = h.Built.Interner.GetOrCreateFunctionType([h.Int], dog);
        var factory = new LambdaExpression(HandBuiltModel.Node(), [Local(h.Int, "index").Local], value, null, false, factoryType);
        var initialized = new NewExpression(HandBuiltModel.Node(), DogArray(h, dog, 2L), [factory], null, [], [factoryType]);
        var missing = new ArrayCreationExpression(HandBuiltModel.Node(), ErrorType.Instance, h.Literal(3L), ErrorType.Instance);
        Assert.Empty(h.Built.Analyze(new StampabilityAnalyzer(), HandBuiltModel.Block(Evaluate(literal), Evaluate(initialized), Evaluate(missing))));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void OneAllocationGetsOneFindingEvenWhenItsValueIsReadAgain()
    {
        var h = new HandBuiltRefinements();
        var dog = HandBuiltModel.Class("Dog");
        var local = Local(DogArray(h, dog, 3L));
        var allocation = new ArrayCreationExpression(HandBuiltModel.Node(), dog, h.Literal(3L), local.Type);
        var body = HandBuiltModel.Block(Give(local, allocation), Need(local, local.Type));

        Assert.Equal("MIST0225", Assert.Single(h.Built.Analyze(new StampabilityAnalyzer(), body)).Number.Value);
    }
    private static ConstructedType DogArray(HandBuiltRefinements h, IMistType dog, long length)
    {
        var array = (ConstructedType)h.Sequence(length: length);
        return h.Built.Interner.GetOrCreateConstructedType(array.Definition, [dog, array.TypeArguments[1]]);
    }
}