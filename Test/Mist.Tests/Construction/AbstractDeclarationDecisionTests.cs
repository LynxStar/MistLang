using Mist.Generated;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using Storm.Runtime;

namespace Mist.Tests.Construction;

[Trait("Tier", "1")]
public sealed class AbstractDeclarationDecisionTests
{
    [Fact]
    public void PreparationMarksIdentityBeforeReentryAndKeepsItsOrder()
    {
        var declaration = ParsedSyntax.Parse("packed abstract Shape { Int32 Read(); type Item; packed { type Hidden; } type Other; }",
            MistParser.WithPositions.ParseTypeDeclaration);
        var type = new AbstractType("Shape", "Probe", null, null, declaration);
        var plan = new AbstractDeclaration(ReferenceEqualityComparer.Instance);
        var site = new Site();
        site.OnBases = () => plan.Prepare(type, declaration, site);

        plan.Prepare(type, declaration, site);
        plan.Prepare(type, declaration, site);

        Assert.Equal(["bases", "modifiers", "attributes", "set modifiers", "whole region", "group region", "constraints", "slot Item", "slot Other"], site.Calls);
    }

    [Fact]
    public void AnAbsentBodyDoesNotReserveTheIdentityAndEachBuilderHasItsOwnSet()
    {
        var declaration = ParsedSyntax.Parse("abstract Shape { }", MistParser.WithPositions.ParseTypeDeclaration);
        var type = new AbstractType("Shape", "Probe", null, null, declaration);
        var other = new AbstractType("Shape", "Probe", null, null, declaration);
        var plan = new AbstractDeclaration(ReferenceEqualityComparer.Instance);
        var site = new Site();

        plan.Prepare(type, null, site);
        plan.Prepare(type, new TypeAliasTypeTypeDeclarationNode(), site);
        Assert.Empty(site.Calls);
        plan.Prepare(type, declaration, site);
        plan.Prepare(other, declaration, site);
        new AbstractDeclaration(ReferenceEqualityComparer.Instance).Prepare(type, declaration, site);

        Assert.Equal(3, site.Calls.Count(call => call == "bases"));
    }

    [Fact]
    public void APreparationFailureStillReservesTheIdentity()
    {
        var declaration = ParsedSyntax.Parse("abstract Shape { }", MistParser.WithPositions.ParseTypeDeclaration);
        var type = new AbstractType("Shape", "Probe", null, null, declaration);
        var plan = new AbstractDeclaration(ReferenceEqualityComparer.Instance);
        var site = new Site { OnBases = () => throw new InvalidOperationException("probe") };

        _ = Assert.Throws<InvalidOperationException>(() => plan.Prepare(type, declaration, site));
        plan.Prepare(type, declaration, site);

        Assert.Equal(["bases"], site.Calls);
    }

    [Theory]
    [InlineData("Int32 Read();", "method")]
    [InlineData("Int32 Value { get; }", "property")]
    [InlineData("Int32 this[Int32 index] { get; }", "indexer")]
    [InlineData("type Item;", null)]
    [InlineData("class Nested { }", null)]
    [InlineData("enum Nested { A }", null)]
    [InlineData("type Nested = new Int32;", null)]
    [InlineData("type Nested = Int32;", null)]
    [InlineData("packed { Int32 hidden; }", null)]
    [InlineData("_: 1;", null)]
    [InlineData("Int32 stored;", "refused")]
    [InlineData("Shape() { }", "refused")]
    [InlineData("implicit operator Int32(Shape value) { }", "refused")]
    [InlineData("Shape operator +(Shape left, Shape right) { }", "refused")]
    [InlineData("default { value = zero }", "refused")]
    public void EveryMemberIsRoutedOrSkippedWithoutVisitingItsContents(string text, string? expected)
    {
        var body = ParsedSyntax.Parse($"abstract Shape {{ {text} }}", MistParser.WithPositions.ParseTypeBodyDeclaration);
        var member = Assert.Single(body.Members);
        var site = new Site();

        AbstractDeclaration.Resolve(member, site);

        Assert.Equal(expected is null ? [] : new[] { expected }, site.Calls);
        if(expected == "refused")
        {
            Assert.Same(member, site.Refused);
        }
    }

    [Fact]
    public void AnUnknownMemberRetainsTheInvariantFailure()
    {
        var member = new UnknownMember();
        var site = new Site();

        var failure = Assert.Throws<InvalidOperationException>(() => AbstractDeclaration.Resolve(member, site));

        Assert.Equal("Unrecognized member declaration node: UnknownMember", failure.Message);
    }

    private sealed class UnknownMember : MemberDeclarationNode
    {
        public override IEnumerable<SyntaxNode> Children()
        {
            return [];
        }
    }

    private sealed class Site : IAbstractDeclarationSite
    {
        public List<string> Calls { get; } = [];
        public Action? OnBases { get; set; }
        public MemberDeclarationNode? Refused { get; private set; }

        public void ResolveBases()
        {
            Calls.Add("bases");
            OnBases?.Invoke();
        }

        public MemberModifiers ReadModifiers()
        {
            Calls.Add("modifiers");
            return new MemberModifiers { IsReadonly = true };
        }

        public void BindAttributes()
        {
            Calls.Add("attributes");
        }

        public void SetModifiers(MemberModifiers modifiers)
        {
            Assert.True(modifiers.IsReadonly);
            Calls.Add("set modifiers");
        }

        public void OpenRegion(PackedSpecifierNode packed, bool wholeType)
        {
            Calls.Add(wholeType ? "whole region" : "group region");
        }

        public void ResolveConstraints()
        {
            Calls.Add("constraints");
        }

        public void Slot(AssociatedTypeSlotDeclarationNode node)
        {
            Calls.Add($"slot {node.Name.Lexeme}");
        }

        public void Method(MethodDeclarationNode node)
        {
            Calls.Add("method");
        }

        public void Property(PropertyDeclarationNode node)
        {
            Calls.Add("property");
        }

        public void Indexer(IndexerDeclarationNode node)
        {
            Calls.Add("indexer");
        }

        public void Refuse(MemberDeclarationNode node)
        {
            Refused = node;
            Calls.Add("refused");
        }

        public void Unrecognized(MemberDeclarationNode node)
        {
            throw new InvalidOperationException($"Unrecognized member declaration node: {node.GetType().Name}");
        }
    }
}