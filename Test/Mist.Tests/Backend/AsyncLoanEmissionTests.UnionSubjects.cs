using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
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
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    public void BorrowedUnionArgumentKeepsEachSelectedLocation(bool awaited, bool coalesced, bool tagged = false)
    {
        var f = new LifetimeFragments();
        var open = (TypeParameter)LendingConventionTests.Type("owned type parameter");
        var other = HandBuiltModel.OwnedClass("Other");
        var union = new UnionType([open, other]);
        var optional = f.Optional(open);
        var choiceType = (tagged, coalesced) switch
        {
            (true, _) => new UnionType([open, other, optional.Constituents.First(OptionalUnion.IsVoid)]),
            (_, true) => optional,
            _ => union,
        };
        var native = LifetimeFragments.Owned("native", choiceType, OwnershipKind.Borrowed);
        var alternate = LifetimeFragments.Owned("alternate", open, OwnershipKind.Borrowed);
        var fallback = LifetimeFragments.Owned("fallback", open, OwnershipKind.Borrowed);
        var condition = f.Condition();
        var node = condition.Node;
        Expression choice = new SwitchExpression(node, condition,
        [
            new SwitchArm(node, new ComparisonPattern(node, f.Boolean, ComparisonKind.Equal, HandBuiltModel.Literal(f.Boolean, true)),
                null, LifetimeFragments.Ref(native)),
            new SwitchArm(node, new CatchAllPattern(node, f.Boolean, null), null,
                new ImplicitConversionExpression(node, LifetimeFragments.Ref(alternate), choiceType, [])),
        ], choiceType);
        if(coalesced)
        {
            choice = new CoalesceExpression(node, choice, LifetimeFragments.Ref(fallback), tagged ? union : open);
        }

        var callee = new Method("Use", f.Int32,
            [LendingConventionTests.Declared(union, "borrowed"), new Parameter("n", f.Int32)],
            new MemberModifiers { IsStatic = true })
        { Body = HandBuiltModel.Block() };
        Expression later = awaited ? LifetimeFragments.Drop(f.Local("pending", f.ValueTaskOf(f.Int32))) : HandBuiltModel.Literal(f.Int32, 1);
        var selection = new ImplicitConversionExpression(node, choice, union, []);
        var body = HandBuiltModel.Block(LifetimeFragments.Return(CloneFragments.Call(callee, null, 0, selection, later)));
        var caller = new Method("Forward", f.Int32, [native, alternate, fallback],
            new MemberModifiers { IsAsync = awaited, IsStatic = true })
        { Body = body };
        using var closing = TypeNameEmitter.Substituting(TypeSubstitution.ForParameters([open], [HandBuiltModel.OwnedStruct("Gauge")]));

        var emitted = Emit(body, caller);

        Assert.DoesNotContain("LendCopy", emitted);
        Assert.DoesNotContain("Restoring(", emitted);
        if(awaited)
        {
            var nativeLoan = (tagged, coalesced) switch
            {
                (true, _) => "? native.Value :",
                (_, true) => "? native :",
                _ => "(() => ref native.Value)",
            };
            Assert.Contains(nativeLoan, emitted);
            Assert.Contains("(() => ref alternate.Value)", emitted);
            Assert.Matches(@"(?s)Func<Union_Gauge_Other\.Borrow> (__e\d+) = .*;\s+.* = await pending;\s+return Use\(\1\(\),", emitted);
        }
        else
        {
            var alternateBorrow = (tagged, coalesced) switch
            {
                (true, _) => "new Union_Gauge_Other_Void.Borrow(ref alternate)",
                (_, true) => "new MistOptionalLoan<Gauge>(ref alternate)",
                _ => "new Union_Gauge_Other.Borrow(ref alternate)",
            };
            Assert.Contains(alternateBorrow, emitted);
            Assert.DoesNotContain("Func<", emitted);
        }

        if(coalesced)
        {
            if(tagged)
            {
                Assert.Contains(".IsVoid", emitted);
                Assert.Contains(".WithoutVoid()", emitted);
                if(awaited)
                {
                    Assert.Contains("Union_Gauge_Other_Void.Sharing(", emitted);
                }
                else
                {
                    Assert.Matches(@"new Union_Gauge_Other\.Borrow\(ref __e\d+\.StoredGauge\)", emitted);
                }
            }
            else
            {
                Assert.Contains(awaited ? ".WhenPresent()" : ".Value is not null", emitted);
            }

            Assert.Contains(awaited ? "(() => ref fallback.Value)" : "new Union_Gauge_Other.Borrow(ref fallback)", emitted);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BorrowedUnionArgumentAfterAwaitUsesTheOptionalPatternLocation(bool closedAtCallSite)
    {
        var f = new LifetimeFragments();
        var open = (TypeParameter)LendingConventionTests.Type("owned type parameter");
        var gauge = HandBuiltModel.OwnedStruct("Gauge");
        var lender = LifetimeFragments.Owned("owner", f.Optional(open), OwnershipKind.Borrowed);
        var local = f.Local("owner", f.Optional(gauge), OwnershipKind.Owned);
        IMistType payloadType = closedAtCallSite ? gauge : open;
        var payload = f.Local("payload", payloadType, OwnershipKind.Borrowed);
        var source = closedAtCallSite ? LifetimeFragments.Ref(local) : LifetimeFragments.Ref(lender);
        var node = source.Node;
        var test = new IsPatternExpression(node, source, new TypeTestPattern(node, payloadType, payload, payloadType), f.Boolean);
        var other = HandBuiltModel.OwnedClass("Other");
        var union = new UnionType([open, other]);
        var target = new UnionType([payloadType, other]);
        var callee = new Method("Use", f.Int32,
            [LendingConventionTests.Declared(union, "borrowed"), new Parameter("n", f.Int32)],
            new MemberModifiers { IsStatic = true })
        { Body = HandBuiltModel.Block() };
        var pending = LifetimeFragments.Drop(f.Local("pending", f.ValueTaskOf(f.Int32)));
        var argument = new ImplicitConversionExpression(node, LifetimeFragments.Ref(payload), target, []);
        var call = new InvocationExpression(node, new MethodReferenceExpression(node, callee), [argument, pending], f.Int32, callee, [target, f.Int32]);
        var branch = new IfStatement(test, HandBuiltModel.Block(LifetimeFragments.Return(call)), null, conditionBinds: true);
        var body = closedAtCallSite ? HandBuiltModel.Block(LifetimeFragments.Declare(local, null), branch) : HandBuiltModel.Block(branch);
        var caller = new Method("Forward", f.Int32, closedAtCallSite ? [] : [lender],
            new MemberModifiers { IsAsync = true, IsStatic = true })
        { Body = body };
        using var closing = closedAtCallSite ? null : TypeNameEmitter.Substituting(TypeSubstitution.ForParameters([open], [gauge]));

        var emitted = Emit(body, caller);

        var location = closedAtCallSite ? @"MistOwnership\.PresentPayload\(ref owner\.Value\)\[0\]" : @"owner\.Member";
        Assert.Matches($@"await pending;\s+return Use\(new Union_Gauge_Other\.Borrow\(ref {location}\)", emitted);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    [InlineData(false, false, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, true, true)]
    [InlineData(false, false, false, true, true)]
    public void APatternOnAMixedUnionLendsTheSelectedPayload(bool optionalBorrow, bool asynchronous, bool awaited,
        bool explicitInjection = false, bool widenNative = false)
    {
        var f = new LifetimeFragments();
        var open = (TypeParameter)LendingConventionTests.Type("owned type parameter");
        var other = HandBuiltModel.OwnedClass("Other");
        var original = new UnionType([open, other]);
        var union = widenNative ? new UnionType([open, other, HandBuiltModel.OwnedClass("Extra")]) : original;
        var native = LifetimeFragments.Owned("native", original, OwnershipKind.Borrowed);
        var alternate = LifetimeFragments.Owned("alternate", open, OwnershipKind.Borrowed);
        var fallback = LifetimeFragments.Owned("fallback", open, OwnershipKind.Borrowed);
        var condition = f.Condition();
        var node = condition.Node;
        Expression nativeArm = LifetimeFragments.Ref(native);
        Expression standalone = LifetimeFragments.Ref(alternate);
        if(widenNative)
        {
            nativeArm = new CastExpression(node, nativeArm, union, [], union);
        }

        if(explicitInjection)
        {
            standalone = new CastExpression(node, standalone, union, [], union);
        }

        var subject = new SwitchExpression(node, condition,
        [
            new SwitchArm(node, new ComparisonPattern(node, f.Boolean, ComparisonKind.Equal, HandBuiltModel.Literal(f.Boolean, true)),
                null, nativeArm),
            new SwitchArm(node, new CatchAllPattern(node, f.Boolean, null), null, standalone),
        ], union);
        var payload = new LocalVariable("payload", open) { Ownership = OwnershipKind.Borrowed };
        IMistType target = optionalBorrow ? f.Optional(open) : open;
        var selection = new SwitchExpression(node, subject,
        [
            new SwitchArm(node, new TypeTestPattern(node, open, payload, open), null, flowToTarget(LifetimeFragments.Ref(payload))),
            new SwitchArm(node, new CatchAllPattern(node, union, null), null, flowToTarget(LifetimeFragments.Ref(fallback))),
        ], target);
        var modifiers = new MemberModifiers { IsAsync = asynchronous, IsStatic = true };
        var callee = new Method("Use", f.Int32,
            [LendingConventionTests.Declared(target, "borrowed"), new Parameter("n", f.Int32)], modifiers)
        {
            Body = HandBuiltModel.Block(),
        };
        Expression later = awaited ? LifetimeFragments.Drop(f.Local("pending", f.ValueTaskOf(f.Int32))) : HandBuiltModel.Literal(f.Int32, 1);
        var body = HandBuiltModel.Block(LifetimeFragments.Return(CloneFragments.Call(callee, null, 0, selection, later)));
        var caller = new Method("Forward", f.Int32, [native, alternate, fallback],
            new MemberModifiers { IsAsync = asynchronous || awaited, IsStatic = true })
        { Body = body };
        using var closing = TypeNameEmitter.Substituting(TypeSubstitution.ForParameters([open], [HandBuiltModel.OwnedStruct("Gauge")]));

        var emitted = Emit(body, caller);

        if(asynchronous || awaited)
        {
            Assert.Contains("? native.Value :", emitted);
            Assert.Contains("Union_Gauge_Other.Sharing(", emitted);
            Assert.Contains("(() => ref alternate.Value)", emitted);
            Assert.Matches(@"MistAsyncOptionalLoan<Gauge>\.FromStandalone\(\(\(\) => ref __e\d+\.StoredGauge\)\)", emitted);
            Assert.Equal(asynchronous && !optionalBorrow, emitted.Contains(".AsPlain()", StringComparison.Ordinal));
        }
        else
        {
            var carrier = widenNative ? "Union_Extra_Gauge_Other" : "Union_Gauge_Other";
            Assert.Contains(widenNative ? "native.Value" : "? native :", emitted);
            Assert.Contains($"new {carrier}.Borrow(ref alternate)", emitted);
            Assert.Matches(@"ref __e\d+\.StoredGauge", emitted);
            Assert.Equal(optionalBorrow, emitted.Contains("new MistOptionalLoan<Gauge>", StringComparison.Ordinal));
        }

        if(awaited && !asynchronous)
        {
            Assert.Contains(" = await pending;", emitted);
            Assert.Contains(".Member", emitted);
            Assert.Equal(optionalBorrow, emitted.Contains("new MistOptionalLoan<Gauge>", StringComparison.Ordinal));
        }
        else
        {
            Assert.Contains(awaited ? ", await pending)" : ", 1)", emitted);
        }

        Assert.DoesNotContain("Restoring(", emitted);
        Assert.DoesNotContain("LendCopy", emitted);

        Expression flowToTarget(Expression reference)
        {
            return optionalBorrow ? new ImplicitConversionExpression(node, reference, target, []) : reference;
        }
    }
}