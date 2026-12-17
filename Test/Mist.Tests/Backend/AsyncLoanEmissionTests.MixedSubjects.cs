using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using Mist.Tests.ProgramAnalysis;

namespace Mist.Tests.Backend;

public sealed partial class AsyncLoanEmissionTests
{
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(false, false, false, true)]
    [InlineData(false, true, true, true)]
    [InlineData(true, false, true, true)]
    [InlineData(true, true, false, true)]
    [InlineData(false, true, false, true, true)]
    [InlineData(true, false, true, true, true)]
    [InlineData(false, true, true, false, false, true)]
    [InlineData(true, false, false, false, false, true)]
    public void AnAsyncBorrowPreservesThePayloadOfAMixedOptionalSubject(bool optionalBorrow, bool awaited, bool optionalFirst,
        bool coalesced = false, bool bindWhole = false, bool unwrapSubject = false)
    {
        var f = new LifetimeFragments();
        var open = (TypeParameter)LendingConventionTests.Type("owned type parameter");
        var optional = f.Optional(open);
        var x = LifetimeFragments.Owned("x", optional, OwnershipKind.Borrowed);
        var alternate = LifetimeFragments.Owned("alternate", open, OwnershipKind.Borrowed);
        var y = LifetimeFragments.Owned("y", open, OwnershipKind.Borrowed);
        var condition = f.Condition();
        var node = condition.Node;
        var first = LifetimeFragments.Ref(x);
        var second = LifetimeFragments.Ref(alternate);
        Expression subject = new SwitchExpression(node, condition,
        [
            new SwitchArm(node, new ComparisonPattern(node, f.Boolean, ComparisonKind.Equal, HandBuiltModel.Literal(f.Boolean, true)),
                null, optionalFirst ? first : second),
            new SwitchArm(node, new CatchAllPattern(node, f.Boolean, null), null, optionalFirst ? second : first),
        ], optional);
        if(coalesced)
        {
            var missing = new VoidLiteralExpression(node, VoidReading.Absence, optional);
            subject = new CoalesceExpression(node, new CoalesceExpression(node, subject, missing, optional), missing, optional);
        }

        if(bindWhole)
        {
            var whole = new LocalVariable("whole", optional) { Ownership = OwnershipKind.Borrowed };
            subject = new SwitchExpression(node, subject,
                [new SwitchArm(node, new CatchAllPattern(node, optional, whole), null, LifetimeFragments.Ref(whole))], optional);
        }

        if(unwrapSubject)
        {
            subject = new CoalesceExpression(node, subject, LifetimeFragments.Ref(y), open);
        }

        var payload = new LocalVariable("payload", open) { Ownership = OwnershipKind.Borrowed };
        Expression fallback = optionalBorrow ? new VoidLiteralExpression(node, VoidReading.Absence, optional) : LifetimeFragments.Ref(y);
        var selection = new SwitchExpression(node, subject,
        [
            new SwitchArm(node, new TypeTestPattern(node, open, payload, open), null, LifetimeFragments.Ref(payload)),
            new SwitchArm(node, new CatchAllPattern(node, optional, null), null, fallback),
        ], optionalBorrow ? optional : open);
        Expression argument = optionalBorrow ? new CoalesceExpression(node, selection, LifetimeFragments.Ref(y), open) : selection;
        var modifiers = new MemberModifiers { IsAsync = true, IsStatic = true };
        var callee = new Method("Use", f.Int32,
            [LendingConventionTests.Declared(optionalBorrow ? optional : open, "borrowed"), new Parameter("n", f.Int32)], modifiers)
        {
            Body = HandBuiltModel.Block(),
        };
        Expression later = awaited ? LifetimeFragments.Drop(f.Local("pending", f.ValueTaskOf(f.Int32))) : HandBuiltModel.Literal(f.Int32, 1);
        var body = HandBuiltModel.Block(LifetimeFragments.Return(CloneFragments.Call(callee, null, 0, argument, later)));
        var caller = new Method("Forward", f.Int32, [x, alternate, y], modifiers) { Body = body };
        using var closing = TypeNameEmitter.Substituting(TypeSubstitution.ForParameters([open], [HandBuiltModel.OwnedStruct("Gauge")]));

        var emitted = Emit(body, caller);

        Assert.Contains("return Use(", emitted);
        Assert.Contains("? x :", emitted);
        Assert.Contains("MistAsyncOptionalLoan<Gauge>.FromStandalone((() => ref alternate.Value))", emitted);
        Assert.Matches(@"MistAsyncOptionalLoan<Gauge>\.FromStandalone\(\(\(\) => ref __e\d+\.Member\)", emitted);
        Assert.Contains("MistAsyncOptionalLoan<Gauge>.FromStandalone((() => ref y.Value))", emitted);
        Assert.Equal((coalesced ? 2 : 0) + (optionalBorrow ? 1 : 0) + (unwrapSubject ? 1 : 0), emitted.Split(".WhenPresent()", StringSplitOptions.None).Length - 1);
        Assert.Contains(awaited ? ", await pending)" : ", 1)", emitted);
        Assert.DoesNotContain("Restoring(", emitted);
        Assert.DoesNotContain("LendCopy", emitted);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnExplicitOptionalInjectionKeepsTheSelectedStorage(bool optionalBorrow)
    {
        var f = new LifetimeFragments();
        var open = (TypeParameter)LendingConventionTests.Type("owned type parameter");
        var optional = f.Optional(open);
        var first = LifetimeFragments.Owned("first", open, OwnershipKind.Borrowed);
        var second = LifetimeFragments.Owned("second", open, OwnershipKind.Borrowed);
        var selection = Select(f, f.Condition(), LifetimeFragments.Ref(first), LifetimeFragments.Ref(second));
        var node = selection.Node;
        var cast = new CastExpression(node, selection, optional, [], optional);
        var payload = new LocalVariable("payload", open) { Ownership = OwnershipKind.Borrowed };
        var test = new IsPatternExpression(node, cast, new TypeTestPattern(node, open, payload, open), f.Boolean);
        var modifiers = new MemberModifiers { IsAsync = true, IsStatic = true };
        var callee = new Method("Use", f.Int32, [LendingConventionTests.Declared(optionalBorrow ? optional : open, "borrowed")], modifiers)
        {
            Body = HandBuiltModel.Block(),
        };
        var call = CloneFragments.Call(callee, null, 0, LifetimeFragments.Ref(payload));
        var body = HandBuiltModel.Block(new IfStatement(
            test, HandBuiltModel.Block(LifetimeFragments.Return(call)), null, conditionBinds: true));
        var caller = new Method("Forward", f.Int32, [first, second], modifiers) { Body = body };
        using var closing = TypeNameEmitter.Substituting(TypeSubstitution.ForParameters([open], [HandBuiltModel.OwnedStruct("Gauge")]));

        var emitted = Emit(body, caller);

        Assert.Contains("MistAsyncOptionalLoan<Gauge>.FromStandalone((() => ref first.Value))", emitted);
        Assert.Contains("MistAsyncOptionalLoan<Gauge>.FromStandalone((() => ref second.Value))", emitted);
        Assert.Matches(@"Use\((new MistAsyncLoan<Gauge>|MistAsyncOptionalLoan<Gauge>\.FromStandalone)\(\(\(\) => ref __e\d+\.Member\)", emitted);
        Assert.DoesNotContain("Restoring(", emitted);
    }
}