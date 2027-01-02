using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

public sealed class IdentifierExpressionTests
{
    [Theory]
    [Trait("Tier", "1")]
    [InlineData("Item0", false, true)]
    [InlineData("Item9", true, false)]
    [InlineData("", false, false)]
    [InlineData("Item/", false, false)]
    [InlineData("Item:", false, false)]
    public void OnlyAMissingNameEndingInAnAsciiDigitCanProbeTheReceiver(string name, bool resolved, bool probe)
    {
        LookupResult answer = resolved ? new NamespaceResult(name) : new NotFoundResult();

        Assert.Equal(probe, IdentifierExpressions.MayProject(answer, name));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void ACopySeesTheInheritedTypeAndOnlyReplacesItForADistinctResult(bool hasSlot, bool returnsDeclaration)
    {
        var declared = HandBuiltModel.Class("T");
        var inherited = HandBuiltModel.Class("U");
        var seen = returnsDeclaration ? declared : HandBuiltModel.Class("T");
        var site = new Closing(inherited, seen, hasSlot);
        var basis = new ConstructedType(HandBuiltModel.Class("Base<>"), [inherited]);

        var reached = IdentifierExpressions.Reached(declared, [basis], site);

        Assert.Same(hasSlot && !returnsDeclaration ? seen : inherited, reached);
        Assert.Same(hasSlot ? inherited : null, site.CopiedSubject);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ABareProjectionUsesTheOpenSelfAndTheMethodsReceiverTier()
    {
        var f = new BindingFragments();
        var owner = HandBuiltModel.Struct("Bundle<>");
        var pack = new TypeParameter("Ts", 0, owner.Scope, owner) { PackKind = TypePackKind.Unbracketed };
        owner.TypeParametersList.Add(pack);
        var aggregate = new Field("Item", new TupleType([new SpreadType(pack)]), default,
            new MemberModifiers { Accessibility = Accessibility.Public });
        owner.FieldsList.Add(aggregate);
        var method = BindingFragments.Member(owner, "Read", f.Built.Type("Void"));
        method.DeclaredThisTier = ThisTier.Borrowed;
        var context = new BindingContext(new BodyScope(owner.Scope), null) { EnclosingMethod = method };
        var node = ParsedSyntax.Identifier("Item1");

        var access = Assert.IsType<MemberAccessExpression>(IdentifierBinder.BindIdentifier(node, context, f.Builder));

        var receiver = Assert.IsType<ThisExpression>(access.Receiver);
        Assert.Same(node, receiver.Node);
        Assert.Equal(ThisTier.Borrowed, receiver.DeclaredTier);
        Assert.Same(owner, Assert.IsType<ConstructedType>(receiver.Type).Definition);
        Assert.Same(aggregate, Assert.IsType<FieldResult>(access.Member).Field.StorageSource);
        Assert.Same(pack.ElementAt(0), access.Type);
        Assert.Empty(f.Diagnostics.Admitted);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AGroupProbeDoesNotReportOrSearchForAProjectionBeforeTheNameIsBound()
    {
        var f = new BindingFragments();
        var owner = HandBuiltModel.Class("Surface");
        var frame = new WithholdingFrame(new SymbolValue("Surface.Item1", "Item1"), new EnumValue("UnresolvableConstraint"));
        owner.WithheldMembers.Add(frame);
        var scope = new AnswerScope(new NotFoundResult(), owner.Scope);
        var context = new BindingContext(new BodyScope(scope), null);
        var node = ParsedSyntax.Identifier("Item1");

        Assert.Null(IdentifierBinder.BindGroup(node, "Item1", context, f.Builder));
        Assert.Empty(f.Diagnostics.Admitted);
        Assert.Equal(["Item1"], scope.Names);
        var error = Assert.IsType<ErrorExpression>(IdentifierBinder.BindIdentifier(node, context, f.Builder));

        Assert.Equal(["Item1", "Item1", LookupRequest.ReceiverName], scope.Names);
        Assert.Same(node, error.Node);
        var finding = Assert.Single(f.Diagnostics.Admitted);
        Assert.Same(ProgramModelDiagnostics.UnresolvedIdentifier, finding.Descriptor);
        Assert.Same(frame, Assert.Single(finding.Frames));
        Assert.Equal(DiagnosticHelper.ResolveLocation(node).Location, finding.Location);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AmbiguityReportsBothCandidatesOnceAtTheIdentifier()
    {
        var f = new BindingFragments();
        var node = ParsedSyntax.Identifier("value");
        var answer = new AmbiguousResult([new TypeResult(HandBuiltModel.Class("Left")), new TypeResult(HandBuiltModel.Class("Right"))], 0);
        var context = new BindingContext(new BodyScope(new AnswerScope(answer)), null);

        _ = Assert.IsType<ErrorExpression>(IdentifierBinder.BindIdentifier(node, context, f.Builder));

        var finding = Assert.Single(f.Diagnostics.Admitted);
        Assert.Same(ProgramModelDiagnostics.AmbiguousIdentifier, finding.Descriptor);
        Assert.Contains("type 'Probe.Left'", finding.Message);
        Assert.Contains("type 'Probe.Right'", finding.Message);
        Assert.Equal(DiagnosticHelper.ResolveLocation(node).Location, finding.Location);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AnEmptyGroupStaysSilentInBothForms()
    {
        var f = new BindingFragments();
        var node = ParsedSyntax.Identifier("Empty");
        var context = new BindingContext(new BodyScope(new AnswerScope(new MethodGroupResult([]))), null);

        Assert.Null(IdentifierBinder.BindGroup(node, "Empty", context, f.Builder));
        _ = Assert.IsType<UnresolvedExpression>(IdentifierBinder.BindIdentifier(node, context, f.Builder));
        Assert.Empty(f.Diagnostics.Admitted);
    }

    private sealed class AnswerScope(LookupResult answer, Scope? parent = null) : Scope(parent)
    {
        public List<string> Names { get; } = [];

        protected override LookupResult LookupSelf(LookupRequest request)
        {
            Names.Add(request.Name);
            return answer;
        }
    }

    private sealed class Closing(IMistType inherited, IMistType seen, bool hasSlot) : IIdentifierClosing
    {
        private readonly TypeParameter first = new("T", 0, new Scope(null), null);
        private readonly TypeParameter second = new("U", 1, new Scope(null), null);

        public IMistType? CopiedSubject { get; private set; }

        public IMistType ApplyPath(IMistType declared, IReadOnlyList<IConstructedType>? path)
        {
            return inherited;
        }

        public IReadOnlyList<ITypeParameter> Conditions()
        {
            return [first, second];
        }

        public bool IsCopied(ITypeParameter condition)
        {
            Assert.Same(first, condition);
            return true;
        }

        public ITypeParameter? EnclosingParameter(ITypeParameter condition)
        {
            return hasSlot ? second : null;
        }

        public IMistType ApplyCopy(IMistType subject, ITypeParameter slot, ITypeParameter copy)
        {
            Assert.Same(second, slot);
            Assert.Same(first, copy);
            CopiedSubject = subject;
            return seen;
        }
    }
}