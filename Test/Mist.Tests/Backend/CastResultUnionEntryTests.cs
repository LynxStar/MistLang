using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Backend.SizedSequenceTypes;

namespace Mist.Tests.Backend;

public sealed class CastResultUnionEntryTests
{
    [Theory]
    [Trait("Tier", "1")]
    [InlineData(3, "Union_Int32Array3_Int32Array5.FromInt32Array3(Converted())")]
    [InlineData(5, "Union_Int32Array3_Int32Array5.FromInt32Array5(Converted())")]
    public void AConvertedArrayEntersThroughTheFactoryOfItsResultLength(int length, string expected)
    {
        var three = ArrayOf(IntegerType, 3);
        var five = ArrayOf(IntegerType, 5);
        var result = length == 3 ? three : five;
        var conversion = ConversionTo(result, new UnionType([three, five]));

        Assert.Equal(expected, CastLowering.Widen(conversion, "Converted()"));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AConvertedDistinctConstituentEntersThroughTheCarrierConversion()
    {
        var conversion = ConversionTo(IntegerType, new UnionType([IntegerType, StringType]));

        Assert.Equal("((Union_Int32_String)(Converted()))", CastLowering.Widen(conversion, "Converted()"));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AConvertedValueCallsTheFactoryOnce()
    {
        var three = ArrayOf(IntegerType, 3);
        var union = new UnionType([three, ArrayOf(IntegerType, 5)]);
        var conversion = ConversionTo(three, union);
        var wider = new UnionType([.. union.Constituents, VoidType]);

        foreach(var slot in new[] { union, wider })
        {
            var writer = new CSharpWriter();
            BodyEmitter.EmitEntering(conversion, slot, writer, new DiagnosticBag());

            Assert.Equal("Union_Int32Array3_Int32Array5.FromInt32Array3(((int[])(value)))", writer.ToString());
        }
    }

    private static ImplicitConversionExpression ConversionTo(IMistType result, UnionType target)
    {
        var source = HandBuiltModel.Class("Source");
        var called = new CastOperator(result, new Parameter("value", source), isImplicit: true,
            new MemberModifiers { IsStatic = true, Accessibility = Accessibility.Public })
        { DeclaringType = source };
        source.CastOperatorsList.Add(called);
        var operand = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("value", source));
        return new ImplicitConversionExpression(operand.Node, operand, target, [new ConversionFunction(called, source, result)]);
    }
}