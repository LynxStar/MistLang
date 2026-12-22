using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

// Tier 2: GenericTypeMemberBinder's chain through the postfix binder and the resolver, over hand-built
// syntax fragments for `Holder<n>.Member` and hand-built types `class Holder<N:int>` and
// `type Alias<M:int> = Holder<M>`, with `n` an int local; nothing upstream of binding runs.
[Trait("Tier", "2")]
public sealed class GenericTypeMemberBinderDecisionTests
{
    private readonly BindingFragments f = new();
    private readonly ClassType holder;
    private readonly ClassType inner;
    private readonly TypeAlias alias;

    public GenericTypeMemberBinderDecisionTests()
    {
        var integer = f.Built.Type("Int32");
        holder = new ClassType("Holder<>", "Probe", new Scope(null), null, null) { Modifiers = DeclarationFragments.Public };
        holder.TypeParametersList.Add(new TypeParameter("N", 0, holder.Scope, holder) { IsDependent = true, Domain = integer });
        TypeParameterDomainResolver.ProjectValues(holder);
        _ = Static(holder, "Read", integer);
        var get = Static(holder, "Get", integer);
        get.TypeParametersList.Add(new TypeParameter("U", 0, get.Scope!, null));
        holder.PropertiesList.Add(new Property("Callback", new FunctionType([], integer), DeclarationFragments.Public with { IsStatic = true })
        {
            DeclaringType = holder,
        });

        inner = new ClassType("Inner", "Probe", new Scope(holder.Scope), holder, null) { Modifiers = DeclarationFragments.Public };
        _ = Static(inner, "Twice", integer);
        holder.NestedTypes.Add(inner);
        f.Register(holder);

        alias = new TypeAlias("Alias<>", "Probe", new Scope(null), null, null!);
        var projected = new TypeParameter("M", 0, alias.Scope, alias) { IsDependent = true, Domain = integer };
        alias.TypeParametersList.Add(projected);
        alias.AliasedType = new ConstructedType(holder, [projected]);
        TypeParameterDomainResolver.ProjectValues(alias);
        f.Register(alias);

        _ = f.Local("n", integer);
    }

