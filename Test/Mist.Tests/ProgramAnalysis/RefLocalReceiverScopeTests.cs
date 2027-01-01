using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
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

        var scopes = RefLocalScopes.Of(frames.Model.Interner.Emitted, HandBuiltModel.Block(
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

        var scopes = RefLocalScopes.Of(frames.Model.Interner.Emitted, layout switch
        {
            "one block" => HandBuiltModel.Block(aliased, boxed, holding, rebind),
            "index in inner block" => HandBuiltModel.Block(aliased, boxed, HandBuiltModel.Block(holding, rebind)),
            _ => HandBuiltModel.Block(aliased, HandBuiltModel.Block(boxed, holding, rebind)),
        });

        Assert.Equal(outlives, scopes.OutlivesSource(rebind));
        Assert.Equal(scoped, scopes.RequiresScoped(alias));
    }

    [Theory]
    [InlineData("class", "alone", "local", false)]
    [InlineData("class", "alone", "local", true)]
    [InlineData("class", "alone", "stack span", true)]
    [InlineData("class", "method argument", "local", false)]
    [InlineData("class", "method argument", "local", true)]
    [InlineData("class", "method argument", "stack span", false)]
    [InlineData("class", "method argument", "stack span", true)]
    [InlineData("class", "indexer argument", "local", false)]
    [InlineData("class", "indexer argument", "local", true)]
    [InlineData("class", "indexer argument", "stack span", false)]
    [InlineData("class", "indexer argument", "stack span", true)]
    [InlineData("abstract", "method argument", "local", true)]
    [InlineData("type parameter", "method argument", "local", true)]
    [InlineData("ref struct", "method argument", "local", true)]
    [InlineData("ref struct", "indexer argument", "literal", false)]
    public void AnIndexerThatLendsNoReceiverStorageLendsNoLongerThanItsIndexArgument(string receiver, string passed, string argument, bool isInner)
    {
        var alias = Local("alias", frames.Integer, isRef: true);
        var isSpan = argument == "stack span";
        var held = Local("held", isSpan ? frames.Span : frames.Integer);
        var lent = Index(Ref(Local("owner", Receiver(receiver))), argument == "literal" ? HandBuiltModel.Literal(frames.Integer, 5L) : Ref(held), held.Type, isSpan);
        var rebind = new RefRebindStatement(HandBuiltModel.Node(), Ref(alias), passed switch
        {
            "method argument" => Call(new Method("At", frames.Integer, [Borrowed(frames.Integer)], new MemberModifiers { IsRef = true }) { DeclaringType = inner },
                Ref(Local("box", inner)), 0, lent),
            "indexer argument" => Index(Ref(Local("box", inner)), lent, frames.Integer),
            _ => lent,
        });
        var holding = Declare(held, isSpan ? frames.Stackalloc() : HandBuiltModel.Literal(frames.Integer, 5L));

        var scopes = Scopes(alias, isInner, holding, rebind);

        Assert.Equal(isInner && !isSpan, scopes.OutlivesSource(rebind));
        Assert.Equal(!isInner || isSpan, scopes.RequiresScoped(alias));
    }

    [Theory]
    [InlineData("property", false)]
    [InlineData("property of the non-optional type", false)]
    [InlineData("by-value indexer", false)]
    [InlineData("enum variant", false)]
    [InlineData("array length", false)]
    [InlineData("static field", false)]
    [InlineData("caller storage", false)]
    [InlineData("literal", true)]
    [InlineData("cast of caller storage", true)]
    [InlineData("widened property", true)]
    [InlineData("conditional property", true)]
    [InlineData("slice", true)]
    [InlineData("this", true)]
    public void AClassIndexerOutlivesTheBlockOnlyWithALocationOrAReadOfItsParametersType(string argument, bool ends)
    {
        var alias = Local("alias", frames.Integer, isRef: true);
        var owner = HandBuiltModel.Class("Owner");
        var text = frames.Model.Type("String");
        var color = HandBuiltModel.Enum("Color", frames.Integer);
        var length = new TypeParameter("Length", 0, new Scope(null), null) { IsDependent = true, Domain = frames.Model.Type("Int32") };
        var caller = Ref(Parameter("p", frames.Integer, byRef: true));
        var elements = Ref(Parameter("elements", frames.Array));
        Expression index = argument switch
        {
            "property" or "widened property" => read(frames.Integer),
            "property of the non-optional type" => read(text),
            "conditional property" => new MemberAccessExpression(HandBuiltModel.Node(), new ThisExpression(HandBuiltModel.Node(), owner), "Count", frames.Integer,
                isConditional: true, member: new PropertyResult(new Property("Count", frames.Integer, default) { DeclaringType = owner }, owner, [])),
            "by-value indexer" => new IndexExpression(HandBuiltModel.Node(), Ref(Local("list", owner)), HandBuiltModel.Literal(frames.Integer, 0L), frames.Integer)
            {
                Indexer = new Indexer(frames.Integer, [new Parameter("i", frames.Integer)], default) { DeclaringType = owner },
            },
            "enum variant" => new MemberAccessExpression(HandBuiltModel.Node(), new TypeReferenceExpression(HandBuiltModel.Node(), color), "Red", color,
                member: new EnumMemberResult(new EnumMember("Red", isDefault: false, null), color)),
            "array length" => new MemberAccessExpression(HandBuiltModel.Node(), elements, "Length", length, member: new TypeResult(length)),
            "static field" => new FieldReferenceExpression(HandBuiltModel.Node(), Field("Shared", frames.Integer, owner, isStatic: true)),
            "caller storage" => caller,
            "cast of caller storage" => new CastExpression(HandBuiltModel.Node(), caller, frames.Integer, [], frames.Integer),
            "slice" => new IndexExpression(HandBuiltModel.Node(), elements, HandBuiltModel.Literal(frames.Model.Type("Range"), 0L), frames.Array),
            "this" => new ThisExpression(HandBuiltModel.Node(), owner),
            _ => HandBuiltModel.Literal(frames.Integer, 5L),
        };
        var parameter = argument switch
        {
            "widened property" => frames.Model.Type("Int64"),
            "property of the non-optional type" => frames.Model.Interner.GetOrCreateUnionType([text, frames.Model.Type("Void")]),
            "array length" => frames.Integer,
            _ => index.Type,
        };
        var rebind = new RefRebindStatement(HandBuiltModel.Node(), Ref(alias), Index(Ref(Local("owner", owner)), index, parameter));

        var scopes = Scopes(alias, isInner: true, rebind);

        Assert.Equal(ends, scopes.OutlivesSource(rebind));
        Assert.False(scopes.RequiresScoped(alias));

        static PropertyReferenceExpression read(IMistType type)
        {
            return new PropertyReferenceExpression(HandBuiltModel.Node(), new Property("Count", type, new MemberModifiers { IsStatic = true }));
        }
    }

    [Theory]
    [InlineData("alone")]
    [InlineData("indexer argument")]
    public void ARefStructIndexerGivenAGetterReadOutlivesTheBlockThatDeclaresTheRefStruct(string passed)
    {
        var alias = Local("alias", frames.Integer, isRef: true);
        var holder = Local("holder", frames.Holder);
        var count = new PropertyReferenceExpression(HandBuiltModel.Node(), new Property("Count", frames.Integer, new MemberModifiers { IsStatic = true }));
        var lent = Index(Ref(holder), count, frames.Integer);
        var rebind = new RefRebindStatement(HandBuiltModel.Node(), Ref(alias),
            passed == "alone" ? lent : Index(Ref(Local("owner", HandBuiltModel.Class("Owner"))), lent, frames.Integer));

        var scopes = Scopes(alias, isInner: true, Declare(holder, null), rebind);

        Assert.False(scopes.OutlivesSource(rebind));
        Assert.False(scopes.RequiresScoped(alias));
    }

    [Theory]
    [InlineData("property", false)]
    [InlineData("dependent parameter of a class", false)]
    [InlineData("dependent parameter of an abstract", false)]
    [InlineData("dependent parameter of a type", false)]
    [InlineData("literal", true)]
    public void ARefStructIndexerOutlivesTheBlockOnlyWithAReadCertainToBeAGetters(string argument, bool ends)
    {
        var alias = Local("alias", frames.Integer, isRef: true);
        var owner = HandBuiltModel.Class("Owner");
        var declaring = new AbstractType("IOwner", "Probe", new Scope(null), null, null);
        var ofClass = new TypeParameter("N", 0, new Scope(null), owner) { IsDependent = true, Domain = frames.Model.Type("Int32") };
        var ofAbstract = new TypeParameter("N", 0, new Scope(null), declaring) { IsDependent = true, Domain = frames.Model.Type("Int32") };
        var projected = new Property("N", frames.Integer, new MemberModifiers { IsStatic = true }) { ProjectedParameter = ofClass };
        Expression index = argument switch
        {
            "property" => new PropertyReferenceExpression(HandBuiltModel.Node(), new Property("Count", frames.Integer, new MemberModifiers { IsStatic = true })),
            "dependent parameter of a class" => read(Ref(Local("k", owner)), new TypeResult(ofClass)),
            "dependent parameter of an abstract" => read(Ref(Local("w", declaring)), new TypeResult(ofAbstract)),
            "dependent parameter of a type" => read(new TypeReferenceExpression(HandBuiltModel.Node(), owner), new PropertyResult(projected, owner, [])),
            _ => HandBuiltModel.Literal(frames.Integer, 5L),
        };
        var rebind = new RefRebindStatement(HandBuiltModel.Node(), Ref(alias), Index(Ref(Local("holder", frames.Holder)), index, frames.Integer));

        Assert.Equal(ends, Scopes(alias, isInner: true, rebind).OutlivesSource(rebind));
        Assert.Equal(ends, Scopes(alias, isInner: false, rebind).RequiresScoped(alias));

        MemberAccessExpression read(Expression receiver, LookupResult member)
        {
            return new MemberAccessExpression(HandBuiltModel.Node(), receiver, "N", frames.Integer, member: member);
        }
    }

    [Theory]
    [InlineData("ref struct", "stack span", false, true, false)]
    [InlineData("ref struct", "stack span", true, false, true)]
    [InlineData("ref struct", "caller's span", false, false, false)]
    [InlineData("ref struct", "caller's span", true, false, false)]
    [InlineData("ref struct", "literal", false, true, false)]
    [InlineData("ref struct", "literal", true, false, true)]
    [InlineData("ref struct", "property", false, false, false)]
    [InlineData("ref struct", "property", true, false, false)]
    [InlineData("class", "stack span", false, true, false)]
    [InlineData("class", "stack span", true, true, false)]
    [InlineData("class", "caller's span", false, false, false)]
    [InlineData("class", "caller's span", true, false, false)]
    [InlineData("class", "literal", false, true, false)]
    [InlineData("class", "literal", true, false, true)]
    [InlineData("class", "property", false, false, false)]
    [InlineData("class", "property", true, false, false)]
    public void AGetterReadLastsNoLongerThanWhatTheGetterWasGiven(string receiver, string given, bool isInner, bool scoped, bool outlives)
    {
        var alias = Local("alias", frames.Integer, isRef: true);
        var span = Local("span", frames.Span);
        var owner = HandBuiltModel.Class("Owner");
        Expression read = given switch
        {
            "stack span" => length(span),
            "caller's span" => length(Parameter("lent", frames.Span)),
            "literal" => element(HandBuiltModel.Literal(frames.Integer, 5L)),
            _ => element(new PropertyReferenceExpression(HandBuiltModel.Node(), new Property("Count", frames.Integer, new MemberModifiers { IsStatic = true }))),
        };
        var rebind = new RefRebindStatement(HandBuiltModel.Node(), Ref(alias), Index(Ref(Local("container", Receiver(receiver))), read, frames.Integer));

        var scopes = Scopes(alias, isInner, Declare(span, frames.Stackalloc()), rebind);

        Assert.Equal(outlives, scopes.OutlivesSource(rebind));
        Assert.Equal(scoped, scopes.RequiresScoped(alias));

        MemberAccessExpression length(LocalVariable local)
        {
            return new MemberAccessExpression(HandBuiltModel.Node(), Ref(local), "Length", frames.Integer,
                member: new PropertyResult(new Property("Length", frames.Integer, default) { DeclaringType = frames.SpanDefinition }, frames.Span, []));
        }

        IndexExpression element(Expression index)
        {
            return new IndexExpression(HandBuiltModel.Node(), Ref(Local("list", owner)), index, frames.Integer)
            {
                Indexer = new Indexer(frames.Integer, [Borrowed(frames.Integer)], default) { DeclaringType = owner },
                ParameterType = frames.Integer,
            };
        }
    }

    [Theory]
    [InlineData("class", "struct", "nothing", true, false, false)]
    [InlineData("class", "struct", "nothing", false, false, false)]
    [InlineData("class", "struct", "ref-returning call", true, false, false)]
    [InlineData("struct", "class", "nothing", true, false, true)]
    [InlineData("struct", "class", "nothing", false, true, false)]
    [InlineData("struct", "class", "ref-returning call", false, true, false)]
    [InlineData("ref struct", "struct", "nothing", true, false, true)]
    [InlineData("ref struct", "struct", "nothing", false, true, false)]
    public void AGetterReadInANestedIndexTakesTheDepthOfTheOutermostStructReceiver(string outermost, string nested, string between, bool isInner, bool scoped, bool outlives)
    {
        var alias = Local("alias", frames.Integer, isRef: true);
        var outerReceiver = Local("outermost", receiver(outermost));
        var nestedReceiver = Local("nested", receiver(nested));
        var count = new PropertyReferenceExpression(HandBuiltModel.Node(), new Property("Count", frames.Integer, new MemberModifiers { IsStatic = true }));
        Expression lent = Index(Ref(nestedReceiver), count, frames.Integer);
        if(between == "ref-returning call")
        {
            lent = Call(frames.RefReturning("Pick", new Parameter("value", frames.Integer, new ParameterModifier(false, true, OwnershipKind.Unrestricted, ByRefDirection.Ref))), null, 0, lent);
        }

        var rebind = new RefRebindStatement(HandBuiltModel.Node(), Ref(alias), Index(Ref(outerReceiver), lent, frames.Integer));

        var scopes = Scopes(alias, isInner, Declare(outerReceiver, null), Declare(nestedReceiver, null), rebind);

        Assert.Equal(outlives, scopes.OutlivesSource(rebind));
        Assert.Equal(scoped, scopes.RequiresScoped(alias));

        IMistType receiver(string kind)
        {
            return kind == "struct" ? inner : Receiver(kind);
        }
    }

    [Theory]
    [InlineData("box.At(owner[Count])", true)]
    [InlineData("box.At(owner[owner[Count]])", true)]
    [InlineData("caller.At(box.At(owner[Count]))", true)]
    [InlineData("caller.At(box[Count])", true)]
    [InlineData("box.Lent().At(owner[Count])", true)]
    [InlineData("alias of box.Lent(), At(owner[Count])", true)]
    [InlineData("Pick(ref box.Own(), ref owner[Count])", true)]
    [InlineData("caller.At(owner[Count])", false)]
    [InlineData("box.At(owner[caller storage])", false)]
    public void AGetterReadLastsNoLongerThanAnyStructReceiverInTheSource(string source, bool isBound)
    {
        var alias = Local("alias", frames.Integer, isRef: true);
        var box = Local("box", inner);
        var held = Local("held", inner, isRef: true);
        var caller = Ref(Parameter("caller", inner, byRef: true));
        var owner = Ref(Local("owner", HandBuiltModel.Class("Owner")));
        var count = new PropertyReferenceExpression(HandBuiltModel.Node(), new Property("Count", frames.Integer, new MemberModifiers { IsStatic = true }));
        var read = Index(owner, count, frames.Integer);
        var lent = Call(new Method("Lent", inner, [], new MemberModifiers { IsRef = true }) { DeclaringType = inner }, Ref(box), 0);
        var byRef = new ParameterModifier(false, true, OwnershipKind.Unrestricted, ByRefDirection.Ref);
        var rebind = new RefRebindStatement(HandBuiltModel.Node(), Ref(alias), source switch
        {
            "box.At(owner[Count])" => at(Ref(box), read),
            "box.At(owner[owner[Count]])" => at(Ref(box), Index(owner, read, frames.Integer)),
            "caller.At(box.At(owner[Count]))" => at(caller, at(Ref(box), read)),
            "caller.At(box[Count])" => at(caller, Index(Ref(box), count, frames.Integer)),
            "box.Lent().At(owner[Count])" => at(lent, read),
            "alias of box.Lent(), At(owner[Count])" => at(Ref(held), read),
            "Pick(ref box.Own(), ref owner[Count])" => Call(
                frames.RefReturning("Pick", new Parameter("first", frames.Integer, byRef), new Parameter("second", frames.Integer, byRef)), null, 0,
                Call(Own(inner), Ref(box), 0), read),
            "caller.At(owner[Count])" => at(caller, read),
            _ => at(Ref(box), Index(owner, Ref(Parameter("p", frames.Integer, byRef: true)), frames.Integer)),
        });

        var oneBlock = Scopes(alias, isInner: false, Declare(box, null), Declare(held, lent), rebind);
        var innerBlock = Scopes(alias, isInner: true, Declare(box, null), Declare(held, lent), rebind);

        Assert.Equal((isBound, false), (oneBlock.RequiresScoped(alias), oneBlock.OutlivesSource(rebind)));
        Assert.Equal((false, isBound), (innerBlock.RequiresScoped(alias), innerBlock.OutlivesSource(rebind)));

        InvocationExpression at(Expression receiver, Expression argument)
        {
            return Call(new Method("At", frames.Integer, [Borrowed(frames.Integer)], new MemberModifiers { IsRef = true }) { DeclaringType = inner }, receiver, 0, argument);
        }
    }

    private RefLocalScopes Scopes(LocalVariable alias, bool isInner, params Statement[] statements)
    {
        var aliased = Declare(alias, Ref(Parameter("p", frames.Integer, byRef: true)));
        return RefLocalScopes.Of(frames.Model.Interner.Emitted, isInner ? HandBuiltModel.Block(aliased, HandBuiltModel.Block(statements)) : HandBuiltModel.Block([aliased, .. statements]));
    }

    private IMistType Receiver(string kind)
    {
        return kind switch
        {
            "abstract" => new AbstractType("IOwner", "Probe", new Scope(null), null, null),
            "type parameter" => new TypeParameter("T", 0, new Scope(null), null),
            "ref struct" => frames.Holder,
            _ => HandBuiltModel.Class("Owner"),
        };
    }

    private IndexExpression Index(Expression receiver, Expression index, IMistType type, bool byValue = false)
    {
        return new IndexExpression(HandBuiltModel.Node(), receiver, index, frames.Integer)
        {
            Indexer = new Indexer(frames.Integer, [byValue ? new Parameter("i", type) : Borrowed(type)], new MemberModifiers { IsRef = true })
            {
                DeclaringType = receiver.Type as ConcreteType ?? inner,
            },
            ParameterType = type,
        };
    }

    private static Parameter Borrowed(IMistType type)
    {
        return new Parameter("i", type, new ParameterModifier(true, true, OwnershipKind.Unrestricted, ByRefDirection.In));
    }

    private void AssertScoped((Expression Source, Statement[] Before) rebound, bool scoped)
    {
        var elements = Parameter("elements", frames.Array);
        var alias = Local("alias", frames.Integer, isRef: true);
        var rebind = new RefRebindStatement(HandBuiltModel.Node(), Ref(alias), rebound.Source);

        var scopes = RefLocalScopes.Of(frames.Model.Interner.Emitted, HandBuiltModel.Block([Declare(alias, frames.Element(Ref(elements))), .. rebound.Before, rebind]));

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