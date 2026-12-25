using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class PackedEqualityTests
{
    [Fact]
    public void ClosedGenericEqualityUsesTheDeclaredOperator()
    {
        var owner = HandBuiltModel.Struct("Holder<>");
        var parameter = DeclarationFragments.Parameter(owner, owner.Scope, "T");
        var open = new ConstructedType(owner, [parameter]);
        var closed = new ConstructedType(owner, [new HandBuiltModel().Type("Int32")]);
        owner.OperatorsList.Add(new Operator(OperatorKind.EqualEqual, new HandBuiltModel().Type("Boolean"),
            [new Parameter("left", open), new Parameter("right", open)], default)
        { DeclaringType = owner });

        Assert.Contains("==", PackedEquality.Expression(closed), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ApplicableWiderAndOptionalOperandsUseTheDeclaredOperator(bool optional)
    {
        var built = new HandBuiltModel();
        var owner = HandBuiltModel.Struct("Holder");
        var operand = optional ? built.Interner.GetOrCreateUnionType([owner, built.Type("Void")])
            : new ClassType("Object", "System", null, null, null);
        owner.OperatorsList.Add(new Operator(OperatorKind.EqualEqual, built.Type("Boolean"),
            [new Parameter("left", optional ? operand : owner), new Parameter("right", operand)], default)
        { DeclaringType = owner });

        Assert.Contains("==", PackedEquality.Expression(owner), StringComparison.Ordinal);
    }

    [Fact]
    public void ANonBooleanEqualityIsAnErrorOnlyWhenTheCodecComparisonRuns()
    {
        var built = new HandBuiltModel();
        var owner = HandBuiltModel.Struct("Holder");
        owner.OperatorsList.Add(new Operator(OperatorKind.EqualEqual, built.Type("Int32"),
            [new Parameter("left", owner), new Parameter("right", owner)], default)
        { DeclaringType = owner });

        var expression = PackedEquality.Expression(owner);

        Assert.StartsWith("throw new ", expression, StringComparison.Ordinal);
        Assert.Contains("InvalidCastException", expression, StringComparison.Ordinal);
    }
}