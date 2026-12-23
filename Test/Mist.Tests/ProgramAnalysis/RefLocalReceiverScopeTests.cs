using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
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

    [Theory]
    [InlineData("method", false)]
    [InlineData("method", true)]
    [InlineData("property", false)]
    [InlineData("property", true)]
    [InlineData("indexer", false)]
    [InlineData("indexer", true)]
    public void OnlyAnImportedMemberMayLendTheStorageOfAStructLocal(string member, bool isImported)
    {
        var modifiers = new MemberModifiers { IsRef = true, IsClrProjected = isImported };
        var alias = Local("alias", frames.Integer, isRef: true);
        var box = Local("box", inner);
        Expression lent = member switch
        {
            "method" => Call(new Method("Slot", frames.Integer, [], modifiers) { DeclaringType = inner }, Ref(box), 0),
            "property" => new MemberAccessExpression(HandBuiltModel.Node(), Ref(box), "First", frames.Integer,
                member: new PropertyResult(new Property("First", frames.Integer, modifiers) { DeclaringType = inner }, inner, [])),
            _ => new IndexExpression(HandBuiltModel.Node(), Ref(box), HandBuiltModel.Literal(frames.Integer, 0L), frames.Integer)
            {
                Indexer = new Indexer(frames.Integer, [new Parameter("i", frames.Integer)], modifiers) { DeclaringType = inner },
            },
        };
        var rebind = new RefRebindStatement(HandBuiltModel.Node(), Ref(alias), lent);

        var scopes = RefLocalScopes.Of(HandBuiltModel.Block(
            Declare(alias, Ref(Parameter("p", frames.Integer, byRef: true))), HandBuiltModel.Block(Declare(box, null), rebind)));

        Assert.Equal(isImported, scopes.OutlivesSource(rebind));
        Assert.False(scopes.RequiresScoped(alias));
    }

    [Theory]
    [InlineData("local", "one block", true, false)]
    [InlineData("local", "index in inner block", false, true)]
    [InlineData("local", "both in inner block", false, true)]
    [InlineData("literal", "one block", true, false)]
    [InlineData("literal", "index in inner block", false, true)]
    [InlineData("literal", "both in inner block", false, true)]
    [InlineData("property", "one block", true, false)]
    [InlineData("property", "index in inner block", true, false)]
    [InlineData("widened caller storage", "one block", true, false)]
    [InlineData("widened caller storage", "index in inner block", false, true)]
    [InlineData("caller storage", "one block", false, false)]
    [InlineData("caller storage", "both in inner block", false, false)]
    [InlineData("stack span", "one block", true, false)]
    [InlineData("stack span", "index in inner block", true, false)]
    [InlineData("stack span", "both in inner block", true, false)]
    public void AStructIndexerLendsNoLongerThanItsIndexArgument(string argument, string layout, bool scoped, bool outlives)
    {
        var alias = Local("alias", frames.Integer, isRef: true);
        var caller = Parameter("p", frames.Integer, byRef: true);
        var box = Local("box", inner);
        var isSpan = argument == "stack span";
        var held = Local("held", isSpan ? frames.Span : frames.Integer);
        var type = argument == "widened caller storage" ? frames.Model.Type("Int64") : held.Type;
        var parameter = isSpan ? new Parameter("s", type)
            : new Parameter("i", type, new ParameterModifier(true, true, OwnershipKind.Unrestricted, ByRefDirection.In));
        var rebind = new RefRebindStatement(HandBuiltModel.Node(), Ref(alias), new IndexExpression(HandBuiltModel.Node(), Ref(box), argument switch
        {
            "literal" => HandBuiltModel.Literal(frames.Integer, 5L),
            "property" => new PropertyReferenceExpression(HandBuiltModel.Node(), new Property("Count", frames.Integer, new MemberModifiers { IsStatic = true })),
            "caller storage" or "widened caller storage" => Ref(caller),
            _ => Ref(held),
        }, frames.Integer)
        {
            Indexer = new Indexer(frames.Integer, [parameter], new MemberModifiers { IsRef = true }) { DeclaringType = inner },
            ParameterType = type,
        });
        var aliased = Declare(alias, Ref(caller));
        var boxed = Declare(box, null);
        var holding = Declare(held, isSpan ? frames.Stackalloc() : HandBuiltModel.Literal(frames.Integer, 5L));

        var scopes = RefLocalScopes.Of(layout switch
        {
            "one block" => HandBuiltModel.Block(aliased, boxed, holding, rebind),
            "index in inner block" => HandBuiltModel.Block(aliased, boxed, HandBuiltModel.Block(holding, rebind)),
            _ => HandBuiltModel.Block(aliased, HandBuiltModel.Block(boxed, holding, rebind)),
        });

        Assert.Equal(outlives, scopes.OutlivesSource(rebind));
        Assert.Equal(scoped, scopes.RequiresScoped(alias));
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
            "Pick(out this.X)" => (pick(ByRefDirection.Out), []),
            "Pick(scoped ref this.X)" => (pick(ByRefDirection.Ref, isScoped: true), []),
            "Pick(scoped in this.X)" => (pick(ByRefDirection.In, isScoped: true), []),
            _ => throw new ArgumentOutOfRangeException(nameof(shape), shape, null),
        };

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