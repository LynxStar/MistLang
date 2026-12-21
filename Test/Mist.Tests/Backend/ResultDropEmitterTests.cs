// Extracting or discarding a Result preserves its active payload's cleanup obligation
// (specs/exceptions design, "Extracting or discarding a Result"); releasing that payload is the
// compiler honouring the obligation, not silently ignoring a user's fallible cleanup.

using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel.Construction.Binding;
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
    [Theory]
    [Trait("Tier", "1")]
    [InlineData("result-success")]
    [InlineData("result-error")]
    [InlineData("projection")]
    public void OnlyALinearOrAffinePayloadMakesAResultOweARelease(string shape)
    {
        Assert.Equal(
            [true, true, false, false],
            new IMistType[] { f.Token, f.Once, f.Shared, f.Plain }.Select(payload => ResultDropEmitter.Needed(Holding(shape, payload))));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void OneOwedPayloadAmongUnowedOnesIsEnough()
    {
        Assert.True(ResultDropEmitter.Needed(shapes.Result(f.Shared, f.Token)));
        Assert.True(ResultDropEmitter.Needed(shapes.Result(f.Plain, f.Once)));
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

    /// <summary>
    /// A projected Result stores its active payload in one slot and releases it through its own
    /// synthesized Drop, so no structural release is spelled for it.
    /// </summary>
    [Fact]
    [Trait("Tier", "1")]
    public void AResultOwingAReleaseLeavesItToItsOwnDrop()
    {
        Assert.True(ResultDropEmitter.Needed(shapes.Result(f.Token, shapes.Text)));
        Assert.Null(ResultDropEmitter.Release("r", shapes.Result(f.Token, shapes.Text)));
        Assert.Null(ResultDropEmitter.Release("r", shapes.Result(shapes.Integer, f.Once)));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AProjectionReleasesItsPayloadByThatPayloadsOwnRelease()
    {
        Assert.Equal("(r).Payload.Drop()", ResultDropEmitter.Release("r", shapes.Projection(f.Token, success: true)));
        Assert.Equal("(r).Payload.Drop()", ResultDropEmitter.Release("r", shapes.Projection(f.Once, success: false)));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void NothingIsReleasedWhenNoPayloadIsOwed()
    {
        Assert.Null(ResultDropEmitter.Release("r", shapes.Result(shapes.Integer, shapes.Text)));
        Assert.Null(ResultDropEmitter.Release("r", shapes.Result(f.Shared, f.Plain)));
        Assert.Null(ResultDropEmitter.Release("r", shapes.Projection(f.Shared, success: true)));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AnOpenResultIsJudgedByTheArgumentItIsClosedOver()
    {
        var owner = HandBuiltModel.Class("Owner");
        var parameter = new TypeParameter("T", 0, owner.Scope, owner);
        owner.TypeParametersList.Add(parameter);
        var open = shapes.Result(parameter, shapes.Text);
        var projected = shapes.Projection(parameter, success: true);

        using(TypeNameEmitter.Substituting(TypeSubstitution.ForParameters([parameter], [f.Token])))
        {
            Assert.True(ResultDropEmitter.Needed(open));
            Assert.Null(ResultDropEmitter.Release("r", open));
            Assert.Equal("(r).Payload.Drop()", ResultDropEmitter.Release("r", projected));
        }

        using(TypeNameEmitter.Substituting(TypeSubstitution.ForParameters([parameter], [shapes.Integer])))
        {
            Assert.False(ResultDropEmitter.Needed(open));
            Assert.Null(ResultDropEmitter.Release("r", open));
            Assert.Null(ResultDropEmitter.Release("r", projected));
        }
    }

    private IMistType Holding(string shape, IMistType payload)
    {
        return shape switch
        {
            "result-success" => shapes.Result(payload, shapes.Text),
            "result-error" => shapes.Result(shapes.Integer, payload),
            _ => shapes.Projection(payload, success: true),
        };
    }
}