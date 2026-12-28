using Mist.Backends.CSharpTranspiler.AmbientProvider.Conversions;
using Mist.ProgramModel.Contracts;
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
    public void MistProvesFoldedConstantsWithinRange()
    {
        var integer = built.Type("Int32");
        var small = built.Type("Byte");
        var two = HandBuiltModel.Literal(integer, 2);
        var sum = new BinaryExpression(HandBuiltModel.Node(), two, BinaryOperatorKind.Add, two, integer);

        Assert.Equal(ConversionEvidence.Proven(ConversionReason.Assignable), new EmittedArgument(two, built.Interner).To(small));
        Assert.Equal(ConversionEvidence.Proven(ConversionReason.MethodOverloadingRequirement3_7), new EmittedArgument(sum, built.Interner).To(small));
        Assert.False(new EmittedArgument(HandBuiltRefinements.Local(integer), built.Interner).To(small).IsProven);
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
        Assert.False(StandardConversion.Exists(from, to, built.Interner));
    }

    [Fact]
    public void AProjectedNumericOrderDoesNotProveAnArgumentConversion()
    {
        var pointer = new StructType("IntPtr", "System", new Scope(null), null, null) { Assembly = MistAssembly.Ambient };
        var value = new EmittedArgument(HandBuiltRefinements.Local(pointer), built.Interner);
        var wide = built.Type("Int64");

        Assert.False(value.To(wide).IsProven);
        Assert.False(value.StandardTo(wide, _ => false).IsProven);
    }

    [Fact]
    public void AForeignConversionIsNotProof()
    {
        var argument = new EmittedArgument(HandBuiltRefinements.Local(Foreign("Source")), built.Interner);

        Assert.Equal(ConversionEvidence.Possible(ConversionReason.ForeignType), argument.To(Foreign("Target")));
    }

    [Fact]
    public void UnknownTypeWideningHasItsOwnProofAndCannotBeReversed()
    {
        var box = HandBuiltModel.Class("Box<>");
        _ = DeclarationFragments.Parameter(box, box.Scope, "T");
        var closed = new ConstructedType(box, [built.Type("Int32")]);
        var widened = new ConstructedType(box, [UnknownType.Instance]);

        Assert.Equal(ConversionEvidence.Proven(ConversionReason.UnknownTypeRequirement8),
            new EmittedArgument(HandBuiltRefinements.Local(closed), built.Interner).To(widened));
        Assert.False(new EmittedArgument(HandBuiltRefinements.Local(widened), built.Interner).To(closed).IsProven);
    }

    private static ClassType Foreign(string name)
    {
        return new ClassType(name, "Library", new Scope(null), null, null) { Assembly = MistAssembly.Ambient };
    }
}