using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class UnchangeableStorageTests
{
    private static readonly CloneDerivation Clones = new([]);

    private readonly HandBuiltModel model = new();
    private readonly StructType int32 = new("Int32", "Standard", new Scope(null), null, null)
    {
        Modifiers = DeclarationFragments.Public with { IsIntrinsic = true, IsOwned = true, IsReadonly = true },
    };
    private readonly ClassType anything = new("Object", "Standard", new Scope(null), null, null)
    {
        Modifiers = DeclarationFragments.Public with { IsIntrinsic = true },
    };

    [Theory]
    [InlineData("reference", false)]
    [InlineData("primitive", true)]
    [InlineData("no-storage", true)]
    [InlineData("handle", false)]
    [InlineData("unprojected", true)]
    public void ADotNetStructIsUnchangeableOnlyWhenItsImportedStorageIs(string storage, bool unchangeable)
    {
        var token = Imported("CancellationToken", storage switch
        {
            "reference" => [new StorageField("_dummy", anything), new StorageField("_dummyPrimitive", int32)],
            "primitive" => [new StorageField("_dummyPrimitive", int32)],
            "handle" => [new StorageField("_dummyPrimitive", int32), new StorageField("<handle>", ErrorType.Instance)],
            _ => [],
        });
        if(storage == "unprojected")
        {
            token.ImportedStorage = null;
        }

        Assert.Equal(unchangeable, Clones.Judge(token).Kind == CloneKind.Unchangeable);
    }

    [Fact]
    public void AGenericDotNetStructIsJudgedWithItsStorageSubstituted()
    {
        var segment = Imported("ArraySegment<>", []);
        var t = DeclarationFragments.Parameter(segment, segment.Scope, "T");
        segment.ImportedStorage = new StorageLayout(false, [new StorageField("_value", t)]);

        Assert.Equal(CloneKind.Unchangeable, Clones.Judge(model.Interner.GetOrCreateConstructedType(segment, [int32])).Kind);
        Assert.NotEqual(CloneKind.Unchangeable, Clones.Judge(model.Interner.GetOrCreateConstructedType(segment, [anything])).Kind);
    }

    [Fact]
    public void AGenericNewtypeIsJudgedByItsSourceClosedOverItsArguments()
    {
        var id = new Newtype("Id", "Probe", new Scope(null), null, new Generated.NewtypeDeclarationNode());
        var t = DeclarationFragments.Parameter(id, id.Scope, "T");
        id.SourceType = t;

        Assert.Equal(CloneKind.Unchangeable, Clones.Judge(new ConstructedType(id, [int32])).Kind);
        Assert.NotEqual(CloneKind.Unchangeable, Clones.Judge(new ConstructedType(id, [anything])).Kind);
    }

    private static StructType Imported(string name, IReadOnlyList<StorageField> fields)
    {
        return new StructType(name, "System", new Scope(null), null, null) { ImportedStorage = new StorageLayout(false, fields) };
    }
}