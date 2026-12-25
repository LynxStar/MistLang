using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using Mist.Tests.ProgramAnalysis;

namespace Mist.Tests.Backend;

public sealed partial class AsyncLoanEmissionTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void AScopedCarrierLoanKeepsTheSelectedLenderThroughNarrowing(bool union, bool asynchronous)
    {
        var f = new LifetimeFragments();
        var gauge = HandBuiltModel.OwnedStruct("Gauge");
        var holder = HandBuiltModel.OwnedStruct("Holder");
        var owner = f.Local("owner", f.Optional(holder), OwnershipKind.Owned);
        var fallback = f.Local("fallback", gauge, OwnershipKind.Owned);
        var alternate = f.Local("alternate", gauge, OwnershipKind.Owned);
        var field = new Field("Gauge", gauge, default, default) { DeclaringType = holder };
        var condition = f.Condition();
        var node = condition.Node;
        var access = new MemberAccessExpression(node, LifetimeFragments.Ref(owner), field.Name, f.Optional(gauge),
            isConditional: true, member: new FieldResult(field, holder, []));
        var selected = new CoalesceExpression(node, access, LifetimeFragments.Ref(fallback), gauge);
        var choice = Select(f, condition, selected, LifetimeFragments.Ref(alternate));
        IMistType carrier = union ? new UnionType([gauge, HandBuiltModel.OwnedClass("Other")]) : f.Optional(gauge);
        var lease = f.Local("lease", carrier, OwnershipKind.Borrowed);
        var payload = f.Local("payload", gauge, OwnershipKind.Borrowed);
        var narrow = new IsPatternExpression(node, LifetimeFragments.Ref(lease),
            new TypeTestPattern(node, gauge, payload, gauge), f.Boolean);
        var open = (TypeParameter)LendingConventionTests.Type("owned type parameter");
        var use = new Method("Forward", f.Int32, [LendingConventionTests.Declared(f.Optional(open), "borrowed")],
            new MemberModifiers { IsAsync = asynchronous, IsStatic = true })
        { Body = HandBuiltModel.Block() };
        var call = CloneFragments.Call(use, null, 0, LifetimeFragments.Ref(payload));
        var body = HandBuiltModel.Block(LifetimeFragments.Declare(owner, null), LifetimeFragments.Declare(fallback, null),
            LifetimeFragments.Declare(alternate, null), LifetimeFragments.Declare(lease, new ImplicitConversionExpression(node, choice, carrier, [])),
            new IfStatement(narrow, HandBuiltModel.Block(new ExpressionStatement(call)), null, conditionBinds: true));
        using var closing = TypeNameEmitter.Substituting(TypeSubstitution.ForParameters([open], [gauge]));

        var emitted = Emit(body);

        Assert.Contains("var lease = ", emitted);
        Assert.Contains(asynchronous ? "() => ref alternate.Value" : "ref alternate)", emitted);
        Assert.Contains(".Member.Gauge", emitted);
        var holderName = union && asynchronous ? "lease.Value" : "lease";
        Assert.Contains(union ? $"{holderName}.StoredGauge" : "lease.Member", emitted);
        Assert.DoesNotContain("LendCopy(", emitted);
        Assert.DoesNotContain("Restoring(", emitted);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, false, true)]
    public void ASynchronousReceiverReacquiresItsFieldAfterAnAwaitedArgument(bool pattern, bool optionalField, bool selectPattern = false)
    {
        var f = new LifetimeFragments();
        var gauge = HandBuiltModel.OwnedStruct("Gauge");
        var holder = HandBuiltModel.OwnedStruct("Holder");
        var owner = f.Local("owner", f.Optional(holder), OwnershipKind.Owned);
        var alternate = f.Local("alternate", owner.Type, OwnershipKind.Owned);
        var fallback = f.Local("fallback", gauge, OwnershipKind.Owned);
        var binding = f.Local("bound", holder, OwnershipKind.Borrowed);
        var node = HandBuiltModel.Node();
        var field = new Field("Gauge", optionalField ? f.Optional(gauge) : gauge, default, default) { DeclaringType = holder };
        var member = new FieldResult(field, holder, []);
        var choice = Select(f, f.Condition(), LifetimeFragments.Ref(owner), LifetimeFragments.Ref(alternate));
        var access = new MemberAccessExpression(node, choice, field.Name, f.Optional(gauge), isConditional: true, member: member);
        Expression receiver = pattern
            ? new MemberAccessExpression(node, LifetimeFragments.Ref(binding), field.Name, gauge, member: member)
            : new CoalesceExpression(node, access, LifetimeFragments.Ref(fallback), gauge);
        var bump = new Method("Bump", f.Int32, [new Parameter("by", f.Int32)], default) { DeclaringType = gauge, Body = HandBuiltModel.Block() };
        var pending = LifetimeFragments.Drop(f.Local("pending", f.ValueTaskOf(f.Int32)));
        var call = LifetimeFragments.Return(CloneFragments.Call(bump, receiver, 0, pending));
        var test = new IsPatternExpression(node, selectPattern ? choice : LifetimeFragments.Ref(owner),
            new TypeTestPattern(node, holder, binding, holder), f.Boolean);
        var body = HandBuiltModel.Block(LifetimeFragments.Declare(owner, null), LifetimeFragments.Declare(alternate, null),
            LifetimeFragments.Declare(fallback, null), pattern ? new IfStatement(test, HandBuiltModel.Block(call), null, conditionBinds: true) : call);

        var emitted = Emit(body);

        if(selectPattern)
        {
            Assert.Matches(@"(?s)ref owner\.Value.*ref alternate\.Value.*is var (__e\d+).*await pending;\s+return \1\.Member\.Gauge\.Bump\(", emitted);
        }
        else if(pattern)
        {
            Assert.Matches(@"int (__e\d+) = await pending;\s+return MistOwnership\.PresentPayload\(ref owner\.Value\)\[0\]\.Gauge\.Bump\(\1\);", emitted);
        }
        else
        {
            Assert.Contains(optionalField ? "MistAsyncOptionalLoan<Gauge>.FromOptional" : "MistAsyncOptionalLoan<Gauge>.FromStandalone", emitted);
            Assert.Contains("() => ref owner.Value", emitted);
            Assert.Contains("() => ref alternate.Value", emitted);
            Assert.Matches(@"(?s)var (__e\d+) = .*\.Member\.Gauge.*\(\) => ref fallback\.Value.*;\s+int (__e\d+) = await pending;\s+return \(\1\.Member\)\.Bump\(\2\);", emitted);
        }
    }

    [Fact]
    public void AnAwaitBetweenAReborrowAndItsUseKeepsTheOriginalProjection()
    {
        var f = new LifetimeFragments();
        var gauge = HandBuiltModel.OwnedStruct("Gauge");
        var owner = f.Local("owner", f.Optional(gauge), OwnershipKind.Owned);
        var alternate = f.Local("alternate", gauge, OwnershipKind.Owned);
        var first = f.Local("first", gauge, OwnershipKind.Borrowed);
        var second = f.Local("second", gauge, OwnershipKind.Borrowed);
        var source = new CoalesceExpression(HandBuiltModel.Node(), LifetimeFragments.Ref(owner), LifetimeFragments.Ref(alternate), gauge);
        var bump = new Method("Bump", f.Int32, [], default) { DeclaringType = gauge, Body = HandBuiltModel.Block() };
        var body = HandBuiltModel.Block(LifetimeFragments.Declare(owner, null), LifetimeFragments.Declare(alternate, null),
            LifetimeFragments.Declare(first, source), LifetimeFragments.Declare(second, LifetimeFragments.Ref(first)),
            new ExpressionStatement(LifetimeFragments.Drop(f.Local("pending", f.Task))),
            LifetimeFragments.Return(CloneFragments.Call(bump, LifetimeFragments.Ref(second), 0)));

        var emitted = Emit(body);

        Assert.Contains("() => ref owner.Value", emitted);
        Assert.Contains("() => ref alternate.Value", emitted);
        Assert.Matches(@"(?s)var second = .*ref first\.Value.*await pending;.*return second\.Value\.Bump\(\);", emitted);
        Assert.DoesNotContain("__CopyOwned", emitted);
    }

    [Fact]
    public void ADeferredUnionSelectionCanReborrowAScopedCarrier()
    {
        var f = new LifetimeFragments();
        var gauge = HandBuiltModel.OwnedStruct("Gauge");
        var other = HandBuiltModel.OwnedClass("Other");
        var carrier = new UnionType([gauge, other]);
        var owner = f.Local("owner", gauge, OwnershipKind.Owned);
        var fresh = f.Local("fresh", gauge, OwnershipKind.Owned);
        var first = f.Local("first", carrier, OwnershipKind.Borrowed);
        var node = HandBuiltModel.Node();
        var loan = new ImplicitConversionExpression(node, LifetimeFragments.Ref(owner), carrier, []);
        var selection = Select(f, f.Condition(), LifetimeFragments.Ref(first),
            new ImplicitConversionExpression(node, LifetimeFragments.Ref(fresh), carrier, []));
        var open = (TypeParameter)LendingConventionTests.Type("owned type parameter");
        var callee = new Method("Forward", f.Int32,
            [LendingConventionTests.Declared(new UnionType([open, other]), "borrowed"), new Parameter("n", f.Int32)],
            new MemberModifiers { IsStatic = true })
        { Body = HandBuiltModel.Block() };
        var pending = LifetimeFragments.Drop(f.Local("pending", f.ValueTaskOf(f.Int32)));
        var call = new InvocationExpression(node, new MethodReferenceExpression(node, callee), [selection, pending], f.Int32, callee, [carrier, f.Int32]);
        var body = HandBuiltModel.Block(LifetimeFragments.Declare(owner, null), LifetimeFragments.Declare(fresh, null),
            LifetimeFragments.Declare(first, loan), LifetimeFragments.Return(call));

        var emitted = Emit(body);

        Assert.Contains("() => ref owner.Value", emitted);
        Assert.Contains("() => ref fresh.Value", emitted);
        Assert.DoesNotContain("() => ref first)", emitted);
        Assert.Matches(@"(?s)first\.Value.*int (__e\d+) = await pending;\s+return Forward\(__e\d+\(\), \1\);", emitted);
    }

    [Fact]
    public void ACoalescedStructReceiverCallsOnTheSelectedField()
    {
        var f = new LifetimeFragments();
        var gauge = HandBuiltModel.OwnedStruct("Gauge");
        var holder = HandBuiltModel.OwnedStruct("Holder");
        var owner = f.Local("owner", f.Optional(holder), OwnershipKind.Owned);
        var fallback = f.Local("fallback", gauge, OwnershipKind.Owned);
        var node = HandBuiltModel.Node();
        var field = new Field("Gauge", gauge, default, default) { DeclaringType = holder };
        var access = new MemberAccessExpression(node, LifetimeFragments.Ref(owner), field.Name, f.Optional(gauge),
            isConditional: true, member: new FieldResult(field, holder, []));
        var receiver = new CoalesceExpression(node, access, LifetimeFragments.Ref(fallback), gauge);
        var bump = new Method("Bump", f.Int32, [], default) { DeclaringType = gauge, Body = HandBuiltModel.Block() };
        var call = CloneFragments.Call(bump, receiver, 0);
        var body = HandBuiltModel.Block(LifetimeFragments.Declare(owner, null), LifetimeFragments.Declare(fallback, null), LifetimeFragments.Return(call));

        var emitted = Emit(body);

        Assert.Matches(@"PresentPayload\(ref owner\) is \{ IsEmpty: false \} (__e\d+) \? ref \1\[0\]\.Gauge : ref fallback\)\)\.Bump\(", emitted);
    }
}