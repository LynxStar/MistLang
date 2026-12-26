using Mist.Common.Diagnostics;
using Mist.Common.Source;
using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Generators;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

// `Holder<n>.Member` over hand-built `class Holder<N:int>` and `type Alias<M:int> = Holder<M>`, with `n` an
// int local.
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
    /// type cannot, so its position is the error and the static written after it reports nothing more
    /// (runtime-dependent-values design, "The frontend refuses or cannot write these forms").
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
    /// The refusal is about the capture, not the nested type (the design's "The static member works
    /// through a literal").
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
    /// Only a method group hands its captures to the call it is the callee of; a function-valued static is
    /// read and then invoked.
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

    /// <summary>Runtime-dependent-values Requirement 1.2.</summary>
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

    [Fact]
    public void AnUnknownMemberIsReportedAtTheEndOfAConstructedReceiver()
    {
        var nested = new ClassType("Nested<>", "Probe", new Scope(holder.Scope), holder, null) { Modifiers = DeclarationFragments.Public };
        nested.TypeParametersList.Add(new TypeParameter("T", 0, nested.Scope, nested));
        holder.NestedTypes.Add(nested);
        var node = Access("3", "Missing");
        node.Nested = [new ConstructedTypeQualifierNode { Name = BindingFragments.Name("Nested"), TypeArgs = BindingFragments.TypeArguments("Int32") }];
        const string prefix = "Holder<3>.Nested<int>.";
        const string member = "Missing";
        node.Origin = new ParsedOrigin(new SourceText("member.mist", prefix + member));
        node.Span = new(0, prefix.Length + member.Length);
        node.Member = MistTypeGenerator.MakeToken(member, start: prefix.Length);

        _ = f.Bind(node);

        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Same(ProgramModelDiagnostics.UnresolvedMember, diagnostic.Descriptor);
        var range = Assert.IsType<SourceRange>(diagnostic.Location);
        Assert.Equal(node.Member.Span.Start, range.Offset);
        Assert.Equal(node.Member.Span.Length, range.Length);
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