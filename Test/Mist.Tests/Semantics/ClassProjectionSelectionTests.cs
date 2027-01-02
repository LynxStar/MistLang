using System.Reflection;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class ClassProjectionSelectionTests
{
    private readonly ClassType source = HandBuiltModel.Class("Box<,>");

    public ClassProjectionSelectionTests()
    {
        source.TypeParametersList.Add(new TypeParameter("K", 0, source.Scope, source));
        source.TypeParametersList.Add(new TypeParameter("T", 1, source.Scope, source) { ProjectedOwnership = OwnershipKind.Owned });
    }

    [Fact]
    public void TheSelectionComesFromTheBuildsTarget()
    {
        var target = typeof(ClassProjectionSelectionTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;

        Assert.All([typeof(ClassProjections), typeof(ClassProjection), typeof(IClassProjectionFacts)],
            type => Assert.Equal(target, type.Assembly.GetName().Name));
    }

    [Theory]
    [InlineData(OwnershipKind.Borrowed, false, true)]
    [InlineData(OwnershipKind.Borrowed, true, true)]
    [InlineData(OwnershipKind.Owned, false, false)]
    public void AQualificationIsStrippedFromACopyOfTheArguments(OwnershipKind mode, bool undisciplined, bool projected)
    {
        var page = undisciplined ? HandBuiltModel.OwnedClass("Page") : HandBuiltModel.Class("Page");
        var storage = Variant(source.StorageProjections, mode, false, projected && !undisciplined);
        var owner = Variant(source.UndisciplinedProjections, mode, true, projected && undisciplined);
        var key = HandBuiltModel.Class("Key");
        var loan = QualifiedType.Create(page, mode);
        IMistType[] arguments = [key, loan];

        var selected = ClassType.Project(source, arguments);

        Assert.Same(!projected ? source : undisciplined ? owner : storage, selected.Definition);
        Assert.Equal([key, page], selected.Arguments);
        Assert.NotSame(arguments, selected.Arguments);
        Assert.Same(loan, arguments[1]);
    }

    [Fact]
    public void AMissingLoanVariantKeepsTheSourceAndItsQualifiedArgument()
    {
        IMistType[] arguments = [HandBuiltModel.Class("Key"), QualifiedType.Create(HandBuiltModel.Class("Page"), OwnershipKind.Frozen)];

        var selected = ClassType.Project(source, arguments);

        Assert.Same(source, selected.Definition);
        Assert.Same(arguments, selected.Arguments);
    }

    [Fact]
    public void AnUndisciplinedOwnerNeverFallsBackToTheStorageVariant()
    {
        _ = Variant(source.StorageProjections, OwnershipKind.Borrowed, false, true);
        _ = Variant(source.UndisciplinedProjections, OwnershipKind.Owned, true, true);
        IMistType[] arguments = [HandBuiltModel.Class("Key"), QualifiedType.Create(HandBuiltModel.OwnedClass("Page"), OwnershipKind.Borrowed)];

        var selected = ClassType.Project(source, arguments);

        Assert.Same(source.UndisciplinedProjections[OwnershipKind.Owned], selected.Definition);
        Assert.Same(arguments, selected.Arguments);
    }

    [Fact]
    public void AnArgumentListThatEndsBeforeTheSlotSelectsNothing()
    {
        var ordinary = Variant(source.UndisciplinedProjections, OwnershipKind.Unrestricted, true, true);
        IMistType[] arguments = [HandBuiltModel.Struct("Key")];

        foreach(var definition in new[] { source, ordinary })
        {
            var selected = ClassType.Project(definition, arguments);
            Assert.Same(definition, selected.Definition);
            Assert.Same(arguments, selected.Arguments);
        }

        Assert.Null(ClassType.DisciplineArgument(new ConstructedType(source, arguments)));
    }

    [Fact]
    public void ATypeThatIsNotAClassKeepsItsArguments()
    {
        var definition = HandBuiltModel.Struct("Pair<,>");
        IMistType[] arguments = [HandBuiltModel.Class("Key"), HandBuiltModel.OwnedClass("Page")];

        var selected = ClassType.Project(definition, arguments);

        Assert.Same(definition, selected.Definition);
        Assert.Same(arguments, selected.Arguments);
        Assert.Null(ClassType.DisciplineArgument(definition));
    }

    [Fact]
    public void AClonedSlotPrecedesTheDeclaredOne()
    {
        Assert.Same(source.TypeParametersList[1], source.DisciplineSlot);

        source.ClonedDisciplineSlot = source.TypeParametersList[0];

        Assert.Same(source.TypeParametersList[0], source.DisciplineSlot);
    }

    [Fact]
    public void AnOrdinaryProjectionHasNoDisciplineArgument()
    {
        var ordinary = Variant(source.UndisciplinedProjections, OwnershipKind.Unrestricted, true, true);
        var slot = new TypeParameter("T", 0, ordinary.Scope, ordinary) { ProjectedOwnership = OwnershipKind.Unrestricted };
        ordinary.TypeParametersList.Add(slot);

        Assert.Same(slot, ordinary.DisciplineSlot);
        Assert.Null(ClassType.DisciplineArgument(ordinary));
    }

    [Theory]
    [InlineData("shared class", true)]
    [InlineData("ordinary class", false)]
    [InlineData("relevant class", true)]
    [InlineData("relevant class with a slot", false)]
    [InlineData("relevant struct", true)]
    [InlineData("shared slot", true)]
    [InlineData("ordinary slot", false)]
    [InlineData("owned slot", false)]
    [InlineData("free parameter", false)]
    [InlineData("tuple", false)]
    public void OnlySharedStorageAndPlainRelevantTypesAreSharedRelevant(string shape, bool expected)
    {
        var shared = Variant(source.StorageProjections, OwnershipKind.Unrestricted, false, true);
        var ordinary = Variant(source.UndisciplinedProjections, OwnershipKind.Unrestricted, true, true);
        var relevant = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant };
        source.Modifiers = relevant;
        IMistType type = shape switch
        {
            "shared class" => shared,
            "ordinary class" => ordinary,
            "relevant class" => new ClassType("Signal", "Probe", new Scope(null), null, null) { Modifiers = relevant },
            "relevant class with a slot" => source,
            "relevant struct" => new StructType("Signal", "Probe", new Scope(null), null, null) { Modifiers = relevant },
            "shared slot" => new TypeParameter("T", 0, shared.Scope, shared) { ProjectedOwnership = OwnershipKind.Unrestricted },
            "ordinary slot" => new TypeParameter("T", 0, ordinary.Scope, ordinary) { ProjectedOwnership = OwnershipKind.Unrestricted },
            "owned slot" => source.TypeParametersList[1],
            "free parameter" => source.TypeParametersList[0],
            _ => new TupleType([shared, shared]),
        };

        Assert.Equal(expected, ClassType.IsSharedRelevant(type));
        Assert.Equal(expected && type is ConcreteType, ClassType.IsSharedRelevant(new ConstructedType(type is ConcreteType ? type : source, [])));
    }

    private ClassType Variant(Dictionary<OwnershipKind, ClassType> projections, OwnershipKind mode, bool undisciplined, bool listed)
    {
        var variant = new ClassType($"Box{mode}<,>", "Probe", source.Scope, null, null)
        { ProjectionSource = source, ProjectionMode = mode, IsUndisciplinedProjection = undisciplined };
        if(listed)
        {
            projections.Add(mode, variant);
        }

        return variant;
    }
}