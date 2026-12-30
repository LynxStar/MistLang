using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.CallFragments;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class SelectionRecordingTests
{
    [Fact]
    public void ABinaryExpressionRecordsTheOperatorItSelected()
    {
        var f = new CallFragments();
        var vec = HandBuiltModel.Struct("Vec");
        var op = new Operator(OperatorKind.Plus, vec, [new Parameter("a", vec), new Parameter("b", vec)],
            DeclarationFragments.Public with { IsStatic = true })
        { DeclaringType = vec };
        vec.OperatorsList.Add(op);
        f.Local("a", vec);
        f.Local("b", vec);

        Assert.Same(op, f.Bind<BinaryExpression>("a + b").Operator);
    }

    [Fact]
    public void AUnaryExpressionRecordsTheOperatorItSelected()
    {
        var f = new CallFragments();
        var vec = HandBuiltModel.Struct("Vec");
        var op = new Operator(OperatorKind.Minus, vec, [new Parameter("a", vec)],
            DeclarationFragments.Public with { IsStatic = true })
        { DeclaringType = vec };
        vec.OperatorsList.Add(op);
        f.Local("a", vec);

        Assert.Same(op, f.Bind<UnaryExpression>("-a").Operator);
    }

    [Fact]
    public void AnIndexAccessRecordsTheUserIndexer()
    {
        var f = new CallFragments();
        var grid = f.Class("Grid");
        var indexer = Indexer(grid, f.Int, f.Int, writable: true);
        f.Local("grid", grid);

        Assert.Same(indexer, f.Bind<IndexExpression>("grid[0]").Indexer);
    }

    [Fact]
    public void AnIndexAccessRecordsTheIndexerItsArgumentSelects_NotTheFirstDeclared()
    {
        var f = new CallFragments();
        var table = f.Class("Table");
        _ = Indexer(table, f.Int, f.Int);
        _ = Indexer(table, f.String, f.String);
        f.Local("table", table);

        var read = f.Bind<IndexExpression>("table[\"a\"]");

        Assert.Same(((ClassType)read.Receiver.Type).IndexersList[1], read.Indexer);
        Assert.Equal("Standard.String", read.ParameterType?.FullyQualifiedName);
        Assert.Equal("Standard.String", read.Type.FullyQualifiedName);
    }

    [Fact]
    public void AnIndexIntoAConstructedReceiverRecordsTheSelectedSlotSubstituted()
    {
        var f = new CallFragments();
        var keyed = f.Class("Keyed<>");
        var key = Parameter(keyed, "K");
        _ = Indexer(keyed, f.Int, f.Int);
        _ = Indexer(keyed, key, key);
        f.Local("keyed", new ConstructedType(keyed, [f.String]));

        var read = f.Bind<IndexExpression>("keyed[\"a\"]");
        var definition = (ClassType)((ConstructedType)read.Receiver.Type).Definition;

        Assert.Same(definition.IndexersList[1], read.Indexer);
        Assert.Equal("Standard.String", read.ParameterType?.FullyQualifiedName);
        Assert.Equal("Standard.String", read.Type.FullyQualifiedName);
    }

    [Fact]
    public void AFromEndIndexRecordsThePositionalIndexerAndNoSlot()
    {
        var f = new CallFragments();
        var ledger = f.Class("Ledger");
        _ = Property(ledger, "Count", f.Int);
        _ = Indexer(ledger, f.String, f.String);
        _ = Indexer(ledger, f.Int, f.Int);
        f.Local("ledger", ledger);

        var read = f.Bind<IndexExpression>("ledger[^1]");

        Assert.Same(((ClassType)read.Receiver.Type).IndexersList[1], read.Indexer);
        Assert.Null(read.ParameterType);
    }

    [Fact]
    public void AnArrayElementAccessRecordsNoIndexer()
    {
        var f = new CallFragments();
        _ = f.Array(f.Int);
        _ = f.Declare("int[] cells = [1, 2, 3];");

        Assert.Null(f.Bind<IndexExpression>("cells[0]").Indexer);
    }
}