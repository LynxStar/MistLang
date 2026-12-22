using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;
using static Mist.Tests.Helpers.HandlingFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ReadonlyValuePromiseTests
{
    private readonly HandlingFragments f = new();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MembersThatCallOneAnotherSettle(bool changes)
    {
        Statement[] turn = [];
        var ping = f.Define(f.Host, "Ping", f.Void, isStatic: true, [f.Box], p => turn = [Do(p[0])]);
        var pong = f.Define(f.Host, "Pong", f.Void, isStatic: true, [f.Box], p => [Do(Calling(ping, p[0])), Do(changes ? f.Clearing(p[0]) : Calling(f.Show, p[0]))]);
        turn[0] = Do(Calling(pong, ((ExpressionStatement)turn[0]).Expression));

        var refusals = f.Refusals(f.Box, box => [Do(Calling(ping, box))]);

        Assert.Equal(changes ? ["MIST0711"] : [], refusals.Select(refusal => refusal.Number.Value));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AbstractMemberIsTrustedOnlyWhereItsParameterIsReadonly(bool isReadonly)
    {
        Assert.Equal(isReadonly ? [] : ["MIST0711"], ThroughAnAbstractMember(isReadonly, answerChanges: false));
    }

    [Fact]
    public void AnswerThatChangesAReadonlySlotParameterIsRefused()
    {
        Assert.Equal(["MIST0714"], ThroughAnAbstractMember(isReadonly: true, answerChanges: true));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GenericBodyIsJudgedAtTheTypeItIsClosedWith(bool changes)
    {
        var parameter = new TypeParameter("T", 0, new Scope(null), null);
        var run = Named("run", new FunctionType([parameter], f.Void));
        var each = f.Define(
            f.Host, "Each", f.Void, isStatic: true, [parameter],
            p => [Do(new InvocationExpression(Node(), Use(run), [p[0]], f.Void, null, [parameter]))], isReadonly: true);
        each.TypeParametersList.Add(parameter);
        IMistType closed = changes ? f.Box : f.Int32;

        var refusals = f.Refusals(
            closed,
            value => [Do(new InvocationExpression(Node(), new MethodReferenceExpression(Node(), each, [closed]), [value], f.Void, each, [closed]))],
            isReadonly: false);

        Assert.Equal(changes ? ["MIST0713"] : [], refusals.Select(refusal => refusal.Number.Value));
    }

    private IEnumerable<string> ThroughAnAbstractMember(bool isReadonly, bool answerChanges)
    {
        var sink = new AbstractType("Sink", "Probe", new Scope(null), null, null) { Modifiers = DeclarationFragments.Public };
        var slot = new Method("Take", f.Void, [new Parameter("box", f.Box, new ParameterModifier(isReadonly, IsRef: false, OwnershipKind.Unrestricted))], DeclarationFragments.Public) { DeclaringType = sink };
        sink.MethodsList.Add(slot);
        var answering = OwnedSlotFragments.Class("Answering", default);
        answering.BaseAbstractTypes.Add(sink);
        _ = f.Define(answering, "Take", f.Void, isStatic: false, [f.Box], p => [Do(answerChanges ? f.Clearing(p[0]) : Calling(f.Show, p[0]))]);
        var to = Named("to", sink);

        _ = f.Define(f.Host, "Read", f.Void, isStatic: true, [f.Box], p => [Let(to, New(answering)), Do(On(Use(to), slot, p[0]))], isReadonly: true);
        return f.Analyze(sink, answering).Select(refusal => refusal.Number.Value);
    }
}