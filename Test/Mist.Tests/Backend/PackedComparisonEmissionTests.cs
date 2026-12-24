using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class PackedComparisonEmissionTests
{
    private readonly PackedFragments f = new();
    private readonly StructType flags = PackedFragments.Holder("Flags");

    public PackedComparisonEmissionTests()
    {
        _ = PackedFragments.Add(f.Group(flags, "Byte"), "A", f.Bool);
    }

    [Fact]
    public void WithNoOperatorSelectedTheTwoNumbersAreCompared()
    {
        AssertEmits("(a).ǀPackedNumber() == (b).ǀPackedNumber()", Comparison(BinaryOperatorKind.Equal, null));
        AssertEmits("(a).ǀPackedNumber() != (b).ǀPackedNumber()", Comparison(BinaryOperatorKind.NotEqual, null));
    }

    [Fact]
    public void ASelectedOperatorIsTheOneWritten()
    {
        var wider = new Operator(OperatorKind.EqualEqual, f.Int, [new Parameter("left", flags), new Parameter("right", f.Of("Object"))], new MemberModifiers { IsStatic = true }) { DeclaringType = flags };
        flags.OperatorsList.Add(wider);

        AssertEmits("a == b", Comparison(BinaryOperatorKind.Equal, wider));
    }

    [Fact]
    public void AComparisonInsideALargerConditionKeepsItsPlace()
    {
        var both = new BinaryExpression(HandBuiltModel.Node(), Comparison(BinaryOperatorKind.NotEqual, null), BinaryOperatorKind.Equal, f.H.Literal(false), f.Bool);

        AssertEmits("!((a).ǀPackedNumber() != (b).ǀPackedNumber() == false)", f.H.Not(both));
    }

    private BinaryExpression Comparison(BinaryOperatorKind kind, Operator? selected)
    {
        return new BinaryExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(flags, "a"), kind, HandBuiltRefinements.Local(flags, "b"), selected?.ReturnType ?? f.Bool)
        {
            Operator = selected,
            ParameterTypes = selected?.ParametersList.ConvertAll(parameter => parameter.Type),
        };
    }

    private static void AssertEmits(string expected, Expression expression)
    {
        var diagnostics = new DiagnosticBag();

        Assert.Equal(expected, BodyEmitter.Render(expression, diagnostics));
        Assert.Empty(diagnostics.ToImmutableArray());
    }
}