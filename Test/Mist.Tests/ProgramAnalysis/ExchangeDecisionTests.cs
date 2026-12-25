using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class ExchangeDecisionTests
{
    private readonly HandBuiltRefinements h = new();
    private readonly ClassType owner = HandBuiltModel.Class("Holder");

    [Fact]
    public void LocalsFieldPathsAndArrayElementsAreOperands()
    {
        var holder = HandBuiltRefinements.Local(owner, "holder");
        var items = HandBuiltRefinements.Local(h.Sequence(), "items");

        Assert.Null(ExchangeDecision.NotAnOperand(HandBuiltRefinements.Local(h.Int, "a")));
        Assert.Null(ExchangeDecision.NotAnOperand(FieldOf(holder, Field("Plain"))));
        Assert.Null(ExchangeDecision.NotAnOperand(FieldOf(new ThisExpression(HandBuiltModel.Node(), owner), Field("Plain"))));
        Assert.Null(ExchangeDecision.NotAnOperand(new FieldReferenceExpression(HandBuiltModel.Node(), Field("Plain"))));
        Assert.Null(ExchangeDecision.NotAnOperand(h.At(items, h.Literal(0L))));
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData(1, false)]
    public void AFieldPathRequiresAKnownPackPosition(int? width, bool refused)
    {
        var pack = new TypeParameter("Ts", 0, owner.Scope, owner) { PackKind = TypePackKind.Unbracketed };
        owner.TypeParametersList.Add(pack);
        var forwarded = new TypeParameter("Us", 0, owner.Scope, owner) { PackKind = TypePackKind.Unbracketed, PackLength = width };
        var aggregate = new Field("Item", new TupleType([new SpreadType(pack)]), default, default) { DeclaringType = owner };
        var part = new Field("Item2", HandBuiltModel.Struct("Part"), default, default) { StorageSource = aggregate, StorageElementIndex = 1 };
        var holder = new ConstructedType(owner, [new LiftedType(h.Built.Type("Type"), new TypePackValue([new SpreadType(forwarded), part.Type]))]);
        var access = FieldOf(HandBuiltRefinements.Local(holder, "a"), part);

        Assert.Equal(refused, ExchangeDecision.NotAnOperand(FieldOf(access, Field("X"))) is not null);
    }

    [Fact]
    public void ARefLocalIsAnOperand()
    {
        var alias = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("alias", h.Int) { IsRef = true });

        Assert.Null(ExchangeDecision.NotAnOperand(alias));
    }

    [Fact]
    public void APropertyIsRefusedEvenWhenItReturnsByReference()
    {
        var holder = HandBuiltRefinements.Local(owner, "holder");
        var plain = new Property("Count", h.Int, new MemberModifiers()) { DeclaringType = owner };
        var byRef = new Property("Slot", h.Int, new MemberModifiers { IsRef = true }) { DeclaringType = owner };

        Assert.Equal("property 'Count'", ExchangeDecision.NotAnOperand(PropertyOf(holder, plain)));
        Assert.Equal("property 'Slot'", ExchangeDecision.NotAnOperand(PropertyOf(holder, byRef)));
    }

    [Fact]
    public void AnIndexerAndACallAreRefused()
    {
        var indexer = new Indexer(h.Int, [new Parameter("key", h.Int)], new MemberModifiers()) { DeclaringType = owner };
        var indexed = new IndexExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(owner, "holder"), h.Literal(0L), h.Int) { Indexer = indexer };
        var call = Call("Make", h.Int);

        Assert.StartsWith("the indexer of", ExchangeDecision.NotAnOperand(indexed), StringComparison.Ordinal);
        Assert.Equal("the result of 'Make'", ExchangeDecision.NotAnOperand(call));
    }

    [Fact]
    public void AnIntrinsicIndexerIsRefusedThoughTheModelBindsNoIndexerForIt()
    {
        var list = HandBuiltRefinements.Local(h.Sequence("List"), "list");

        Assert.StartsWith("the indexer of 'List", ExchangeDecision.NotAnOperand(h.At(list, h.Literal(0L))), StringComparison.Ordinal);
        Assert.StartsWith("storage reached through", ExchangeDecision.NotAnOperand(FieldOf(h.At(list, h.Literal(0L)), Field("Plain"))), StringComparison.Ordinal);
    }

    [Fact]
    public void ABarePropertyAndAnExtensionPropertyAreRefused()
    {
        var count = new Property("Count", h.Int, new MemberModifiers()) { DeclaringType = owner };
        var holder = HandBuiltRefinements.Local(owner, "holder");

        Assert.Equal("property 'Count'", ExchangeDecision.NotAnOperand(new PropertyReferenceExpression(HandBuiltModel.Node(), count)));
        Assert.Equal("extension property 'Count'", ExchangeDecision.NotAnOperand(new ExtensionPropertyAccessExpression(HandBuiltModel.Node(), holder, count, "HolderExtensions", h.Int)));
    }

    [Theory]
    [InlineData("auto", null)]
    [InlineData("bare", null)]
    [InlineData("static", null)]
    [InlineData("get only", "property 'Count'")]
    [InlineData("authored getter", "property 'Count'")]
    [InlineData("authored setter", "property 'Count'")]
    [InlineData("by reference", "property 'Count'")]
    [InlineData("abstract", "property 'Count'")]
    [InlineData("conditional", "a conditional access")]
    [InlineData("pack element", "property 'Count'")]
    public void AReplaceTakesOnlyAPropertyWithTwoAutomaticAccessors(string shape, string? refused)
    {
        var count = new Property("Count", h.Int, new MemberModifiers { IsStatic = shape == "static", IsRef = shape == "by reference" })
        {
            DeclaringType = shape == "abstract" ? new AbstractType("Counted", "Probe", null, null, null) : owner,
            Getter = new PropertyAccessor { IsAuto = shape != "authored getter" },
            Setter = shape == "get only" ? null : new PropertyAccessor { IsAuto = shape != "authored setter" },
            StorageSource = shape == "pack element" ? new Property("Counts", h.Int, default) : null,
        };
        Expression receiver = shape == "static" ? new TypeReferenceExpression(HandBuiltModel.Node(), owner) : HandBuiltRefinements.Local(owner, "holder");
        Expression slot = shape == "bare" ? new PropertyReferenceExpression(HandBuiltModel.Node(), count)
            : new MemberAccessExpression(HandBuiltModel.Node(), receiver, count.Name, count.Type, isConditional: shape == "conditional", member: new PropertyResult(count, owner, []));

        Assert.Equal(refused, ExchangeDecision.NotReplaceable(slot));
        Assert.NotNull(ExchangeDecision.NotAnOperand(slot));
    }

    [Fact]
    public void AFieldOfACallResultIsNotNamedFromTheScope()
    {
        var through = FieldOf(Call("Make", owner), Field("Plain"));

        Assert.Equal("storage reached through the result of 'Make'", ExchangeDecision.NotAnOperand(through));
    }

    [Fact]
    public void ALiteralIsNoOperand()
    {
        Assert.Equal("a literal", ExchangeDecision.NotAnOperand(h.Literal(1L)));
    }

    [Fact]
    public void TheSameLocalOrFieldPathIsTheSameLocation()
    {
        var a = new LocalVariable("a", h.Int);
        var holder = new LocalVariable("holder", owner);
        var plain = Field("Plain");
        var self = new ThisExpression(HandBuiltModel.Node(), owner);

        Assert.True(ExchangeDecision.SameLocation(HandBuiltRefinements.Read(a), HandBuiltRefinements.Read(a)));
        Assert.True(ExchangeDecision.SameLocation(FieldOf(HandBuiltRefinements.Read(holder), plain), FieldOf(HandBuiltRefinements.Read(holder), plain)));
        Assert.True(ExchangeDecision.SameLocation(new FieldReferenceExpression(HandBuiltModel.Node(), plain), FieldOf(self, plain)));
    }

    [Fact]
    public void DifferentRootsOrFieldsAreDifferentLocations()
    {
        var plain = Field("Plain");

        Assert.False(ExchangeDecision.SameLocation(HandBuiltRefinements.Local(h.Int, "a"), HandBuiltRefinements.Local(h.Int, "a")));
        Assert.False(ExchangeDecision.SameLocation(FieldOf(HandBuiltRefinements.Local(owner, "x"), plain), FieldOf(HandBuiltRefinements.Local(owner, "y"), plain)));
        Assert.False(ExchangeDecision.SameLocation(new FieldReferenceExpression(HandBuiltModel.Node(), plain), new FieldReferenceExpression(HandBuiltModel.Node(), Field("Other"))));
    }

    [Fact]
    public void AStaticFieldIsOneLocationWhetherOrNotItsTypeIsWritten()
    {
        var shared = new Field("Shared", h.Int, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true }) { DeclaringType = owner };
        var qualified = FieldOf(new TypeReferenceExpression(HandBuiltModel.Node(), owner), shared);
        var bare = new FieldReferenceExpression(HandBuiltModel.Node(), shared);

        Assert.True(ExchangeDecision.SameLocation(qualified, bare));
        Assert.True(ExchangeDecision.SameLocation(bare, qualified));
        Assert.False(ExchangeDecision.SameLocation(qualified, new FieldReferenceExpression(HandBuiltModel.Node(), Field("Plain"))));
    }

    [Fact]
    public void ARefLocalIsComparedAsItselfNotAsWhatItWasBoundTo()
    {
        var a = new LocalVariable("a", h.Int);
        var alias = new LocalVariable("alias", h.Int) { IsRef = true };

        Assert.True(ExchangeDecision.SameLocation(HandBuiltRefinements.Read(alias), HandBuiltRefinements.Read(alias)));
        Assert.False(ExchangeDecision.SameLocation(HandBuiltRefinements.Read(alias), HandBuiltRefinements.Read(a)));
        Assert.False(ExchangeDecision.SameLocation(HandBuiltRefinements.Read(a), HandBuiltRefinements.Read(alias)));
    }

    [Fact]
    public void AStaticFieldOfAGenericTypeIsOneLocationPerConstruction()
    {
        var cache = HandBuiltModel.Class("Cache");
        var parameter = new TypeParameter("T", 0, cache.Scope, cache);
        cache.TypeParametersList.Add(parameter);
        var count = new Field("Count", h.Int, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true }) { DeclaringType = cache };
        MemberAccessExpression through(IMistType holder)
        {
            return new MemberAccessExpression(
                HandBuiltModel.Node(), new TypeReferenceExpression(HandBuiltModel.Node(), holder), count.Name, h.Int, member: new FieldResult(count, holder, []));
        }

        var ofInt = h.Built.Interner.GetOrCreateConstructedType(cache, [h.Int]);
        var ofString = h.Built.Interner.GetOrCreateConstructedType(cache, [h.String]);
        var own = h.Built.Interner.GetOrCreateConstructedType(cache, [parameter]);
        var bare = new FieldReferenceExpression(HandBuiltModel.Node(), count);

        Assert.False(ExchangeDecision.SameLocation(through(ofInt), through(ofString)));
        Assert.True(ExchangeDecision.SameLocation(through(ofInt), through(ofInt)));
        Assert.True(ExchangeDecision.SameLocation(bare, through(own)));
        Assert.False(ExchangeDecision.SameLocation(bare, through(ofInt)));
    }

    [Theory]
    [InlineData("field")]
    [InlineData("field-of-a-conditional-field")]
    [InlineData("element-of-a-conditional-field")]
    public void AConditionalAccessAnywhereInThePathIsRefused(string shape)
    {
        var next = Field("Next");
        var items = new Field("Items", h.Sequence(), OwnershipKind.Unrestricted, new MemberModifiers()) { DeclaringType = owner };
        var cur = HandBuiltRefinements.Local(owner, "cur");
        MemberAccessExpression conditional(Field field)
        {
            return new MemberAccessExpression(HandBuiltModel.Node(), cur, field.Name, field.Type, isConditional: true, member: new FieldResult(field, owner, []));
        }

        Expression operand = shape switch
        {
            "field" => conditional(next),
            "field-of-a-conditional-field" => FieldOf(conditional(next), Field("Value")),
            _ => h.At(conditional(items), h.Literal(0L)),
        };

        Assert.Equal("a conditional access", ExchangeDecision.NotAnOperand(operand));
    }

    [Fact]
    public void ACallWithNoBoundMethodAndAFieldOfAComputedValueAreRefused()
    {
        var call = new InvocationExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(h.Int, "f"), [], h.Int, null, []);
        var computed = FieldOf(new DefaultExpression(HandBuiltModel.Node(), owner), Field("Plain"));

        Assert.Equal("the result of a call", ExchangeDecision.NotAnOperand(call));
        Assert.Equal("storage reached through a computed value", ExchangeDecision.NotAnOperand(computed));
    }

    [Fact]
    public void ThisATypeAndAFieldOfThisWrittenEitherWayAreEachOneLocation()
    {
        var plain = Field("Plain");
        var self = new ThisExpression(HandBuiltModel.Node(), owner);

        Assert.True(ExchangeDecision.SameLocation(self, new ThisExpression(HandBuiltModel.Node(), owner)));
        Assert.True(ExchangeDecision.SameLocation(new TypeReferenceExpression(HandBuiltModel.Node(), owner), new TypeReferenceExpression(HandBuiltModel.Node(), owner)));
        Assert.False(ExchangeDecision.SameLocation(new TypeReferenceExpression(HandBuiltModel.Node(), owner), new TypeReferenceExpression(HandBuiltModel.Node(), HandBuiltModel.Class("Other"))));
        Assert.True(ExchangeDecision.SameLocation(FieldOf(self, plain), new FieldReferenceExpression(HandBuiltModel.Node(), plain)));
    }

    [Fact]
    public void ABackingFieldIsTheSameLocationOnlyForItsOwnProperty()
    {
        var count = new Property("Count", h.Int, new MemberModifiers()) { DeclaringType = owner };
        var size = new Property("Size", h.Int, new MemberModifiers()) { DeclaringType = owner };

        Assert.True(ExchangeDecision.SameLocation(new BackingFieldReferenceExpression(HandBuiltModel.Node(), count), new BackingFieldReferenceExpression(HandBuiltModel.Node(), count)));
        Assert.False(ExchangeDecision.SameLocation(new BackingFieldReferenceExpression(HandBuiltModel.Node(), count), new BackingFieldReferenceExpression(HandBuiltModel.Node(), size)));
    }

    [Fact]
    public void ElementsAreTheSameOnlyAtOneLiteralOrOneLocalIndex()
    {
        var items = new LocalVariable("items", h.Sequence());
        var i = new LocalVariable("i", h.Int);
        var j = new LocalVariable("j", h.Int);

        Assert.True(ExchangeDecision.SameLocation(h.At(HandBuiltRefinements.Read(items), h.Literal(0L)), h.At(HandBuiltRefinements.Read(items), h.Literal(0L))));
        Assert.True(ExchangeDecision.SameLocation(h.At(HandBuiltRefinements.Read(items), HandBuiltRefinements.Read(i)), h.At(HandBuiltRefinements.Read(items), HandBuiltRefinements.Read(i))));
        Assert.False(ExchangeDecision.SameLocation(h.At(HandBuiltRefinements.Read(items), h.Literal(0L)), h.At(HandBuiltRefinements.Read(items), h.Literal(1L))));
        Assert.False(ExchangeDecision.SameLocation(h.At(HandBuiltRefinements.Read(items), HandBuiltRefinements.Read(i)), h.At(HandBuiltRefinements.Read(items), HandBuiltRefinements.Read(j))));
    }

    [Fact]
    public void SwappedTypesMustBeIdentical()
    {
        var wide = h.Built.Type("Int64");

        Assert.True(Assignability.Identical(h.Int, h.Int));
        Assert.False(Assignability.Identical(h.Int, wide));
        Assert.False(Assignability.Identical(h.Int, h.Refine(h.Int, ComparisonKind.GreaterThan, 0L)));
    }

    private Field Field(string name)
    {
        return new Field(name, h.Int, OwnershipKind.Unrestricted, new MemberModifiers()) { DeclaringType = owner };
    }

    private MemberAccessExpression FieldOf(Expression receiver, Field field)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(), receiver, field.Name, field.Type, member: new FieldResult(field, owner, []));
    }

    private MemberAccessExpression PropertyOf(Expression receiver, Property property)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(), receiver, property.Name, property.Type, member: new PropertyResult(property, owner, []));
    }

    private static InvocationExpression Call(string name, IMistType type)
    {
        var method = new Method(name, type, [], new MemberModifiers());
        return new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), [], type, method, []);
    }
}