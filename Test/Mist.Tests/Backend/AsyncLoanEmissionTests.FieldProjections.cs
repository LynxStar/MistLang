using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel.Construction.Binding;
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
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, true, true)]
    [InlineData(false, false, true)]
    public void AUnionBorrowProjectsTheSelectedOptionalOwnerField(bool asynchronous, bool awaitedArgument, bool referenceOwner = false)
    {
        var f = new LifetimeFragments();
        var gauge = HandBuiltModel.OwnedStruct("Gauge");
        var open = (TypeParameter)LendingConventionTests.Type("owned type parameter");
        MemberType holder = referenceOwner ? HandBuiltModel.OwnedClass("Holder") : HandBuiltModel.OwnedStruct("Holder");
        var field = new Field("Gauge", gauge, default, default) { DeclaringType = holder };
        var owner = f.Local("owner", f.Optional(holder), OwnershipKind.Owned);
        var alternate = f.Local("alternate", gauge, OwnershipKind.Owned);
        var condition = f.Condition();
        var node = condition.Node;
        var access = new MemberAccessExpression(node, LifetimeFragments.Ref(owner), field.Name, f.Optional(gauge),
            isConditional: true, member: new FieldResult(field, holder, []));
        var selected = new CoalesceExpression(node, access, LifetimeFragments.Ref(alternate), gauge);
        var other = HandBuiltModel.OwnedClass("Other");
        var union = new UnionType([open, other]);
        var choice = new SwitchExpression(node, condition,
        [
            new SwitchArm(node, new ComparisonPattern(node, f.Boolean, ComparisonKind.Equal, HandBuiltModel.Literal(f.Boolean, true)),
                null, new ImplicitConversionExpression(node, selected, union, [])),
            new SwitchArm(node, new CatchAllPattern(node, f.Boolean, null), null, new NewExpression(node, other, [], null, [], [])),
        ], union);
        var callee = new Method("Use", f.Int32, [LendingConventionTests.Declared(union, "borrowed"), new Parameter("n", f.Int32)],
            new MemberModifiers { IsAsync = asynchronous, IsStatic = true })
        { Body = HandBuiltModel.Block() };
        Expression later = awaitedArgument
            ? LifetimeFragments.Drop(f.Local("pending", f.ValueTaskOf(f.Int32)))
            : HandBuiltModel.Literal(f.Int32, 1);
        var call = CloneFragments.Call(callee, null, 0, choice, later);
        var body = HandBuiltModel.Block(LifetimeFragments.Declare(owner, null), LifetimeFragments.Declare(alternate, null), LifetimeFragments.Return(call));
        using var closing = TypeNameEmitter.Substituting(TypeSubstitution.ForParameters([open], [gauge]));

        var emitted = Emit(body);

        if(asynchronous || awaitedArgument)
        {
            Assert.Contains(referenceOwner ? "(owner) is { }" : "MistAsyncOptionalLoan<Holder>.FromOptional((() => ref owner.Value))", emitted);
            Assert.Matches(referenceOwner ? @"FromStandalone\(\(\) => ref __e\d+\.Gauge\)" : @"FromStandalone\(\(\) => ref __e\d+\.Member\.Gauge\)", emitted);
            Assert.Contains("() => ref alternate.Value", emitted);
        }
        else
        {
            Assert.Contains(referenceOwner ? "(owner) is { }" : "new MistOptionalLoan<Holder>(ref owner)", emitted);
            Assert.Matches(referenceOwner ? @"new MistOptionalLoan<Gauge>\(ref __e\d+\.Gauge\)" : @"new MistOptionalLoan<Gauge>\(ref __e\d+\.Member\.Gauge\)", emitted);
            Assert.Contains("new Union_Gauge_Other.Borrow(ref alternate)", emitted);
        }

        Assert.DoesNotContain("HoldStandalone(", emitted);
        Assert.DoesNotContain("Restoring(", emitted);
    }

    [Fact]
    public void AnAsyncPlainBorrowProjectsTheFieldOfANarrowedPatternOwner()
    {
        var f = new LifetimeFragments();
        var gauge = HandBuiltModel.OwnedStruct("Gauge");
        var holder = HandBuiltModel.OwnedStruct("Holder");
        var field = new Field("Gauge", gauge, default, default) { DeclaringType = holder };
        var owner = f.Local("owner", f.Optional(holder), OwnershipKind.Owned);
        var binding = f.Local("payload", holder, OwnershipKind.Borrowed);
        var node = HandBuiltModel.Node();
        var conditional = new IsPatternExpression(node, LifetimeFragments.Ref(owner),
            new TypeTestPattern(node, holder, binding, holder), f.Boolean);
        var access = new MemberAccessExpression(node, LifetimeFragments.Ref(binding), field.Name, gauge,
            member: new FieldResult(field, holder, []));
        var callee = new Method("Use", f.Int32, [LendingConventionTests.Declared(gauge, "borrowed")],
            new MemberModifiers { IsAsync = true, IsStatic = true })
        { Body = HandBuiltModel.Block() };
        var call = CloneFragments.Call(callee, null, 0, access);
        var body = HandBuiltModel.Block(LifetimeFragments.Declare(owner, null),
            new IfStatement(conditional, HandBuiltModel.Block(LifetimeFragments.Return(call)), null, conditionBinds: true));

        var emitted = Emit(body);

        Assert.Contains("new MistAsyncLoan<Gauge>((() => ref MistOwnership.PresentPayload(ref owner.Value)[0].Gauge))", emitted);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFieldOfASwitchResultBorrowsFromTheSelectedOwner(bool asynchronous)
    {
        var f = new LifetimeFragments();
        var gauge = HandBuiltModel.OwnedStruct("Gauge");
        var holder = HandBuiltModel.OwnedStruct("Holder");
        var field = new Field("Gauge", gauge, default, default) { DeclaringType = holder };
        var owner = f.Local("owner", holder, OwnershipKind.Owned);
        var alternate = f.Local("alternate", holder, OwnershipKind.Owned);
        var choice = Select(f, f.Condition(), LifetimeFragments.Ref(owner), LifetimeFragments.Ref(alternate));
        var access = new MemberAccessExpression(choice.Node, choice, field.Name, gauge, member: new FieldResult(field, holder, []));
        var callee = new Method("Use", f.Int32, [LendingConventionTests.Declared(gauge, "borrowed")],
            new MemberModifiers { IsAsync = asynchronous, IsStatic = true })
        { Body = HandBuiltModel.Block() };
        var call = CloneFragments.Call(callee, null, 0, access);
        var body = HandBuiltModel.Block(LifetimeFragments.Declare(owner, null), LifetimeFragments.Declare(alternate, null), LifetimeFragments.Return(call));

        var emitted = Emit(body);

        Assert.Contains(asynchronous ? "() => ref owner.Value" : "new MistOptionalLoan<Holder>(ref owner)", emitted);
        Assert.Contains(asynchronous ? "() => ref alternate.Value" : "new MistOptionalLoan<Holder>(ref alternate)", emitted);
        Assert.Contains(".Member.Gauge", emitted);
    }
}