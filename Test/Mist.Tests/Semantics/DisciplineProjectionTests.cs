using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Model;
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
    [InlineData(true)]
    [InlineData(false)]
    public void CopyableStorageFollowsTheWrittenQualificationThroughSubstitution(bool intern)
    {
        var list = HandBuiltModel.Class("List<>");
        var slot = new TypeParameter("T", 0, list.Scope, list) { ProjectedOwnership = OwnershipKind.Owned };
        list.TypeParametersList.Add(slot);
        var ordinary = HandBuiltModel.Class("Ordinary<>");
        var owned = HandBuiltModel.OwnedClass("Owned<>");
        list.UndisciplinedProjections.Add(OwnershipKind.Unrestricted, ordinary);
        list.UndisciplinedProjections.Add(OwnershipKind.Owned, owned);
        var element = HandBuiltModel.OwnedStruct("Value");
        var types = new TypeInterner();
        var explicitOwner = types.GetOrCreateQualifiedType(element, OwnershipKind.Owned);
        var open = new ConstructedType(list, [slot]);
        var plain = TypeSubstitution.Empty.With(slot, element).Apply(open, intern ? types : null);
        var qualified = TypeSubstitution.Empty.With(slot, explicitOwner).Apply(open, intern ? types : null);

        Assert.Same(ordinary, Assert.IsType<ConstructedType>(plain).Definition);
        Assert.Same(owned, Assert.IsType<ConstructedType>(qualified).Definition);
        Assert.True(TypeIdentity.Same(plain, types.GetOrCreateConstructedType(list, [element])));
        Assert.True(TypeIdentity.Same(qualified, types.GetOrCreateConstructedType(list, [explicitOwner])));
        Assert.False(TypeIdentity.Same(plain, qualified));
        Assert.Same(ordinary, ClassType.Project(list, [HandBuiltModel.Struct("Plain")]).Definition);
        Assert.Same(owned, ClassType.Project(list, [HandBuiltModel.OwnedClass("Engine")]).Definition);
    }

    [Fact]
    public void AClassOwnedByItsExplicitBoundSelectsOwnedStorage()
    {
        var (list, _) = OrdinaryList();
        var owner = HandBuiltModel.OwnedClass("Owned<>");
        list.UndisciplinedProjections.Add(OwnershipKind.Owned, owner);
        var bounded = HandBuiltModel.OwnedClass("Box<>");
        bounded.TypeParametersList.Add(new TypeParameter("T", 0, bounded.Scope, bounded) { ProjectedOwnership = OwnershipKind.Owned });

        Assert.Same(owner, ClassType.Project(list, [new ConstructedType(bounded, [HandBuiltModel.OwnedStruct("Number")])]).Definition);
    }

    [Fact]
    public void OrdinaryArgumentsComposeThroughOpenAndNestedStorage()
    {
        var (list, ordinary) = OrdinaryList();
        var number = HandBuiltModel.OwnedStruct("Number");
        var text = HandBuiltModel.Class("Text");
        var parameter = new TypeParameter("U", 0, new Scope(null), null);
        var optional = new UnionType([parameter, new HandBuiltModel().Type("Void")]);
        var inner = new ConstructedType(ordinary, [number]);

        Assert.Same(ordinary, ClassType.Project(list, [new FunctionType([number], number)]).Definition);
        Assert.Same(ordinary, ClassType.Project(list, [new UnionType([number, text])]).Definition);
        Assert.Same(ordinary, ClassType.Project(list, [new TupleType([number, text])]).Definition);
        Assert.Same(ordinary, ClassType.Project(list, [inner]).Definition);
        Assert.Same(ordinary, ClassType.Project(list, [optional]).Definition);
        Assert.Same(ordinary, ClassType.Project(list, [ordinary.DisciplineSlot!]).Definition);
        var types = new TypeInterner();
        var open = types.GetOrCreateConstructedType(list, [parameter]);
        Assert.Same(ordinary, open.Definition);
        var closed = TypeSubstitution.Empty.With(parameter, inner).Apply(open, types);
        Assert.True(TypeIdentity.Same(closed, types.GetOrCreateConstructedType(list, [inner])));
    }

    [Theory]
    [InlineData(OwnershipKind.Owned)]
    [InlineData(OwnershipKind.Borrowed)]
    [InlineData(OwnershipKind.Frozen)]
    [InlineData(OwnershipKind.ReadonlyRef)]
    public void CompositeStorageCannotEraseAQualification(OwnershipKind mode)
    {
        var (list, ordinary) = OrdinaryList();
        var qualified = QualifiedType.Create(HandBuiltModel.OwnedClass("Engine"), mode);
        var optional = new UnionType([qualified, new HandBuiltModel().Type("Void")]);
        var tuple = new TupleType([HandBuiltModel.Struct("Count"), optional]);
        Assert.NotSame(ordinary, ClassType.Project(list, [optional]).Definition);
        Assert.NotSame(ordinary, ClassType.Project(list, [tuple]).Definition);
    }

    [Theory]
    [InlineData(TypeParameterConstraintKind.Linear)]
    [InlineData(TypeParameterConstraintKind.Affine)]
    [InlineData(TypeParameterConstraintKind.Relevant)]
    [InlineData(TypeParameterConstraintKind.Owned)]
    public void AnOpenStorageObligationPrecludesTheOrdinaryProjection(TypeParameterConstraintKind constraint)
    {
        var (list, ordinary) = OrdinaryList();
        var parameter = new TypeParameter("U", 0, new Scope(null), null);
        parameter.ConstraintsList.Add(new KeywordConstraint(constraint));

        Assert.NotSame(ordinary, ClassType.Project(list, [parameter]).Definition);
        Assert.NotSame(ordinary, ClassType.Project(list, [list.DisciplineSlot!]).Definition);
    }

    private static (ClassType List, ClassType Ordinary) OrdinaryList()
    {
        var list = HandBuiltModel.Class("List<>");
        list.TypeParametersList.Add(new TypeParameter("T", 0, list.Scope, list) { ProjectedOwnership = OwnershipKind.Owned });
        var ordinary = new ClassType("Ordinary<>", "Demo", null, null, null)
        {
            ProjectionSource = list,
            IsUndisciplinedProjection = true,
            ProjectionMode = OwnershipKind.Unrestricted,
        };
        ordinary.TypeParametersList.Add(new TypeParameter("T", 0, ordinary.Scope, ordinary) { ProjectedOwnership = OwnershipKind.Unrestricted });
        list.UndisciplinedProjections.Add(OwnershipKind.Unrestricted, ordinary);
        return (list, ordinary);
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