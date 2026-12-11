using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class OptionalCastResultEntryTests
{
    [Fact]
    public void AnOptionalStringReadsTheConvertedRegexBeforeNullableConversion()
    {
        var actual = CastLowering.Widen(ConversionToOptional(readsPattern: true), "Converted()");

        Assert.Contains("(Converted()).ToString()", actual, StringComparison.Ordinal);
        Assert.DoesNotContain("Union_", actual, StringComparison.Ordinal);
    }

    [Fact]
    public void AnOptionalRegexKeepsTheConvertedRegexRatherThanReadingItsPattern()
    {
        var actual = CastLowering.Widen(ConversionToOptional(readsPattern: false), "Converted()");

        Assert.Contains("Converted()", actual, StringComparison.Ordinal);
        Assert.DoesNotContain(".ToString()", actual, StringComparison.Ordinal);
        Assert.DoesNotContain("Union_", actual, StringComparison.Ordinal);
    }

    private static ImplicitConversionExpression ConversionToOptional(bool readsPattern)
    {
        var regex = new ClassType("Regex", "Standard", new Scope(null), null, null);
        var text = new ClassType("String", "Standard", new Scope(null), null, null);
        var nothing = new ClassType("Void", "Standard", new Scope(null), null, null);
        _ = HandBuiltModel.Conversion(regex, regex, text, isIntrinsic: true);

        var source = HandBuiltModel.Class("Pattern");
        var called = HandBuiltModel.Conversion(source, source, regex);
        var operand = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("value", source));
        var target = new UnionType([readsPattern ? text : regex, nothing]);
        return new ImplicitConversionExpression(operand.Node, operand, target, [new ConversionFunction(called, source, regex)]);
    }
}