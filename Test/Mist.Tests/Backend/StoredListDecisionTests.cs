using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class StoredListDecisionTests
{
    private readonly LifetimeFragments f = new();
    private readonly ClassType source = new("List<>", "Standard", null, null, null) { StoredByTarget = true };

    public StoredListDecisionTests()
    {
        BodyEmitter.ResetTemporaries();
        _ = Slot(source);
    }

    [Theory]
    [InlineData(OwnershipKind.Owned, false)]
    [InlineData(OwnershipKind.Owned, true)]
    [InlineData(OwnershipKind.Unrestricted, false)]
    [InlineData(OwnershipKind.Unrestricted, true)]
    [InlineData(OwnershipKind.Borrowed, false)]
    [InlineData(OwnershipKind.Frozen, false)]
    [InlineData(OwnershipKind.ReadonlyRef, false)]
    public void EveryProjectionIsWrittenAsTheClrListOfItsElement(OwnershipKind mode, bool undisciplined)
    {
        var list = Of(Projection(mode, undisciplined), f.Token);

        Assert.True(StoredLists.Is(list));
        Assert.Equal("System.Collections.Generic.List<Token>", TypeNameEmitter.Emit(list));
    }

    [Theory]
    [InlineData("Clear")]
    [InlineData("Remove")]
    [InlineData("RemoveAt")]
    [InlineData("Insert")]
    public void AMemberThatEndsAnElementTakesTheReleaseAListOfLinearElementsOwes(string member)
    {
        Assert.Equal("static __e1 => { __e1.Drop(); }", StoredLists.Ending(Member(source, member), Of(source, f.Token))?.Release);
    }

    [Theory]
    [InlineData("Clear", true)]
    [InlineData("Insert", false)]
    [InlineData("Add", false)]
    public void ARelevantElementIsReleasedOnlyWhereTheListGivesItUp(string member, bool releases)
    {
        var shared = Projection(OwnershipKind.Unrestricted, undisciplined: false);

        Assert.Equal(releases, StoredLists.Ending(Member(shared, member), Of(shared, f.Shared)) is not null);
    }

    [Fact]
    public void NothingIsReleasedForLoansAffineOrOrdinaryElementsOrAnotherTypeOfThatName()
    {
        var other = new ClassType("List<>", "Probe", null, null, null);
        _ = Slot(other);
        var ordinary = Projection(OwnershipKind.Unrestricted, undisciplined: true);
        (ClassType List, IMistType Element)[] owingNothing =
        [
            (Projection(OwnershipKind.Borrowed, false), f.Token), (Projection(OwnershipKind.Frozen, false), f.Token),
            (Projection(OwnershipKind.ReadonlyRef, false), f.Token), (source, f.Once), (ordinary, f.Plain), (other, f.Token),
        ];

        Assert.All(owingNothing, list => Assert.Null(StoredLists.Ending(Member(list.List, "Clear"), Of(list.List, list.Element))));
        Assert.False(StoredLists.Is(Of(other, f.Token)));
    }

    [Fact]
    public void AListThatEndsSuppliesItsElementReleaseToTheListCleanup()
    {
        Assert.Equal("MistList.End(xs, __e1 => { __e1.Drop(); })", DropInsertion.ScopeExitChain("xs", Of(source, f.Token)));
        Assert.Null(DropInsertion.ExitAction(Of(Projection(OwnershipKind.Borrowed, false), f.Token)));
    }

    [Theory]
    [InlineData(false, OwnershipKind.Owned, true)]
    [InlineData(true, OwnershipKind.Owned, true)]
    [InlineData(false, OwnershipKind.Borrowed, false)]
    [InlineData(true, OwnershipKind.Borrowed, false)]
    public void InheritanceAndConstraintsKeepTheClosedBaseProjection(bool constrained, OwnershipKind mode, bool releases)
    {
        var list = Projection(mode, undisciplined: false);
        var shelf = new ClassType("Shelf<>", "Probe", null, null, null);
        shelf.BaseType = Of(list, Slot(shelf));
        var derived = Of(shelf, f.Token);
        var parameter = new TypeParameter("L", 0, new Scope(null), null);
        parameter.ConstraintsList.Add(new TypeConstraint(derived));
        var receiver = constrained ? (IMistType)parameter : derived;

        Assert.Equal(releases ? f.Token : null, StoredLists.OwnedElement(receiver));
        Assert.Equal(releases, StoredLists.Ending(Member(list, "Clear"), receiver) is not null);
    }

    [Fact]
    public void AParameterConstrainedDirectlyToAListReleasesItsElements()
    {
        var parameter = new TypeParameter("L", 0, new Scope(null), null);
        parameter.ConstraintsList.Add(new TypeConstraint(Of(source, f.Token)));

        Assert.Equal("static __e1 => { __e1.Drop(); }", StoredLists.Ending(Member(source, "RemoveAt"), parameter)?.Release);
    }

    [Fact]
    public void AListSubclassHoldingItsOwnTypeHasADropEntryPoint()
    {
        var branch = new ClassType("Branch", "Probe", null, null, null)
        {
            Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant },
        };
        branch.BaseType = Of(Projection(OwnershipKind.Unrestricted, undisciplined: false), branch);

        Assert.True(DropInsertion.SynthesizesDrop(branch));
    }

    [Theory]
    [InlineData(true, ".Set(0, value, static __e1 => { __e1.Drop(); })")]
    [InlineData(false, null)]
    public void AReplacedElementIsReleasedByTheStoreThatDisplacesIt(bool relevant, string? expected)
    {
        var list = relevant ? Projection(OwnershipKind.Unrestricted, undisciplined: false) : Projection(OwnershipKind.Unrestricted, undisciplined: true);
        var element = relevant ? f.Shared : f.Plain;
        var receiver = LifetimeFragments.Ref(f.Local("xs", Of(list, element)));
        var target = new IndexExpression(HandBuiltModel.Node(), receiver, HandBuiltModel.Literal(f.Int32, 0L), element)
        {
            Indexer = new Indexer(element, [new Parameter("index", f.Int32)], new MemberModifiers()) { DeclaringType = list },
        };

        Assert.Equal(expected, StoredLists.Store(target, "0", "value"));
    }

    private ClassType Projection(OwnershipKind mode, bool undisciplined)
    {
        var projection = new ClassType("List<>", "Standard", null, null, null)
        {
            ProjectionSource = source,
            ProjectionMode = mode,
            IsUndisciplinedProjection = undisciplined,
        };
        _ = Slot(projection);
        return projection;
    }

    private static TypeParameter Slot(ClassType list)
    {
        var slot = new TypeParameter("T", 0, new Scope(null), list) { ProjectedOwnership = list.ProjectionMode };
        list.TypeParametersList.Add(slot);
        return slot;
    }

    private static ConstructedType Of(ClassType list, IMistType element)
    {
        return new ConstructedType(list, [element]);
    }

    private Method Member(ClassType list, string name)
    {
        return new Method(name, f.Void, [], default) { DeclaringType = list };
    }
}