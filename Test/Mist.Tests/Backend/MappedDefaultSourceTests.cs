using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class MappedDefaultSourceTests
{
    private readonly DeclarationFragments fragment = new();
    private readonly AbstractType contract;
    private readonly AbstractType target;
    private readonly Method source;
    private readonly Method slot;
    private readonly StructType root;
    private readonly StructType leaf;

    public MappedDefaultSourceTests()
    {
        contract = fragment.Abstract("ISource");
        source = QualifiedFixture.Default(contract, "D", Integer);
        target = fragment.Abstract("ITarget");
        slot = DeclarationFragments.Method(target, "E", Integer);
        root = fragment.Struct("Root");
        root.BaseAbstractTypes.Add(contract);
        leaf = fragment.Struct("Leaf");
        leaf.BaseType = root;
    }

    private MistType Integer => fragment.Built.Type("Int32");

    [Fact]
    public void ADefaultTakenThroughTheBase_IsMappedByTheNameOfTheDerivedStructsCopy()
    {
        Map(leaf, target, source, slot);

        AssertMappedToCopy(leaf);
    }

    [Fact]
    public void AMappingTheBaseWrote_NamesTheCopyOfTheStructThatInheritsIt()
    {
        Map(root, target, source, slot);

        AssertMappedToCopy(leaf);
    }

    [Fact]
    public void ADefaultWhoseOwnSlotIsMappedElsewhere_KeepsACopyForTheMappingThatNamesIt()
    {
        Map(leaf, contract, DeclarationFragments.Method(leaf, "Z", Integer), source);
        Assert.Empty(DefaultMemberDuplication.For(leaf, leaf.MethodsList));

        Map(leaf, target, source, slot);

        AssertMappedToCopy(leaf);
    }

    [Fact]
    public void AMappingTheBaseWrote_KeepsTheDefaultWhereTheDerivedStructDeclaresAMemberOfItsName()
    {
        Map(root, target, source, slot);
        _ = DeclarationFragments.Method(leaf, "D", Integer);

        AssertMappedToCopy(leaf);
    }

    [Fact]
    public void ADefaultTheStructListsItself_IsMappedByItsOwnName()
    {
        Map(root, target, source, slot);

        Assert.Equal("D", MappedDefaultCall.Name(root, source));
    }

    private void AssertMappedToCopy(StructType type)
    {
        var copy = Assert.Single(DefaultMemberDuplication.For(type, type.MethodsList));
        var writer = new CSharpWriter();
        TypeEmitter.EmitTypeBody(type, new ConstraintClosureMap(), new VariadicUseRegistry(), writer, new DiagnosticBag());

        Assert.Same(source, copy.Method);
        Assert.NotNull(copy.GeneratedName);
        Assert.Contains($"ITarget.E() => this.{copy.GeneratedName}();", writer.ToString(), StringComparison.Ordinal);
        Assert.Contains($"int {copy.GeneratedName}()", writer.ToString(), StringComparison.Ordinal);
    }

    private static void Map(StructType type, AbstractType conformed, Method member, Method filled)
    {
        type.ConformancesList.Add(new ConformanceDeclaration(type, conformed, "Filling",
            [new MethodMapping(member, filled, conformed)], [], HandBuiltModel.Node(70)));
    }
}