using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.FrameFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class RefLocalReceiverScopeTests
{
    private readonly FrameFragments frames = new();
    private readonly StructType inner = HandBuiltModel.Struct("Inner");
    private readonly StructType outer = HandBuiltModel.Struct("Outer");

    [Theory]
    [InlineData("this.X")]
    [InlineData("X")]
    [InlineData("backing field")]
    [InlineData("this.Nested.X")]
    [InlineData("alias of this.Nested, X")]
    [InlineData("Pick(ref this.X)")]
    [InlineData("new Holder(ref this.X).Head()")]
    public void ARefLocalReboundToStorageOfAStructReceiverIsScopedToTheMethod(string source)
    {
        AssertScoped(Source(source, outer), scoped: true);
    }

    [Theory]
    [InlineData("static X")]
    [InlineData("this.Own()")]
    [InlineData("this.Nested.Own()")]
    [InlineData("alias of this.Nested, Own()")]
    [InlineData("Pick(out this.X)")]
    [InlineData("Pick(scoped ref this.X)")]
    [InlineData("Pick(scoped in this.X)")]
    public void WhatOutlivesTheReceiverLeavesTheRefLocalUnscoped(string source)
    {
        AssertScoped(Source(source, outer), scoped: false);
    }

    [Theory]
    [InlineData("this.X")]
    [InlineData("X")]
    public void AFieldOfAClassReceiverLeavesTheRefLocalUnscoped(string source)
    {
        AssertScoped(Source(source, HandBuiltModel.Class("Owner")), scoped: false);
    }

    private void AssertScoped((Expression Source, Statement[] Before) rebound, bool scoped)
    {
        var elements = Parameter("elements", frames.Array);
        var alias = Local("alias", frames.Integer, isRef: true);
        var rebind = new RefRebindStatement(HandBuiltModel.Node(), Ref(alias), rebound.Source);

        var scopes = RefLocalScopes.Of(HandBuiltModel.Block([Declare(alias, frames.Element(Ref(elements))), .. rebound.Before, rebind]));

        Assert.Equal(scoped, scopes.RequiresScoped(alias));
        Assert.False(scopes.OutlivesSource(rebind));
    }

    private (Expression Source, Statement[] Before) Source(string shape, ConcreteType owner)
    {
        var self = new ThisExpression(HandBuiltModel.Node(), owner);
        var x = Field("X", frames.Integer, owner);
        var nested = Member(self, Field("Nested", inner, owner));
        var alias = Local("nested", inner, isRef: true);
        Statement[] aliased = [Declare(alias, nested)];
        return shape switch
        {
            "this.X" => (Member(self, x), []),
            "X" => (new FieldReferenceExpression(HandBuiltModel.Node(), x), []),
            "static X" => (new FieldReferenceExpression(HandBuiltModel.Node(), Field("Shared", frames.Integer, owner, isStatic: true)), []),
            "backing field" => (new BackingFieldReferenceExpression(HandBuiltModel.Node(), new Property("P", frames.Integer, default) { DeclaringType = owner }), []),
            "this.Nested.X" => (Member(nested, Field("X", frames.Integer, inner)), []),
            "alias of this.Nested, X" => (Member(Ref(alias), Field("X", frames.Integer, inner)), aliased),
            "this.Own()" => (Call(Own(owner), self, 0), []),
            "this.Nested.Own()" => (Call(Own(inner), nested, 0), []),
            "alias of this.Nested, Own()" => (Call(Own(inner), Ref(alias), 0), aliased),
            "Pick(ref this.X)" => (pick(ByRefDirection.Ref), []),
            "new Holder(ref this.X).Head()" => (Call(Own(frames.Holder), holder(), 0), []),
            "Pick(out this.X)" => (pick(ByRefDirection.Out), []),
            "Pick(scoped ref this.X)" => (pick(ByRefDirection.Ref, isScoped: true), []),
            "Pick(scoped in this.X)" => (pick(ByRefDirection.In, isScoped: true), []),
            _ => throw new ArgumentOutOfRangeException(nameof(shape), shape, null),
        };

        Expression holder()
        {
            var parameter = new Parameter("value", frames.Integer, new ParameterModifier(false, true, OwnershipKind.Unrestricted, ByRefDirection.Ref));
            return new NewExpression(
                HandBuiltModel.Node(), frames.Holder, [Member(self, x)], new Constructor("Holder", frames.Holder, [parameter], default), [], [frames.Integer]);
        }

        Expression pick(ByRefDirection direction, bool isScoped = false)
        {
            var parameter = new Parameter("value", frames.Integer, new ParameterModifier(false, true, OwnershipKind.Unrestricted, direction, isScoped));
            return Call(frames.RefReturning("Pick", parameter), null, 0, Member(self, x));
        }
    }

    private Method Own(ConcreteType owner)
    {
        return new Method("Own", frames.Integer, [], new MemberModifiers { IsRef = true }) { DeclaringType = owner };
    }

    private static Field Field(string name, IMistType type, ConcreteType owner, bool isStatic = false)
    {
        return new Field(name, type, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = isStatic }) { DeclaringType = owner };
    }
}