using Mist.Backends.CSharpTranspiler.AmbientProvider.Conversions;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class EmittedArgumentTests
{
    private readonly HandBuiltModel built = new();

    [Fact]
    public void OnlyTheFoldedExpressionNeedsTheEmittedConstantRule()
    {
        var integer = built.Type("Int32");
        var small = built.Type("Byte");
        var two = HandBuiltModel.Literal(integer, 2);
        var sum = new BinaryExpression(HandBuiltModel.Node(), two, BinaryOperatorKind.Add, two, integer);

        Assert.Equal(ConversionEvidence.Proven(ConversionReason.Assignable), new EmittedArgument(two, built.Interner).To(small));
        Assert.Equal(ConversionEvidence.Possible(ConversionReason.Constant), new EmittedArgument(sum, built.Interner).To(small));
        Assert.False(new EmittedArgument(HandBuiltRefinements.Local(integer), built.Interner).To(small).CanPass);
    }

    [Fact]
    public void TheHeldValueMustFitEvenWhenTheExpressionCanFold()
    {
        var integer = built.Type("Int32");
        var term = HandBuiltModel.Literal(integer, 200);
        var sum = new BinaryExpression(HandBuiltModel.Node(), term, BinaryOperatorKind.Add, term, integer);
        var argument = new EmittedArgument(sum, built.Interner);

        Assert.Equal(ConversionEvidence.Impossible(ConversionReason.OutOfRange), argument.ToPresentValue(built.Type("Byte")));
    }

    [Fact]
    public void AnUnknownInterfaceConversionRemainsPossibleInsideAStandardTupleConversion()
    {
        var source = Foreign("Source");
        var contract = new AbstractType("Contract", "Library", new Scope(null), null, null) { Assembly = MistAssembly.Ambient };
        var integer = built.Type("Int32");
        var from = new TupleType([source, integer]);
        var to = new TupleType([contract, integer]);

        Assert.Equal(ConversionEvidence.Possible(ConversionReason.ForeignType), StandardConversion.Check(from, to, built.Interner));
    }

    [Fact]
    public void ForeignTargetsCanBothRemainInContentionWithoutAProvenWinner()
    {
        var left = Foreign("Left");
        var right = Foreign("Right");
        var argument = new EmittedArgument(HandBuiltRefinements.Local(Foreign("Source")), built.Interner);
        List<IReadOnlyList<IMistType>> signatures = [[left], [right]];

        Assert.Equal(ConversionEvidence.Possible(ConversionReason.ForeignType), argument.To(left));
        Assert.Null(ConstraintSignatureOrder.Best(signatures, [argument], built.Interner));
        Assert.All(signatures, signature => Assert.True(ConstraintSignatureOrder.MayBeBest(signature, signatures, [argument], built.Interner)));
    }

    [Fact]
    public void EmittedOrderingPrefersTheSignedTargetForAnEquallyFittingLiteral()
    {
        var argument = new EmittedArgument(HandBuiltModel.Literal(built.Type("Int32"), 2), built.Interner);
        List<IReadOnlyList<IMistType>> signatures = [[built.Type("Byte")], [built.Type("SByte")]];

        Assert.Same(signatures[1], ConstraintSignatureOrder.Best(signatures, [argument], built.Interner));
        Assert.False(ConstraintSignatureOrder.MayBeBest(signatures[0], signatures, [argument], built.Interner));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AProvenPreferenceAtOnePositionLeavesUncertaintyAtAnother(bool foreignFirst)
    {
        var source = new EmittedArgument(HandBuiltRefinements.Local(Foreign("Source")), built.Interner);
        var literal = new EmittedArgument(HandBuiltModel.Literal(built.Type("Int32"), 2), built.Interner);
        EmittedArgument[] arguments = foreignFirst ? [source, literal] : [literal, source];
        List<IReadOnlyList<IMistType>> signatures = [pair(Foreign("Left"), built.Type("SByte")), pair(Foreign("Right"), built.Type("Byte"))];

        Assert.Null(ConstraintSignatureOrder.Best(signatures, arguments, built.Interner));
        Assert.True(ConstraintSignatureOrder.MayBeBest(signatures[0], signatures, arguments, built.Interner));
        Assert.False(ConstraintSignatureOrder.MayBeBest(signatures[1], signatures, arguments, built.Interner));

        IMistType[] pair(IMistType foreign, IMistType number)
        {
            return foreignFirst ? [foreign, number] : [number, foreign];
        }
    }

    private static ClassType Foreign(string name)
    {
        return new ClassType(name, "Library", new Scope(null), null, null) { Assembly = MistAssembly.Ambient };
    }
}