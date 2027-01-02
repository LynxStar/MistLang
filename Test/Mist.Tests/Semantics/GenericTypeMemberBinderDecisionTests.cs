using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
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
        var syntax = ParsedSyntax.Postfix("Holder<n>.Inner.Twice()");
        var primary = syntax.Target;
        var bound = f.Bind(primary, [.. syntax.Suffix]);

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
        var syntax = ParsedSyntax.Postfix("Holder<3>.Inner.Twice()");
        var bound = Assert.IsType<InvocationExpression>(f.Bind(syntax.Target, [.. syntax.Suffix]));

        Assert.Equal("Twice", bound.Method?.Name);
        Assert.Same(inner, Assert.IsType<ConstructedType>(
            Assert.IsType<TypeReferenceExpression>(Assert.IsType<MemberAccessExpression>(bound.Receiver).Receiver).ReferencedType).Definition);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void AStatedCallThroughARuntimeClosingOwnsTheClosingsCapture()
    {
        var call = ParsedSyntax.Postfix("Holder<n>.Get<Int32>()").Target;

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
        var syntax = ParsedSyntax.Postfix("Holder<n>.Callback()");
        var bound = Assert.IsType<InvocationExpression>(f.Bind(syntax.Target, [.. syntax.Suffix]));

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
        var access = Assert.IsType<MemberAccessExpression>(f.Bind(ParsedSyntax.Postfix("Alias<n>.M").Target));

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
        var syntax = ParsedSyntax.Postfix("Alias<3>.Read()");
        _ = f.Bind(syntax.Target, [.. syntax.Suffix]);

        var closing = Assert.Single(f.Built.Model.ConstructorConstraintClosures.Closings);
        Assert.Same(alias.TypeParametersList[0], closing.Parameter);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    /// <summary>Runtime-dependent-values Requirement 1.2.</summary>
    [Fact]
    public void AMethodGroupThroughARuntimeClosingOwnsTheClosingsCapture()
    {
        using var target = f.Binding.PushTargetType(new FunctionType([], f.Built.Type("Int32")));

        var reference = Assert.IsType<FunctionReferenceExpression>(f.Bind(ParsedSyntax.Postfix("Holder<n>.Read").Target));

        Assert.Equal("Read", reference.Method.Name);
        var capture = Assert.Single(reference.Captures);
        Assert.Equal("n", Assert.IsType<LocalReferenceExpression>(capture.Initializer).Local.Name);
        Assert.Same(capture.Value, SlotOf(Assert.IsType<TypeReferenceExpression>(reference.Receiver)));
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void ACallThroughARuntimeClosingOwnsTheCaptureOnce()
    {
        var syntax = ParsedSyntax.Postfix("Holder<n>.Read()");
        var bound = Assert.IsType<InvocationExpression>(f.Bind(syntax.Target, [.. syntax.Suffix]));

        _ = Assert.Single(bound.Captures);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void ANestedCallOwnsBothCapturesInQualifierOrder()
    {
        var integer = f.Built.Type("Int32");
        var nested = new ClassType("Nested<>", "Probe", new Scope(holder.Scope), holder, null) { Modifiers = DeclarationFragments.Public };
        nested.TypeParametersList.Add(new TypeParameter("M", 0, nested.Scope, nested) { IsDependent = true, Domain = integer });
        TypeParameterDomainResolver.ProjectValues(nested);
        holder.NestedTypes.Add(nested);
        _ = Static(nested, "Read", integer);
        _ = f.Local("m", integer);
        var syntax = ParsedSyntax.Postfix("Holder<n>.Nested<m>.Read()");

        var call = Assert.IsType<InvocationExpression>(f.Bind(syntax.Target, [.. syntax.Suffix]));

        var access = Assert.IsType<MemberAccessExpression>(call.Receiver);
        var closing = Assert.IsType<ConstructedType>(Assert.IsType<TypeReferenceExpression>(access.Receiver).ReferencedType);
        Assert.Empty(access.Captures);
        Assert.Equal(["n", "m"], call.Captures.Select(capture => capture.Name));
        Assert.Same(call.Captures[0].Value, Assert.Single(closing.Enclosing!.TypeArguments));
        Assert.Same(call.Captures[1].Value, Assert.Single(closing.TypeArguments));
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void AnUnknownMemberIsReportedAtTheEndOfAConstructedReceiver()
    {
        var nested = new ClassType("Nested<>", "Probe", new Scope(holder.Scope), holder, null) { Modifiers = DeclarationFragments.Public };
        nested.TypeParametersList.Add(new TypeParameter("T", 0, nested.Scope, nested));
        holder.NestedTypes.Add(nested);
        var node = (GenericTypeMemberAccessExpressionPrimaryNode)ParsedSyntax.Parse(
            "Holder<3>.Nested<Int32>.Missing", MistParser.WithPositions.ParsePrimary, "member.mist");

        _ = f.Bind(node);

        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Same(ProgramModelDiagnostics.UnresolvedMember, diagnostic.Descriptor);
        var range = Assert.IsType<SourceRange>(diagnostic.Location);
        Assert.Equal(node.Member.Span.Start, range.Offset);
        Assert.Equal(node.Member.Span.Length, range.Length);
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

[Trait("Tier", "1")]
public sealed class GenericReceiverOwnershipTests
{
    [Theory]
    [InlineData(false, true, false, true)]
    [InlineData(true, true, false, false)]
    [InlineData(false, false, false, false)]
    [InlineData(false, true, true, false)]
    public void OnlyAnUnsupportedOwnerWithOutstandingCapturesReportsTheFirstName(
        bool alreadyFailed, bool hasCaptures, bool alreadyAttached, bool refused)
    {
        Expression member = alreadyFailed
            ? new ErrorExpression(HandBuiltModel.Node())
            : new TypeReferenceExpression(HandBuiltModel.Node(), HandBuiltModel.Class("Nested"));
        var owner = new Owner(hasCaptures);

        var read = GenericReceivers.Attach(new ReceiverRead(member, !alreadyAttached), true, owner);

        Assert.False(read.Pending);
        Assert.Same(refused ? owner.Error() : member, read.Member);
        Assert.Equal(refused ? [0] : Array.Empty<int>(), owner.Reports);
    }

    private sealed class Owner(bool hasCaptures) : IReceiverOwner
    {
        private readonly ErrorExpression error = new(HandBuiltModel.Node());
        public List<int> Reports { get; } = [];
        public bool HasCaptures => hasCaptures;

        public bool IsError(IFailureValue member)
        {
            return member is ErrorExpression;
        }

        public bool IsGroup(IFailureValue member)
        {
            return false;
        }

        public bool IsAccess(IFailureValue member)
        {
            return false;
        }

        public IFailureValue Error()
        {
            return error;
        }

        public IFailureValue AttachAccess(IFailureValue member)
        {
            throw new InvalidOperationException();
        }

        public IFailureValue AttachGroup(IFailureValue member)
        {
            throw new InvalidOperationException();
        }

        public void ReportOutsideBody(int index)
        {
            Reports.Add(index);
        }
    }
}