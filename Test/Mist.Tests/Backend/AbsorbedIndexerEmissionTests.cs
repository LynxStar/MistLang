using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// An inherited indexer is used on the derived struct (specs/struct-inheritance 3.4 and 3.6), so the flattened C#
/// struct declares it: C# structs inherit no member.
/// </summary>
[Trait("Tier", "2")]
public sealed class AbsorbedIndexerEmissionTests
{
    private readonly HandBuiltModel model = new();

    [Fact]
    public void AncestorsIndexers_AreDeclaredRootFirstBeforeTheStructsOwn()
    {
        var root = Struct("Root");
        _ = AddIndexer(root, model.Type("Int32"));
        var middle = Struct("Middle", root);
        _ = AddIndexer(middle, model.Type("String"));
        var leaf = Struct("Leaf", middle);
        _ = AddIndexer(leaf, model.Type("Int64"));

        var text = Emit(leaf);

        var positions = new[] { "this[int index]", "this[string index]", "this[long index]" }
            .Select(declaration => text.IndexOf(declaration, StringComparison.Ordinal)).ToArray();
        Assert.DoesNotContain(-1, positions);
        Assert.Equal(positions.Order(), positions);
    }

    [Fact]
    public void AnIndexerOfAGenericBase_IsDeclaredClosedByTheBaseClause()
    {
        var root = Generic("Root<>");
        _ = AddIndexer(root, root.TypeParametersList[0]);

        var text = Emit(Struct("Leaf", new ConstructedType(root, [model.Type("String")])));

        Assert.Contains("public readonly int this[string index]", text, StringComparison.Ordinal);
    }

    [Fact]
    public void AnAbsorbedIndexer_TakesTheMetadataNameOfTheStructThatDeclaresItAgain()
    {
        var root = Struct("Root");
        _ = AddIndexer(root, model.Type("Int32"));
        var leaf = Struct("Leaf", root);
        leaf.FieldsList.Add(new Field("Item", model.Type("Int32"), OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = leaf });

        Assert.Contains("IndexerName(\"Indexer\")", Emit(leaf), StringComparison.Ordinal);
        Assert.DoesNotContain("IndexerName", Emit(root), StringComparison.Ordinal);
    }

    [Fact]
    public void IndexersTheBaseClauseClosesToOneSignature_AreLeftOut_AndTheOthersStay()
    {
        var root = Generic("Root<>");
        _ = AddIndexer(root, root.TypeParametersList[0]);
        _ = AddIndexer(root, model.Type("Int32"));
        var kept = AddIndexer(root, model.Type("String"));
        var closing = Struct("Closing", new ConstructedType(root, [model.Type("Int32")]));
        var apart = Struct("Apart", new ConstructedType(root, [model.Type("Int64")]));

        Assert.Same(kept, Assert.Single(Absorbed(closing)).Indexer);
        Assert.Equal(root.IndexersList, Absorbed(apart).Select(each => each.Indexer));
    }

    [Fact]
    public void AnIndexerLeftOutForItsSignature_StillFillsTheSlotItAnswersInItsOwnStruct()
    {
        var grid = new AbstractType("IGrid<>", "Probe", new Scope(null), null, null) { Modifiers = DeclarationFragments.Public };
        grid.TypeParametersList.Add(new TypeParameter("T", 0, grid.Scope, grid));
        grid.IndexersList.Add(new Indexer(model.Type("Int32"), [new Parameter("index", grid.TypeParametersList[0])], DeclarationFragments.Public)
        {
            DeclaringType = grid,
            Getter = new PropertyAccessor(),
        });
        var root = Generic("Root<>");
        root.BaseAbstractTypes.Add(new ConstructedType(grid, [root.TypeParametersList[0]]));
        _ = AddIndexer(root, model.Type("Int32"), "other");
        _ = AddIndexer(root, root.TypeParametersList[0], "answer");

        var closing = Emit(Struct("Closing", new ConstructedType(root, [model.Type("Int32")])));
        var apart = Emit(Struct("Apart", new ConstructedType(root, [model.Type("Int64")])));

        Assert.Contains("int Probe.IGrid<int>.this[int answer]", closing, StringComparison.Ordinal);
        Assert.DoesNotContain("other", closing, StringComparison.Ordinal);
        Assert.Contains("this[long answer]", apart, StringComparison.Ordinal);
        Assert.DoesNotContain("IGrid<long>.this", apart, StringComparison.Ordinal);
    }

    private static IReadOnlyList<(Indexer Indexer, IReadOnlyList<ConstructedType> Path)> Absorbed(StructType type)
    {
        return AbsorbedIndexers.Of(type, new StructFlattener(new DiagnosticBag()).Flatten(type));
    }

    private string Emit(StructType type)
    {
        var (writer, diagnostics, anyEmitted) = (new CSharpWriter(), new DiagnosticBag(), false);
        TypeEmitter.Emit(type, ConstraintClosureMap.Build(model.Model, diagnostics), model.Model.VariadicUses,
            writer, diagnostics, ref anyEmitted);
        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
    }

    private static StructType Struct(string name, MistType? baseType = null)
    {
        var type = HandBuiltModel.Struct(name);
        type.BaseType = baseType;
        return type;
    }

    private static StructType Generic(string name)
    {
        var type = new StructType(name, "Probe", new Scope(null), null, null);
        type.TypeParametersList.Add(new TypeParameter("T", 0, type.Scope, type));
        return type;
    }

    private Indexer AddIndexer(StructType owner, IMistType parameter, string name = "index")
    {
        var indexer = new Indexer(model.Type("Int32"), [new Parameter(name, parameter)], DeclarationFragments.Public)
        {
            DeclaringType = owner,
            Getter = new PropertyAccessor { Accessibility = Accessibility.Public, Body = HandBuiltModel.Block() },
        };
        owner.IndexersList.Add(indexer);
        return indexer;
    }
}