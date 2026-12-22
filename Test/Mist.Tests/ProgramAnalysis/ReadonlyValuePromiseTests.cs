using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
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
        Assert.Equal(isReadonly ? [] : ["MIST0711"], ThroughAnAbstractMember(isReadonly, p => Calling(f.Show, p)));
    }

    [Fact]
    public void AnswerThatChangesAReadonlySlotParameterIsRefused()
    {
        Assert.Equal(["MIST0714"], ThroughAnAbstractMember(isReadonly: true, f.Clearing));
    }

    [Fact]
    public void AnswerThatStoresAReadonlySlotParameterInItsInstanceIsRefused()
    {
        var own = new Field("Own", f.Box, OwnershipKind.Unrestricted, DeclarationFragments.Public);

        Assert.Equal(["MIST0714"], ThroughAnAbstractMember(isReadonly: true, p => OwnedSlotFragments.Assign(Static(own), p)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StructAnswerThatStoresAReadonlySlotParameterIsRefused(bool isReadonly)
    {
        Assert.Equal(["MIST0714"], ThroughAnAbstractMember(isReadonly: true, p => OwnedSlotFragments.Assign(Static(f.Held), p), f.Slot, isReadonly));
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SetterOfAGenericObjectIsJudgedAtTheTypeTheObjectIsBuiltWith(bool changes)
    {
        var cell = OwnedSlotFragments.Class("Cell", default);
        var parameter = DeclarationFragments.Parameter(cell, cell.Scope, "T");
        var kept = OwnedSlotFragments.Hold(cell, "kept", parameter);
        var value = new LocalVariable("value", parameter);
        var setter = new PropertyAccessor { ValueParameter = value, Body = Block(Set(Static(kept), Use(value))) };
        var via = new Property("Via", parameter, DeclarationFragments.Public) { DeclaringType = cell, Setter = setter };
        cell.PropertiesList.Add(via);
        IMistType closed = changes ? f.Box : f.Int32;
        var built = new ConstructedType(cell, [closed]);
        var holder = Named("holder", built);

        var refusals = f.Refusals(closed, p =>
        [
            Let(holder, new NewExpression(Node(), built, [], null, [new ObjectInitializerAssignment(Node(), "Via", p, closed, member: new PropertyResult(via, built, []))], null)),
            Set(new MemberAccessExpression(Node(), Use(holder), "kept", closed, member: new FieldResult(kept, built, [])), changes ? New(f.Box) : f.Number(1)),
        ], also: cell);

        Assert.Equal(changes ? ["MIST0710"] : [], refusals.Select(refusal => refusal.Number.Value));
    }

    private IEnumerable<string> ThroughAnAbstractMember(bool isReadonly, Func<Expression, Expression> answer, StructType? by = null, bool answersReadonly = false)
    {
        var sink = new AbstractType("Sink", "Probe", new Scope(null), null, null) { Modifiers = DeclarationFragments.Public };
        var slot = new Method("Take", f.Void, [new Parameter("box", f.Box, new ParameterModifier(isReadonly, IsRef: false, OwnershipKind.Unrestricted))], DeclarationFragments.Public) { DeclaringType = sink };
        sink.MethodsList.Add(slot);
        ConcreteType answering = by is null ? OwnedSlotFragments.Class("Answering", default) : by;
        answering.BaseAbstractTypes.Add(sink);
        _ = f.Define(answering, "Take", f.Void, isStatic: false, [f.Box], p => [Do(answer(p[0]))], answersReadonly);
        var to = Named("to", sink);

        _ = f.Define(f.Host, "Read", f.Void, isStatic: true, [f.Box], p => [Do(On(Use(to), slot, p[0]))], isReadonly: true);
        return f.Analyze(by is null ? [sink, answering] : [sink]).Select(refusal => refusal.Number.Value);
    }
}