using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class RegexCastParameterStepTests
{
    [Theory]
    [InlineData(false, "((Label)((Union_Int32_String)((pattern).ToString())))")]
    [InlineData(true, "((Label)((Union_Int32_Regex)(pattern)))")]
    public void ARegexEnteringTheCalledOperatorsUnionParameter_ReadsItsPatternOnlyWhenNeeded(bool containsRegex, string expected)
    {
        var regex = new ClassType("Regex", "Standard", new Scope(null), null, null);
        var text = new ClassType("String", "Standard", new Scope(null), null, null);
        var number = new StructType("Int32", "Standard", new Scope(null), null, null);
        var intrinsic = new CastOperator(text, new Parameter("r", regex), isImplicit: true,
            new MemberModifiers { Accessibility = Accessibility.Public, IsStatic = true, IsIntrinsic = true })
        { DeclaringType = regex };
        regex.CastOperatorsList.Add(intrinsic);

        var parameter = new UnionType([number, containsRegex ? regex : text]);
        var label = HandBuiltModel.Class("Label");
        var called = new CastOperator(label, new Parameter("value", parameter), isImplicit: true,
            new MemberModifiers { Accessibility = Accessibility.Public, IsStatic = true })
        { DeclaringType = label };
        label.CastOperatorsList.Add(called);

        var operand = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("pattern", regex));
        var conversion = new ImplicitConversionExpression(operand.Node, operand, label, [new ConversionFunction(called, parameter, label)]);

        Assert.Equal(expected, CastLowering.Implicit(conversion, "pattern"));
    }
}