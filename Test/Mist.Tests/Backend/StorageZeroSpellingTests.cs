using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.GenericDefaultShapes;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class StorageZeroSpellingTests
{
    private readonly GenericDefaultShapes shapes = new();

    [Fact]
    public void TupleStorageUsesEachElementsDefaultWitness()
    {
        var owner = shapes.Type("Owner", isStruct: true);
        var parameter = Parameter(owner);
        _ = Slot(owner, "Pair", new TupleType([parameter, shapes.Integer]));

        var emitted = Emit(owner, new DiagnosticBag());

        Assert.Contains("this.Pair = (__default_T(), default(int));", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void ATupleAConstructorLeavesStartsFromItsDefaultsWhereTheConstraintGivesThem(bool isStruct, bool constrained)
    {
        var owner = shapes.Type("Owner", isStruct);
        _ = Constructor(owner);
        _ = Slot(owner, "Pair", new TupleType([Parameter(owner, defaultConstrained: constrained), shapes.Integer]));
        var writer = new CSharpWriter();

        DefaultWitnesses.EmitInitializers(owner, writer, new DiagnosticBag());

        Assert.Equal(constrained ? "this.Pair = (__default_T(), default(int));" : isStruct ? "this.Pair = default(Owner<T>).Pair!;" : "", writer.ToString().Trim());
    }

    [Fact]
    public void ARefinementArgumentSuppliesItsBasesStorageZero()
    {
        var refine = new HandBuiltRefinements();
        var range = refine.Between(shapes.Integer, 0L, 7L);
        var closed = Construct(shapes.Box(isStruct: true), range);

        Assert.Contains("__CreateDefault(() => default(int))", DefaultSynthesis.StorageZero(closed), StringComparison.Ordinal);
        Assert.Null(DefaultSynthesis.Expression(range));
    }

    [Fact]
    public void MissingStorageZeroReportsAnInternalDiagnosticAndNeverWritesAnEmptyAssignment()
    {
        var owner = shapes.Type("Owner", isStruct: true);
        _ = Slot(owner, "Bad", shapes.Connection());
        var diagnostics = new DiagnosticBag();

        var emitted = Emit(owner, diagnostics);

        _ = Assert.Single(diagnostics.ToImmutableArray());
        Assert.Contains("this.Bad = default;", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain(" = ;", emitted, StringComparison.Ordinal);
    }

    private static string Emit(ConcreteType owner, DiagnosticBag diagnostics)
    {
        var writer = new CSharpWriter();
        var any = false;
        DefaultEmitter.Emit(owner, writer, diagnostics, ref any);
        return writer.ToString();
    }
}