using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// A moving payload test over a fresh Result evaluates the Result its handoff holds, so the holder's flag,
/// set by that evaluation, must not guard it: a guard read first short-circuits the call it is set by.
/// </summary>
[Trait("Tier", "1")]
public sealed class FreshPayloadHolderDecisionTests
{
    private readonly ResultModel results = new();

    [Fact]
    public void APayloadTestOverAFreshResultEvaluatesTheResultItsHandoffHolds()
    {
        var type = results.Result(results.Integer, results.Text);
        var made = UsesFragments.Call(new Method("Make", type, [], new MemberModifiers { IsStatic = true }), null);

        Assert.True(BodyEmitter.EvaluatesHolder(results.Value(made), made));
        Assert.True(BodyEmitter.EvaluatesHolder(made, made));
    }

    [Fact]
    public void APayloadTestOverANamedResultLeavesItsHolderToGuardIt()
    {
        var type = results.Result(results.Integer, results.Text);
        var held = new LocalVariable("r", type);
        var other = UsesFragments.Call(new Method("Make", type, [], new MemberModifiers { IsStatic = true }), null);

        Assert.False(BodyEmitter.EvaluatesHolder(results.Value(new LocalReferenceExpression(HandBuiltModel.Node(), held)), held));
        Assert.False(BodyEmitter.EvaluatesHolder(results.Value(other), new LocalReferenceExpression(HandBuiltModel.Node(), held)));
    }
}