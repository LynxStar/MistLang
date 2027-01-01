using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Storage;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.Backend.Emitter.Storage;

[Trait("Tier", "2")]
public sealed class IntrinsicBaseTests
{
    private readonly StructType root = Struct("Source");
    private readonly StructType child = Struct("Child");
    private readonly Field storage;
    private readonly MemberTable parent;

    public IntrinsicBaseTests()
    {
        storage = new Field("payload", root, default, default) { DeclaringType = root };
        parent = new MemberTable(root, null, [new(storage, root, null)], [], [], []) { WholeValue = storage };
        child.BaseType = root;
    }

    [Fact]
    public void OnlyTheIntermediateAncestorNeedsAStorageConstructor()
    {
        var extra = new Field("Extra", root, default, default) { DeclaringType = child };
        var middle = new MemberTable(child, parent, [.. parent.Fields, new(extra, root, null)], [], [], []);
        var leaf = Struct("Leaf");
        var table = new MemberTable(leaf, middle, middle.Fields, [], [], []);
        var program = new ClosedProgram(null, [new(child, child, middle, [], []), new(leaf, leaf, table, [], [])], [], []);
        var supplied = new CsConstructed(new CsNamed("Runtime", "Source"), [new CsNamed("Example", "Element")]);

        var (constructors, conversions) = StorageConstructor.Choose(program, new Dictionary<MethodKey, CsSignature>(),
            type => type == root ? supplied : new CsNamed("Example", type.Name));

        Assert.Empty(constructors[root]);
        var copy = Assert.Single(constructors[child]);
        Assert.Equal(["payload", "Extra"], copy.Fields.AsEnumerable());
        Assert.Same(copy, conversions[leaf].First().Constructor);
        Assert.Equal(supplied, conversions[leaf].Last().Destination);
        Assert.Null(conversions[leaf].Last().Constructor);
    }

    [Fact]
    public void AForwardedPropertyKeepsItsGetterWithoutAllocatingAnAutomaticField()
    {
        var modifiers = new MemberModifiers { IsIntrinsic = true };
        var property = new Property("Value", root, modifiers) { DeclaringType = root, Getter = new PropertyAccessor { IsAuto = true } };
        var getter = new MemberBody(property, property.Name, root, modifiers) { DeclaringType = root };
        var key = new MethodKey(getter, child, []);
        var owner = new CsNamed("Probe", child.Name);
        var type = new ClosedType(child, child, new MemberTable(child, parent, parent.Fields, [key], [], []), [], []);
        var signatures = new Dictionary<MethodKey, CsSignature> { [key] = new(owner, property.Name, owner, false, []) };

        var layout = AccessorLayout.Choose(type, signatures, _ => owner, new HashSet<MethodKey>())[property];

        Assert.False(layout.Automatic);
        Assert.Null(layout.Storage);
        Assert.Equal(property.Name, layout.Name);
    }

    [Fact]
    public void AnOrdinaryChildCannotStoreAStackOnlyBase()
    {
        root.Modifiers = new MemberModifiers { IsRef = true };
        var type = new ClosedType(child, child, new MemberTable(child, parent, parent.Fields, [], [], []), [], []);
        var error = Assert.Throws<StorageDiagnosticException>(() => TypeLayout.Choose(type, _ => throw new InvalidOperationException(),
            new Dictionary<MethodKey, CsSignature>(), Array.Empty<MethodKey>().ToLookup(key => key.Owner)));
        var diagnostics = new DiagnosticBag(PipelineStage.Backend);
        error.Report(diagnostics);
        Assert.Equal(ProgramAnalysisDiagnostics.RefStructField.Number, Assert.Single(diagnostics.Admitted).Number);
    }

    [Fact]
    public void AStackOnlyChildKeepsItsOwnContractAndUsesConcreteInheritedMembers()
    {
        child.Modifiers = root.Modifiers = new MemberModifiers { IsRef = true };
        var inherited = new AbstractType("Inherited", "Probe", null, null, null);
        var own = new AbstractType("Local", "Probe", null, null, null);
        inherited.Assembly = own.Assembly = new MistAssembly("Native", MistAssemblyKind.Ambient);
        var table = new MemberTable(child, parent with { Contracts = [inherited] }, parent.Fields, [], [inherited, own], []);
        var type = new ClosedType(child, child, table, [], []);

        var layout = TypeLayout.Choose(type, value => new CsNamed("Native", value.Name),
            new Dictionary<MethodKey, CsSignature>(), Array.Empty<MethodKey>().ToLookup(key => key.Owner));

        Assert.Equal(CsKind.RefStruct, layout.Kind);
        Assert.Equal(new CsNamed("Native", own.Name), Assert.Single(layout.Contracts));
    }
}