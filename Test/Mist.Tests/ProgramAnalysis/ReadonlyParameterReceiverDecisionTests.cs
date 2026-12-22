using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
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
public sealed class ReadonlyParameterReceiverDecisionTests
{
    private static readonly ClassType Outer = HandBuiltModel.Class("Outer");
    private static readonly Field Nested = new("Nested", Outer, default, default) { DeclaringType = Outer };
    private static readonly Field Shared = new("Shared", Outer, default, new MemberModifiers { IsStatic = true }) { DeclaringType = Outer };
    private static readonly Property View = new("View", Outer, default) { DeclaringType = Outer };

    [Theory]
    [InlineData("parameter")]
    [InlineData("readonly-ref-parameter")]
    [InlineData("field")]
    [InlineData("field.field")]
    [InlineData("field.field.field")]
    [InlineData("property.field")]
    [InlineData("field.property")]
    public void AnInstanceMemberChain_IsRootedInTheReadonlyParameterItStartsFrom(string chain)
    {
        var item = Parameter("item", isReadonly: true, isRef: chain == "readonly-ref-parameter");

        Assert.Same(item, ReadonlyParameterReceivers.PathOf(Chain(item, chain))?.Root);
    }

    [Theory]
    [InlineData("parameter")]
    [InlineData("field.field")]
    [InlineData("property.field")]
    [InlineData("call.field")]
    public void AChainFromAPlainParameter_HasNoReadonlyRoot(string chain)
    {
        Assert.Null(ReadonlyParameterReceivers.PathOf(Chain(Parameter("item", isReadonly: false, isRef: false), chain)));
    }

    [Fact]
    public void AChainFromALocal_HasNoReadonlyRoot()
    {
        var copy = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("copy", Outer));