    /// <summary>
    /// A member access and a call own the captures of the closing they are reached through; a nested
    /// type cannot, so a static reached through a nested type of a runtime closing, `Holder&lt;n&gt;.Inner.Twice()`,
    /// is MIST0487 naming the value (runtime-dependent-values design, "The frontend refuses or cannot
    /// write these forms"). The nested type's position is the error, and the refusal is the only report:
    /// the static written after it adds none.
    /// </summary>
    [Fact]
    public void AStaticThroughANestedTypeOfARuntimeClosingIsRefusedForTheValueItNames()
    {
        var primary = Access("n", "Inner");
        var bound = f.Bind(primary, new MethodCallSuffixPostfixSuffixNode { Name = BindingFragments.Token("Twice") });

        var nested = Assert.IsType<ErrorExpression>(Assert.IsType<MemberAccessExpression>(Assert.IsType<InvocationExpression>(bound).Receiver).Receiver);
        Assert.Same(primary, nested.Node);
        _ = Assert.IsType<ErrorType>(bound.Type);
        var refusal = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Same(ProgramModelDiagnostics.SlotValueOutsideBody, refusal.Descriptor);
        Assert.Contains("'n'", refusal.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// The refusal is about the capture, not the nested type: through a literal closing the same
    /// static binds (the design's "The static member works through a literal").
    /// </summary>
    [Fact]
    public void AStaticThroughANestedTypeOfALiteralClosingBinds()
    {
        var bound = Assert.IsType<InvocationExpression>(
            f.Bind(Access("3", "Inner"), new MethodCallSuffixPostfixSuffixNode { Name = BindingFragments.Token("Twice") }));

        Assert.Equal("Twice", bound.Method?.Name);
        Assert.Same(inner, Assert.IsType<ConstructedType>(
            Assert.IsType<TypeReferenceExpression>(Assert.IsType<MemberAccessExpression>(bound.Receiver).Receiver).ReferencedType).Definition);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    /// <summary>
    /// A call through a closed type with stated method arguments, `Holder&lt;n&gt;.Get&lt;int&gt;()`, owns the
    /// capture of the closing as the call without stated arguments does: the invocation carries it, and its
    /// value is the slot argument of the receiver it is called on.
    /// </summary>
    [Fact]
    public void AStatedCallThroughARuntimeClosingOwnsTheClosingsCapture()
    {
        var call = BindingFragments.At<GenericTypeMethodCallExpressionPrimaryNode>();
        call.Type = BindingFragments.Name("Holder");
        call.TypeArgs = Value("n");
        call.Member = BindingFragments.Token("Get");
        call.MethodTypeArgs = BindingFragments.TypeArguments("Int32");

        var bound = Assert.IsType<InvocationExpression>(f.Bind(call));

        Assert.Equal("Get", bound.Method?.Name);
        var capture = Assert.Single(bound.Captures);
        Assert.Equal("n", Assert.IsType<LocalReferenceExpression>(capture.Initializer).Local.Name);
        Assert.Same(capture.Value, SlotOf(Assert.IsType<MemberAccessExpression>(bound.Receiver).Receiver));
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    /// <summary>
    /// Only a method group hands its captures to the call it is the callee of. A function-valued static
    /// called through a runtime closing, `Holder&lt;n&gt;.Callback()`, is a member access read and then
    /// invoked: the read owns the capture and the invocation does not own it a second time.
    /// </summary>
    [Fact]
    public void AFunctionValuedStaticCalledThroughARuntimeClosingKeepsTheCaptureOnItsRead()
    {
        var bound = Assert.IsType<InvocationExpression>(f.Bind(Access("n", "Callback"), new InvocationSuffixPostfixSuffixNode()));

        var read = Assert.IsType<MemberAccessExpression>(bound.Receiver);
        var capture = Assert.Single(read.Captures);
        Assert.Equal("n", Assert.IsType<LocalReferenceExpression>(capture.Initializer).Local.Name);
        Assert.Same(capture.Value, SlotOf(read.Receiver));
        Assert.Empty(bound.Captures);
        Assert.Same(f.Built.Type("Int32"), bound.Type);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    /// <summary>
    /// An alias's own projection read through a runtime closing, `Alias&lt;n&gt;.M`, is the value the use
    /// supplies; the read owns the capture of that closing, whose value is what the alias's closing holds.
    /// </summary>
    [Fact]
    public void AnAliasProjectionReadThroughARuntimeClosingOwnsTheCapture()
    {
        var access = Assert.IsType<MemberAccessExpression>(f.Bind(Access("n", "M", type: "Alias")));

        var found = Assert.IsType<PropertyResult>(access.Member);
        Assert.Same(alias.TypeParametersList[0], found.Property.ProjectedParameter);
        var capture = Assert.Single(access.Captures);
        Assert.Equal("n", Assert.IsType<LocalReferenceExpression>(capture.Initializer).Local.Name);
        Assert.Same(capture.Value, Assert.Single(Assert.Single(found.BaseConstructions).TypeArguments));
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    /// <summary>
    /// Expanding an alias records the alias's own closing, so naming a static through it records that
    /// closing once rather than a second time for the use.
    /// </summary>
    [Fact]
    public void AnAliasNamedForAStaticRecordsItsClosingOnce()
    {
        _ = f.Bind(Access("3", "Read", type: "Alias"), new InvocationSuffixPostfixSuffixNode());

        var closing = Assert.Single(f.Built.Model.ConstructorConstraintClosures.Closings);
        Assert.Same(alias.TypeParametersList[0], closing.Parameter);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    /// <summary>
    /// A static method group named as a value owns the capture of the closing it is reached through, as a call
    /// through it does (runtime-dependent-values Requirement 1.2).
    /// </summary>
    [Fact]
    public void AMethodGroupThroughARuntimeClosingOwnsTheClosingsCapture()
    {
        using var target = f.Binding.PushTargetType(new FunctionType([], f.Built.Type("Int32")));

        var reference = Assert.IsType<FunctionReferenceExpression>(f.Bind(Access("n", "Read")));

        Assert.Equal("Read", reference.Method.Name);
        var capture = Assert.Single(reference.Captures);
        Assert.Equal("n", Assert.IsType<LocalReferenceExpression>(capture.Initializer).Local.Name);
        Assert.Same(capture.Value, SlotOf(Assert.IsType<TypeReferenceExpression>(reference.Receiver)));
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void ACallThroughARuntimeClosingOwnsTheCaptureOnce()
    {
        var bound = Assert.IsType<InvocationExpression>(f.Bind(Access("n", "Read"), new InvocationSuffixPostfixSuffixNode()));

        _ = Assert.Single(bound.Captures);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    private static GenericTypeMemberAccessExpressionPrimaryNode Access(string value, string member, string type = "Holder")
    {
        var primary = BindingFragments.At<GenericTypeMemberAccessExpressionPrimaryNode>();
        primary.Type = BindingFragments.Name(type);
        primary.TypeArgs = Value(value);
        primary.Member = BindingFragments.Token(member);
        return primary;
    }

    private static TypeArgumentListNode Value(string value)
    {
        if(!char.IsDigit(value[0]))
        {
            return BindingFragments.TypeArguments(value);
        }

        var literal = BindingFragments.At<IntegerLiteralTypeArgumentTypeArgumentNode>();
        literal.Literal = BindingFragments.Token(value);
        return new TypeArgumentListNode { TypeArgument = literal, TypeArguments = [] };
    }

    private static IMistType SlotOf(Expression receiver)
    {
        return Assert.Single(Assert.IsType<ConstructedType>(Assert.IsType<TypeReferenceExpression>(receiver).ReferencedType).TypeArguments);
    }

    private static Method Static(MemberType owner, string name, IMistType returns)
    {
        var method = new Method(name, returns, [], DeclarationFragments.Public with { IsStatic = true })
        {
            DeclaringType = owner,
            Scope = new MethodScope(owner.Scope),
        };
        owner.MethodsList.Add(method);
        return method;
    }
}