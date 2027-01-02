using System.Collections.Immutable;
using Mist.Generated;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

[Trait("Tier", "1")]
public sealed class TypeSlotPlanTests
{
    [Theory]
    [InlineData("type Item;", "Item", false, 0)]
    [InlineData("type Item<T, U> : T where U : class;", "Item<,>", true, 1)]
    public void ASlotIsPublishedOnlyAfterItsParametersBoundsAndWhereClauses(string text, string name, bool bound, int clauses)
    {
        var node = ParsedSyntax.Parse(text, MistParser.WithPositions.ParseAssociatedTypeSlotDeclaration);
        var site = new Site();

        TypeSlotDeclaration.Resolve(node, site);

        Assert.Equal(bound ? new[] { "create", "populate", "bound", "where", "publish" } : ["create", "populate", "where", "publish"], site.Calls);
        var slot = Assert.Single(site.Declared);
        Assert.Same(site.Created, slot);
        Assert.Equal(name, slot.Name);
        Assert.Equal(0, slot.Ordinal);
        Assert.Same(node.TypeParams, site.Parameters);
        Assert.Same(node.ConstraintClause, site.Bound);
        Assert.Equal(clauses, site.Clauses.IsDefault ? 0 : site.Clauses.Length);
    }

    private sealed class Site : ITypeSlotDeclarationSite
    {
        public List<string> Calls { get; } = [];
        public List<ITypeSlot> Declared { get; } = [];
        public ITypeSlot? Created { get; private set; }
        public TypeParameterListNode? Parameters { get; private set; }
        public ConstraintListNode? Bound { get; private set; }
        public ImmutableArray<WhereClauseNode> Clauses { get; private set; }

        public IReadOnlyList<ITypeSlot> Slots()
        {
            return Declared;
        }

        public string StripArity(string name)
        {
            return MistType.StripArity(name);
        }

        public string ArityName(string name, int arity)
        {
            return name + "<" + new string(',', arity - 1) + ">";
        }

        public void RefuseModifiers(AssociatedTypeSlotDeclarationNode node)
        {
            Assert.Fail("Unexpected modifier refusal");
        }

        public void RefuseDuplicate(AssociatedTypeSlotDeclarationNode node, string name)
        {
            Assert.Fail("Unexpected duplicate refusal");
        }

        public ITypeSlot Create(string name, int ordinal)
        {
            Calls.Add("create");
            Created = new TypeSlot(name, ordinal, new MemberScope(null), null);
            return Created;
        }

        public void Populate(ITypeSlot slot, TypeParameterListNode? parameters)
        {
            AssertUnpublished(slot);
            Parameters = parameters;
            Calls.Add("populate");
        }

        public void ResolveBound(ITypeSlot slot, ConstraintListNode bound)
        {
            AssertUnpublished(slot);
            Bound = bound;
            Calls.Add("bound");
        }

        public void ResolveWhere(ITypeSlot slot, ImmutableArray<WhereClauseNode> clauses)
        {
            AssertUnpublished(slot);
            Clauses = clauses;
            Calls.Add("where");
        }

        public void Publish(ITypeSlot slot)
        {
            AssertUnpublished(slot);
            Calls.Add("publish");
            Declared.Add(slot);
        }

        private void AssertUnpublished(ITypeSlot slot)
        {
            Assert.Same(Created, slot);
            Assert.Empty(Declared);
        }
    }
}