        Assert.Null(ReadonlyParameterReceivers.PathOf(Chain(copy, "field.field")));
    }

    [Fact]
    public void AChainThroughAStaticMember_HasNoReadonlyRoot()
    {
        var through = Access(Parameter("item", isReadonly: true, isRef: false), new FieldResult(Shared, Outer, []), "Shared");

        Assert.Null(ReadonlyParameterReceivers.PathOf(Access(through, new FieldResult(Nested, Outer, []), "Nested")));
    }

    [Fact]
    public void AChainThroughAStaticCall_HasNoReadonlyRoot()
    {
        var item = Parameter("item", isReadonly: true, isRef: false);
        var method = new Method("Wrap", Outer, [item.Local.Parameter!], new MemberModifiers { IsStatic = true, IsReadonly = true });
        var call = new InvocationExpression(
            HandBuiltModel.Node(), new TypeReferenceExpression(HandBuiltModel.Node(), Outer), [item], Outer, method, [Outer]);

        Assert.Null(ReadonlyParameterReceivers.PathOf(Chain(call, "field")));
    }

    [Fact]
    public void AChainThroughAnInstanceCallRetainsItsReadonlyRoot()
    {
        var item = Parameter("item", isReadonly: true, isRef: false);
        var call = ByValueResult(item);

        Assert.Same(item, ReadonlyParameterReceivers.PathOf(Chain(call, "field"))?.Root);
        Assert.Same(item, ReadonlyParameterReceivers.PathOf(At(call))?.Root);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AReturnedSpanRetainsItsReadonlyRoot(bool readOnlySpan)
    {
        var item = Parameter("item", isReadonly: true, isRef: false);
        var known = readOnlySpan ? WellKnownTypes.ReadOnlySpan : WellKnownTypes.Span;
        var definition = new StructType(known.Name, "Standard", null, null, null) { Modifiers = new MemberModifiers { IsRef = true } };
        var span = new ConstructedType(definition, [Outer, UnknownType.Instance]);
        var call = ByValueResult(item, span, "GetSpan");

        var (root, crossesView) = Assert.NotNull(ReadonlyParameterReceivers.PathOf(call));

        Assert.Same(item, root);
        Assert.True(crossesView);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AReturnedRefStructRetainsItsReadonlyRoot(bool constructed)
    {
        var item = Parameter("item", isReadonly: true, isRef: false);
        var wrapper = HandBuiltModel.Struct("Wrapper");
        wrapper.Modifiers = new MemberModifiers { IsRef = true };
        var type = constructed ? new ConstructedType(wrapper, [Outer]) : (IMistType)wrapper;

        var (root, crossesView) = Assert.NotNull(ReadonlyParameterReceivers.PathOf(ByValueResult(item, type, "GetItem")));

        Assert.Same(item, root);
        Assert.True(crossesView);
    }

    [Fact]
    public void AnOrdinaryStructReturnedByValueRetainsItsReadonlyRoot()
    {
        var item = Parameter("item", isReadonly: true, isRef: false);
        var copy = ByValueResult(item, HandBuiltModel.Struct("Value"), "Copy");

        Assert.Same(item, ReadonlyParameterReceivers.PathOf(copy)?.Root);
    }

    [Fact]
    public void AByValueResultKeepsTheReadonlyRootOfItsViewReceiver()
    {
        var item = Parameter("item", isReadonly: true, isRef: false);
        var receiver = ByValueResult(ByValueResult(At(item)));
        var (root, crossesView) = ReadonlyParameterReceivers.PathOf(Chain(receiver, "field"))!.Value;

        Assert.Same(item, root);
        Assert.True(crossesView);
    }

    [Theory]
    [InlineData("coalesce left")]
    [InlineData("coalesce right")]
    [InlineData("switch arm")]
    [InlineData("coalesce of a switch")]
    public void AChainThroughASelectedOperandIsRootedInTheReadonlyParameterThatOperandStartsFrom(string form)
    {
        var item = Parameter("item", isReadonly: true, isRef: false);
        var receiver = Chain(Selecting(form, Chain(item, "field"), Other()), "field");

        var (root, crossesView) = Assert.NotNull(ReadonlyParameterReceivers.PathOf(receiver));

        Assert.Same(item, root);
        Assert.False(crossesView);
        Assert.Equal("'item.Nested.Nested', reached through readonly parameter 'item'", ReadonlyParameterReceivers.Describe(receiver, root));
    }

    [Fact]
    public void ASelectionOfTheParameterItselfIsDescribedAsTheParameter()
    {
        var item = Parameter("item", isReadonly: true, isRef: false);
        var receiver = Selecting("coalesce left", item, Other());

        Assert.Equal("readonly parameter 'item'", ReadonlyParameterReceivers.Describe(receiver, ReadonlyParameterReceivers.PathOf(receiver)!.Value.Root));
    }

    [Fact]
    public void ASelectedCallCrossesAViewOnlyOnItsOwnOperand()
    {
        var item = Parameter("item", isReadonly: true, isRef: false);

        Assert.True(ReadonlyParameterReceivers.PathOf(Selecting("coalesce right", ByValueResult(item), Other()))!.Value.CrossesViewOrCall);
        Assert.False(ReadonlyParameterReceivers.PathOf(Selecting("coalesce right", Chain(item, "field"), ByValueResult(Other())))!.Value.CrossesViewOrCall);
    }

    [Theory]
    [InlineData("coalesce left")]
    [InlineData("switch arm")]
    public void ASelectionWithNoOperandFromAReadonlyParameterHasNoReadonlyRoot(string form)
    {
        var plain = Parameter("item", isReadonly: false, isRef: false);

        Assert.Null(ReadonlyParameterReceivers.PathOf(Chain(Selecting(form, Chain(plain, "field"), Other()), "field")));
    }

    [Theory]
    [InlineData("tuple literal")]
    [InlineData("assignment")]
    public void AValueStoredUnderAnotherNameEndsThePath(string form)
    {
        var item = Parameter("item", isReadonly: true, isRef: false);
        var tuple = new TupleType([Outer, Outer]);
        Expression stored = form == "tuple literal"
            ? Access(
                new TupleLiteralExpression(HandBuiltModel.Node(), [item, Other()], [null, null], tuple),
                new FieldResult(tuple.PositionalFields[0], tuple, []), tuple.PositionalFields[0].Name)
            : new AssignmentExpression(HandBuiltModel.Node(), Other(), item, Outer);

        Assert.Null(ReadonlyParameterReceivers.PathOf(Chain(stored, "field")));
    }

    [Theory]
    [InlineData("parameter", "readonly parameter 'item'")]
    [InlineData("field", "'item.Nested', reached through readonly parameter 'item'")]
    [InlineData("property.field", "'item.View.Nested', reached through readonly parameter 'item'")]
    public void TheReceiverIsDescribedByItsPathFromTheParameter(string chain, string expected)
    {
        var item = Parameter("item", isReadonly: true, isRef: false);
        var receiver = Chain(item, chain);

        Assert.Equal(expected, ReadonlyParameterReceivers.Describe(receiver, ReadonlyParameterReceivers.PathOf(receiver)!.Value.Root));
    }

    private static LocalReferenceExpression Parameter(string name, bool isReadonly, bool isRef)
    {
        var direction = isRef ? ByRefDirection.In : ByRefDirection.None;
        var parameter = new Parameter(name, Outer, new ParameterModifier(isReadonly, isRef, OwnershipKind.Unrestricted, direction));

        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable(name, Outer) { IsRef = isRef, Parameter = parameter });
    }

    private static LocalReferenceExpression Other()
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("other", Outer));
    }

    private static Expression Selecting(string form, Expression rooted, Expression other)
    {
        return form switch
        {
            "coalesce left" => new CoalesceExpression(HandBuiltModel.Node(), rooted, other, Outer),
            "coalesce right" => new CoalesceExpression(HandBuiltModel.Node(), other, rooted, Outer),
            "coalesce of a switch" => new CoalesceExpression(HandBuiltModel.Node(), other, Switch(other, rooted), Outer),
            _ => Switch(other, rooted),
        };
    }

    private static SwitchExpression Switch(params Expression[] results)
    {
        var arms = results.Select(result => new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), Outer, null), null, result));
        return new SwitchExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(Outer, 0L), [.. arms], Outer);
    }

    private static Expression Chain(Expression root, string chain)
    {
        var current = root;

        foreach(var link in chain.Split('.'))
        {
            current = link switch
            {
                "field" => Access(current, new FieldResult(Nested, Outer, []), "Nested"),
                "property" => Access(current, new PropertyResult(View, Outer, []), "View"),
                "call" => ByValueResult(current),
                _ => current,
            };
        }

        return current;
    }

    private static MemberAccessExpression Access(Expression receiver, LookupResult member, string name)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(), receiver, name, Outer, member: member);
    }

    private static IndexExpression At(Expression receiver)
    {
        return new IndexExpression(HandBuiltModel.Node(), receiver, HandBuiltModel.Literal(Outer, 0L), Outer);
    }

    private static InvocationExpression ByValueResult(Expression receiver, IMistType? type = null, string name = "BoxView")
    {
        type ??= Outer;
        var method = new Method(name, type, [], new MemberModifiers { IsReadonly = true }) { DeclaringType = Outer };
        return new InvocationExpression(
            HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), receiver, name, type), [], type, method, []);
    }
}