using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

[Trait("Tier", "1")]
public sealed class ProjectionStorageTests
{
    private readonly Storage storage = new();

    [Theory]
    [InlineData("struct", "Root Parent ParentField First Second")]
    [InlineData("readonly class", "Root Parent ParentField First Second")]
    [InlineData("class", "Root")]
    [InlineData("intrinsic struct", "")]
    public void TheBaseIsCompletedBeforeTheFieldsUnlessTheTypeStopsTheWalk(string kind, string expected)
    {
        var parent = Declare("struct", "Parent", Declare("struct", "ParentField"));
        var root = Declare(kind, "Root", Declare("struct", "First"), Declare("struct", "Second"));
        root.BaseType = parent;

        ProjectionStorage.Prepare(root, storage);

        Assert.Equal(expected, string.Join(" ", storage.Completed));
    }

    [Fact]
    public void ACycleAndASharedFieldAreCompletedOnce()
    {
        var shared = Declare("struct", "Shared");
        var root = Declare("struct", "Root");
        var middle = Declare("struct", "Middle", shared, root);
        storage.Stored[root] = [middle, shared];

        ProjectionStorage.Prepare(root, storage);

        Assert.Equal(["Root", "Middle", "Shared"], storage.Completed);
    }

    [Fact]
    public void ACycleThroughABaseIsCompletedOnce()
    {
        var root = Declare("struct", "Root");
        root.BaseType = Declare("struct", "Parent", root);

        ProjectionStorage.Prepare(root, storage);

        Assert.Equal(["Root", "Parent"], storage.Completed);
    }

    [Fact]
    public void AConstructionIsCompletedThroughItsDefinitionAndOtherTypesAreNot()
    {
        var field = new ConstructedType(Declare("struct", "Box<>"), [HandBuiltModel.Class("Argument")]);
        var root = Declare("struct", "Root", ErrorType.Instance, field);

        ProjectionStorage.Prepare(new ConstructedType(root, []), storage);

        Assert.Equal(["Root", "Box<>"], storage.Completed);
    }

    [Fact]
    public void FieldsThatCompletionAddsAreWalked()
    {
        var root = Declare("struct", "Root");
        storage.Completing = type => storage.Stored[type] = type == root ? [Declare("struct", "Late")] : [];

        ProjectionStorage.Prepare(root, storage);

        Assert.Equal(["Root", "Late"], storage.Completed);
    }

    [Fact]
    public void EachPreparationWalksAgain()
    {
        var root = Declare("struct", "Root");

        ProjectionStorage.Prepare(root, storage);
        ProjectionStorage.Prepare(root, storage);

        Assert.Equal(["Root", "Root"], storage.Completed);
    }

    [Fact]
    public void WithoutACompleterNothingIsWalked()
    {
        storage.CompletesStorage = false;

        ProjectionStorage.Prepare(Declare("struct", "Root"), storage);

        Assert.Empty(storage.Completed);
    }

    private ConcreteType Declare(string kind, string name, params IMistType[] stored)
    {
        var modifiers = new MemberModifiers { IsReadonly = kind.StartsWith("readonly"), IsIntrinsic = kind.StartsWith("intrinsic") };
        ConcreteType declared = kind.EndsWith("class")
            ? new ClassType(name, "Probe", new ProgramModel.Model.Scopes.Scope(null), null, null) { Modifiers = modifiers }
            : new StructType(name, "Probe", new ProgramModel.Model.Scopes.Scope(null), null, null) { Modifiers = modifiers };
        storage.Stored[declared] = stored;
        return declared;
    }

    private sealed class Storage : IProjectionStorage
    {
        public Dictionary<IConcreteType, IMistType[]> Stored { get; } = [];

        public List<string> Completed { get; } = [];

        public Action<IConcreteType>? Completing { get; set; }

        public bool CompletesStorage { get; set; } = true;

        public void CompleteStorage(IConcreteType declaration)
        {
            Completed.Add(declaration.Name);
            Completing?.Invoke(declaration);
        }

        public IEnumerable<IMistType> StoredTypes(IConcreteType declaration)
        {
            foreach(var stored in Stored[declaration])
            {
                yield return stored;
            }
        }
    }
}