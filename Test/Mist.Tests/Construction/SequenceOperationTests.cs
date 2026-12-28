using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.Construction;

[Trait("Tier", "1")]
public sealed class SequenceOperationTests
{
    private readonly HandBuiltRefinements h = new();

    [Theory]
    [InlineData("FromStart", false)]
    [InlineData("FromEnd", true)]
    public void TheSelectedFactorySuppliesTheMagnitudeAndDirection(string name, bool fromEnd)
    {
        var magnitude = h.Literal(2L);
        var factory = Factory(h.Built.Type("Index"), name, magnitude);
        var callee = new MethodReferenceExpression(Node(), factory);

        Assert.Equal(new SequenceOperation.Offset(magnitude, fromEnd), SequenceOperation.Call(factory, callee, [magnitude], h.Index));
    }

    [Theory]
    [InlineData("StartAt", true)]
    [InlineData("EndAt", false)]
    public void ARangeFactoryLeavesTheOppositeBoundOpen(string name, bool start)
    {
        var index = HandBuiltRefinements.Local(h.Index);
        var factory = Factory(h.Built.Type("Range"), name, index);
        var callee = new MethodReferenceExpression(Node(), factory);

        Assert.Equal(new SequenceOperation.Bounds(start ? index : null, start ? null : index), SequenceOperation.Call(factory, callee, [index], h.Range));
    }

    [Fact]
    public void ASpellingCannotSupplyAMissingOrDifferentDeclaration()
    {
        var magnitude = h.Literal(1L);
        var index = h.Built.Type("Index");
        var callee = new MemberAccessExpression(Node(), HandBuiltRefinements.Local(index), "FromEnd", index);
        var user = Factory(index, "FromEnd", magnitude, intrinsic: false);
        var other = Factory(h.Built.Type("Other"), "FromEnd", magnitude);

        Assert.Null(SequenceOperation.Call(null, callee, [magnitude], index));
        Assert.Null(SequenceOperation.Call(user, callee, [magnitude], index));
        Assert.Null(SequenceOperation.Call(other, callee, [magnitude], index));
        Assert.Equal(new SequenceOperation.Offset(magnitude, false), SequenceOperation.Call(Factory(index, "FromStart", magnitude), callee, [magnitude], index));
    }

    [Theory]
    [InlineData("Start", false)]
    [InlineData("End", true)]
    public void OnlyTheRangePropertyReadsAnEndpointOfItsReceiver(string name, bool end)
    {
        var receiver = HandBuiltRefinements.Local(h.Range);
        var range = h.Built.Type("Range");
        var index = h.Built.Type("Index");
        var intrinsic = new MemberModifiers { IsIntrinsic = true };
        var endpoint = new Property(name, index, intrinsic) { DeclaringType = range };
        var edge = new Property(name, index, intrinsic) { DeclaringType = index };
        var user = new Property(name, index, default) { DeclaringType = range };

        Assert.Equal(new SequenceOperation.Endpoint(receiver, end), SequenceOperation.Read(new PropertyResult(endpoint, range, []), receiver));
        Assert.Equal(new SequenceOperation.Offset(null, end), SequenceOperation.Read(new PropertyResult(edge, index, []), receiver));
        Assert.Null(SequenceOperation.Read(new PropertyResult(user, range, []), receiver));
    }

    [Fact]
    public void AnIndexConstructorNeedsAKnownDirection()
    {
        var index = h.Built.Type("Index");
        var constructor = new Constructor("Index", index, [new Parameter("value", h.Int), new Parameter("fromEnd", h.Bool)],
            new MemberModifiers { IsIntrinsic = true })
        {
            DeclaringType = index,
        };
        var magnitude = h.Literal(2L);

        Assert.Equal(new SequenceOperation.Offset(magnitude, true), SequenceOperation.Creation(constructor, [magnitude, h.Literal(true)], index));
        Assert.Null(SequenceOperation.Creation(constructor, [magnitude, HandBuiltRefinements.Local(h.Bool)], index));
    }

    [Fact]
    public void ARangeConstructorPreservesTheOrderOfItsBounds()
    {
        var range = h.Built.Type("Range");
        var constructor = new Constructor("Range", range, [new Parameter("start", h.Index), new Parameter("end", h.Index)],
            new MemberModifiers { IsIntrinsic = true })
        {
            DeclaringType = range,
        };
        var start = HandBuiltRefinements.Local(h.Index, "start");
        var end = HandBuiltRefinements.Local(h.Index, "end");

        Assert.Equal(new SequenceOperation.Bounds(start, end), SequenceOperation.Creation(constructor, [start, end], range));
    }

    [Fact]
    public void ASpanSliceIdentifiesTheCountIndependentlyOfItsStart()
    {
        var span = (ConstructedType)h.Sequence("Span");
        var host = (ClassType)span.Definition;
        host.Modifiers = host.Modifiers with { IsIntrinsic = true };
        var method = new Method("Slice", span, [new Parameter("start", h.Int), new Parameter("length", h.Int)],
            new MemberModifiers { IsIntrinsic = true })
        {
            DeclaringType = host,
        };
        var source = HandBuiltRefinements.Local(span);
        var callee = new MemberAccessExpression(Node(), source, "Slice", span);
        var start = h.Literal(3L);
        var count = HandBuiltRefinements.Local(h.Int);

        Assert.Equal(new SequenceOperation.Length(source, start, count), SequenceOperation.Call(method, callee, [start, count], span));
        Assert.Null(SequenceOperation.Call(method, callee, [start], span));
    }

    private static Method Factory(MemberType host, string name, Expression argument, bool intrinsic = true)
    {
        return new Method(name, host, [new Parameter("value", argument.Type)], new MemberModifiers { IsIntrinsic = intrinsic, IsStatic = true })
        {
            DeclaringType = host,
        };
    }
}