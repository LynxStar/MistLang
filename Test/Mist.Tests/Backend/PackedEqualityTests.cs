using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class PackedEqualityTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AutomaticPackedEqualityDoesNotSelectABaseOperator(bool packedBase)
    {
        var built = new HandBuiltModel();
        var ancestor = HandBuiltModel.Struct("Base");
        if(packedBase)
        {
            ancestor.PackedRegions.Add(new PackedRegion(HandBuiltModel.Node(), true, null, null));
        }

        ancestor.OperatorsList.Add(new Operator(OperatorKind.EqualEqual, built.Type("Boolean"),
            [new Parameter("left", ancestor), new Parameter("right", ancestor)], default)
        { DeclaringType = ancestor });
        var owner = HandBuiltModel.Struct("Derived");
        owner.BaseType = ancestor;
        owner.PackedRegions.Add(new PackedRegion(HandBuiltModel.Node(), true, null, null));

        Assert.Null(PackedEquality.Expression(owner));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnOrdinaryComponentUsesOnlyAnOperatorItDeclaresItself(bool declares)
    {
        var built = new HandBuiltModel();
        var ancestor = HandBuiltModel.Struct("Base");
        var owner = HandBuiltModel.Struct("Derived");
        owner.BaseType = ancestor;
        var wide = new ClassType("Object", "System", null, null, null);
        ancestor.OperatorsList.Add(new Operator(OperatorKind.EqualEqual, built.Type("Boolean"),
            [new Parameter("left", ancestor), new Parameter("right", ancestor)], default)
        { DeclaringType = ancestor });
        if(declares)
        {
            owner.OperatorsList.Add(new Operator(OperatorKind.EqualEqual, built.Type("Boolean"),
                [new Parameter("left", owner), new Parameter("right", wide)], default)
            { DeclaringType = owner });
        }

        var expression = PackedEquality.Expression(owner);

        Assert.Equal(declares, expression is not null);
        Assert.DoesNotContain("Base", expression ?? "", StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AutomaticPackedEqualityKeepsItsExactSignatureAheadOfWiderOperators(bool optional)
    {
        var built = new HandBuiltModel();
        var owner = HandBuiltModel.Struct("Packet");
        owner.PackedRegions.Add(new PackedRegion(HandBuiltModel.Node(), true, null, null));
        var operand = optional ? built.Interner.GetOrCreateUnionType([owner, built.Type("Void")])
            : new ClassType("Object", "System", null, null, null);
        owner.OperatorsList.Add(new Operator(OperatorKind.EqualEqual, built.Type("Boolean"),
            [new Parameter("left", optional ? operand : owner), new Parameter("right", operand)], default)
        { DeclaringType = owner });

        Assert.Null(PackedEquality.Expression(owner));
    }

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