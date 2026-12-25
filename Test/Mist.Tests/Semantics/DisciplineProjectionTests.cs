using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class DisciplineProjectionTests
{
    [Theory]
    [InlineData(OwnershipKind.Borrowed, true)]
    [InlineData(OwnershipKind.ReadonlyRef, false)]
    [InlineData(OwnershipKind.Frozen, false)]
    public void OnlyAnExclusiveArrayElementCanYieldItsExistingLoan(OwnershipKind mode, bool exclusive)
    {
        var f = new OwnedSlotFragments();
        var element = QualifiedType.Create(f.Ticket, mode);
        var type = new ConstructedType(f.Model.Type("Array<,>"), [element, new LiftedType(f.Int32, 1)]);
        var slot = new IndexExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(type), HandBuiltModel.Literal(f.Int32, 0), element);

        Assert.Same(exclusive ? element : null, BorrowedElements.DisplacedLoan(slot));
    }

    [Theory]
    [InlineData(OwnershipKind.ReadonlyRef)]
    [InlineData(OwnershipKind.Frozen)]
    public void AUnionSelectsOnlyTheUniqueQualificationForTheIncomingReferent(OwnershipKind mode)
    {
        var page = HandBuiltModel.Class("Page");
        var ticket = HandBuiltModel.Class("Ticket");
        var first = QualifiedType.Create(page, OwnershipKind.Borrowed);
        var second = QualifiedType.Create(ticket, mode);
        var storage = new UnionType([first, second]);
        Assert.Same(first, BorrowedElements.SelectLease(storage, HandBuiltModel.Literal(page)));
        Assert.Same(second, BorrowedElements.SelectLease(storage, HandBuiltModel.Literal(ticket)));
        Assert.Null(BorrowedElements.SelectLease(storage));
        Assert.Null(BorrowedElements.SelectLease(storage, HandBuiltModel.Literal(HandBuiltModel.Class("Other"))));
        var ambiguous = new UnionType([first, QualifiedType.Create(page, mode)]);
        Assert.Null(BorrowedElements.SelectLease(ambiguous, HandBuiltModel.Literal(page)));
    }

    [Theory]
    [InlineData(true, OwnershipKind.Owned)]
    [InlineData(false, OwnershipKind.Unrestricted)]
    public void AnUndisciplinedStructSelectsItsDeclaredStorage(bool owned, OwnershipKind mode)
    {
        var list = new ClassType("List<>", "Demo", new Scope(null), null, null);
        var variant = new ClassType("Variant<>", "Demo", list.Scope, null, null) { ProjectionSource = list, ProjectionMode = mode, IsUndisciplinedProjection = true };
        list.TypeParametersList.Add(new TypeParameter("T", 0, list.Scope, list) { ProjectedOwnership = OwnershipKind.Owned });
        list.UndisciplinedProjections.Add(mode, variant);
        var element = new StructType("Value", "Demo", list.Scope, null, null);
        element.Modifiers = element.Modifiers with { IsOwned = owned };

        Assert.Same(variant, ClassType.Project(list, [element]).Definition);
    }

    [Theory]
    [InlineData(SubstructuralDiscipline.Relevant, true)]
    [InlineData(SubstructuralDiscipline.Linear, false)]
    [InlineData(SubstructuralDiscipline.Affine, false)]
    public void OnlyAPlainRelevantArgumentSelectsSharedStorage(SubstructuralDiscipline discipline, bool shared)
    {
        var list = new ClassType("List<>", "Demo", new Scope(null), null, null);
        var variant = new ClassType("ListʹUnrestricted<>", "Demo", list.Scope, null, null) { ProjectionSource = list, ProjectionMode = OwnershipKind.Unrestricted };
        var slot = new TypeParameter("T", 0, list.Scope, list) { ProjectedOwnership = OwnershipKind.Owned };
        list.TypeParametersList.Add(slot);
        list.StorageProjections.Add(OwnershipKind.Unrestricted, variant);
        var item = new ClassType("Item", "Demo", list.Scope, null, null);
        item.Modifiers = item.Modifiers with { Discipline = discipline };

        var types = new TypeInterner();
        var direct = types.GetOrCreateConstructedType(list, [item]);
        var forwarded = TypeSubstitution.Empty.With(slot, item).Apply(new ConstructedType(list, [slot]), types);
        Assert.Same(shared ? variant : list, direct.Definition);
        Assert.True(TypeIdentity.Same(direct, forwarded));
        Assert.Equal("List<Item>", TypeDisplay.Mist(direct));
        Assert.Equal("List", TypeDisplay.Mist(variant));
    }

    [Fact]
    public void AClosedCloneKeepsTheDisciplineArgumentOfItsSource()
    {
        var source = new ClassType("Box<>", "Demo", new Scope(null), null, null);
        source.TypeParametersList.Add(new TypeParameter("T", 0, source.Scope, source) { ProjectedOwnership = OwnershipKind.Owned });
        var copy = new ClassType("Copy<>", "Demo", new Scope(null), null, null);
        var slot = new TypeParameter("U", 0, copy.Scope, copy);
        copy.TypeParametersList.Add(slot);
        ConcreteTypeBuilder.BindCloneDiscipline(copy, new ConstructedType(source, [slot]));
        var page = new ClassType("Page", "Demo", new Scope(null), null, null);

        Assert.Same(slot, ClassType.DisciplineArgument(copy));
        Assert.Same(page, ClassType.DisciplineArgument(new ConstructedType(copy, [page])));
    }

    [Theory]
    [InlineData(true, OwnershipKind.Borrowed)]
    [InlineData(false, OwnershipKind.Borrowed)]
    [InlineData(true, OwnershipKind.Frozen)]
    [InlineData(false, OwnershipKind.Frozen)]
    [InlineData(true, OwnershipKind.ReadonlyRef)]
    [InlineData(false, OwnershipKind.ReadonlyRef)]
    public void AForwardedQualificationSelectsTheSameReceiverAsADirectClosing(bool intern, OwnershipKind mode)
    {
        var types = new TypeInterner();
        var owned = new ClassType("Box<>", "Demo", new Scope(null), null, null);
        var variant = new ClassType($"Box{mode}<>", "Demo", new Scope(null), null, null) { ProjectionSource = owned, ProjectionMode = mode };
        owned.StorageProjections.Add(mode, variant);
        var slot = new TypeParameter("T", 0, owned.Scope, owned) { ProjectedOwnership = OwnershipKind.Owned };
        owned.TypeParametersList.Add(slot);
        variant.TypeParametersList.Add(new TypeParameter("T", 0, variant.Scope, variant) { ProjectedOwnership = mode });
        var page = new ClassType("Page", "Demo", new Scope(null), null, null);
        var loan = types.GetOrCreateQualifiedType(page, mode);
        var open = new ConstructedType(owned, [slot]);
        var carried = TypeSubstitution.Empty.With(slot, loan).Apply(open, intern ? types : null);
        var direct = types.GetOrCreateConstructedType(owned, [loan]);

        Assert.Same(variant, direct.Definition);
        Assert.Same(page, Assert.Single(direct.TypeArguments));
        Assert.True(TypeIdentity.Same(direct, carried));
        Assert.False(TypeIdentity.Same(direct, types.GetOrCreateConstructedType(owned, [page])));
        var spelling = mode == OwnershipKind.ReadonlyRef ? "readonly ref" : mode.ToString().ToLowerInvariant();
        Assert.Equal($"Box<{spelling} Page>", TypeDisplay.Mist(carried));
    }
}