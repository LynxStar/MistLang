// Extracting or discarding a Result preserves its active payload's cleanup obligation
// (specs/exceptions design, "Extracting or discarding a Result"); releasing that payload is the
// compiler honouring the obligation, not silently ignoring a user's fallible cleanup.

using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

public sealed class ResultDropEmitterTests
{
    private readonly LifetimeFragments f = new();
    private readonly ResultModel shapes = new();

    /// <summary>
    /// Linear and affine alike count only with a Drop, and the Result adds no obligation of its own.
    /// </summary>
    [Fact]
    [Trait("Tier", "1")]
    public void OnlyALinearOrAffinePayloadMakesAnInspectionOweARelease()
    {
        Assert.Equal(
            [true, true, false, false],
            new IMistType[] { f.Token, f.Once, f.Shared, f.Plain }.Select(payload => ResultDropEmitter.Needed(Inspection(payload, shapes.Text))));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void OneOwedPayloadAmongUnowedOnesIsEnough()
    {
        Assert.True(ResultDropEmitter.Needed(Inspection(f.Plain, f.Once)));
        Assert.False(ResultDropEmitter.Needed(shapes.Result(f.Shared, f.Plain)));
    }

    /// <summary>
    /// It releases through its own Drop, which the structural release must leave to the ordinary
    /// drop path.
    /// </summary>
    [Fact]
    [Trait("Tier", "1")]
    public void ADroppableValueThatIsNotAResultOwesNoStructuralRelease()
    {
        Assert.False(ResultDropEmitter.Needed(f.Token));
        Assert.Null(ResultDropEmitter.Release("t", f.Token));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AnInspectionSnapshotReleasesThroughItsCarriersDrop()
    {
        Assert.Equal("(r).Drop()", ResultDropEmitter.Release("r", Inspection(f.Token, shapes.Text)));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void NothingIsReleasedWhenNoPayloadIsOwed()
    {
        Assert.Null(ResultDropEmitter.Release("r", shapes.Result(shapes.Integer, shapes.Text)));
        Assert.Null(ResultDropEmitter.Release("r", shapes.Result(f.Shared, f.Plain)));
        Assert.Null(ResultDropEmitter.Release("r", shapes.Projection(f.Shared, success: true)));
        Assert.Null(ResultDropEmitter.Release("r", Inspection(shapes.Integer, f.Plain)));
    }

    /// <summary>
    /// The carrier stores constituent N under tag N, counting from one, whatever its case.
    /// </summary>
    [Fact]
    [Trait("Tier", "1")]
    public void ACarriersDropReleasesOnlyTheOwedConstituentUnderItsPositionsTag()
    {
        Assert.Equal(
            """

            public void Drop()
            {
                if (_tag == 2)
                {
                    (((bool, Once))_value).Item2.Drop();
                }
            }

            """,
            Emitted(Ordered((shapes.True, shapes.Integer), (shapes.False, f.Once))));
        Assert.Equal(
            """

            public void Drop()
            {
                if (_tag == 1)
                {
                    (((bool, Once))_value).Item2.Drop();
                }
            }

            """,
            Emitted(Ordered((shapes.False, f.Once), (shapes.True, shapes.Integer))));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void ACarriersDropReleasesEveryOwedConstituentUnderItsOwnTag()
    {
        Assert.Equal(
            """

            public void Drop()
            {
                if (_tag == 1)
                {
                    (((bool, Token))_value).Item2.Drop();
                }
                if (_tag == 2)
                {
                    (((bool, Once))_value).Item2.Drop();
                }
            }

            """,
            Emitted(Ordered((shapes.True, f.Token), (shapes.False, f.Once))));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void NoDropIsDeclaredWhenNothingIsOwedOrTheUnionIsNoInspection()
    {
        var interner = shapes.Built.Interner;
        var untagged = new UnionType([
            interner.GetOrCreateTupleType([shapes.Integer, f.Token]), interner.GetOrCreateTupleType([shapes.Text, f.Token])]);

        Assert.Equal("", Emitted(Inspection(shapes.Integer, f.Plain)));
        Assert.Equal("", Emitted(untagged));
    }

    private UnionType Inspection(IMistType success, IMistType error)
    {
        return shapes.Inspection(success, error);
    }

    private UnionType Ordered(params (IMistType Tag, IMistType Payload)[] constituents)
    {
        return new UnionType([.. constituents.Select(constituent => shapes.Built.Interner.GetOrCreateTupleType([constituent.Tag, constituent.Payload]))]);
    }

    private static string Emitted(UnionType union)
    {
        var writer = new CSharpWriter();
        ResultDropEmitter.Emit(union, writer);
        return writer.ToString();
    }
}