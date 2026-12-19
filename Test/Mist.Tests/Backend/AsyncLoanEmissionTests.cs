using System.Text.RegularExpressions;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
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

[Trait("Tier", "2")]
public sealed partial class AsyncLoanEmissionTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void AnAsyncCallBorrowsTheSelectedLenderAcrossALaterAwait(bool coalescing, bool freshFallback)
    {
        var f = new LifetimeFragments();
        var type = HandBuiltModel.OwnedStruct("Gauge");
        var left = f.Local("first", coalescing ? f.Optional(type) : type);
        var right = f.Local("other", type);
        var node = HandBuiltModel.Node();
        Expression fallback = freshFallback ? new NewExpression(node, type, [], null, [], []) : LifetimeFragments.Ref(right);
        Expression selected = coalescing
            ? new CoalesceExpression(node, LifetimeFragments.Ref(left), fallback, type)
            : Select(f, f.Condition(), LifetimeFragments.Ref(left), fallback);
        var method = new Method("Use", f.Int32, [LendingConventionTests.Declared(type, "borrowed"), new Parameter("n", f.Int32)],
            new MemberModifiers { IsAsync = true, IsStatic = true })
        {
            Body = HandBuiltModel.Block(),
        };
        var pending = f.Local("pending", f.ValueTaskOf(f.Int32));
        var call = CloneFragments.Call(method, null, 0, selected, LifetimeFragments.Drop(pending));
        var body = HandBuiltModel.Block(LifetimeFragments.Declare(left, null), LifetimeFragments.Declare(right, null), LifetimeFragments.Return(call));

        var emitted = Emit(body);

        var fallbackLoan = freshFallback
            ? "MistAsyncOptionalLoan<Gauge>.HoldStandalone(new Gauge())"
            : "MistAsyncOptionalLoan<Gauge>.FromStandalone((() => ref other.Value))";
        Assert.Contains(fallbackLoan, emitted);
        Assert.Contains(".AsPlain(), await pending)", emitted);
        Assert.DoesNotContain("Restoring(", emitted);
        if(coalescing)
        {
            Assert.Contains("MistAsyncOptionalLoan<Gauge>.FromOptional((() => ref first.Value))).WhenPresent() ?? ", emitted);
        }
        else
        {
            Assert.Contains("MistAsyncOptionalLoan<Gauge>.FromStandalone((() => ref first.Value))", emitted);
        }
    }

    [Fact]
    public void AnOwningGenericParameterUsesTheSameCellBeforeAndAfterAnAsyncLoan()
    {
        var f = new LifetimeFragments();
        var open = LendingConventionTests.Type("owned type parameter");
        var lender = LifetimeFragments.Owned("owner", open);
        var borrowed = LendingConventionTests.Declared(open, "borrowed");
        var modifiers = new MemberModifiers { IsAsync = true, IsStatic = true };
        var use = new Method("Use", f.Int32, [borrowed], modifiers) { Body = HandBuiltModel.Block() };
        var observe = new Method("Observe", f.Int32, [borrowed], new MemberModifiers { IsStatic = true });
        var loan = CloneFragments.Call(use, null, 0, LifetimeFragments.Ref(lender));
        var body = HandBuiltModel.Block(new ExpressionStatement(loan), LifetimeFragments.Return(CloneFragments.Call(observe, null, 0, LifetimeFragments.Ref(lender))));
        var caller = new Method("Forward", f.Int32, [lender], modifiers) { Body = body };
        var type = TypeNameEmitter.EmitInferable(open);

        var emitted = Emit(body, caller);

        Assert.Contains($"var __e1 = new System.Runtime.CompilerServices.StrongBox<{type}>(owner);", emitted);
        Assert.Contains($"Use(new MistAsyncLoan<{type}>((() => ref __e1.Value)))", emitted);
        Assert.Contains("Observe(ref __e1.Value)", emitted);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ALoanSharesTheLocationWithALaterBorrowedArgument(bool coalescing)
    {
        var f = new LifetimeFragments();
        var gauge = HandBuiltModel.OwnedStruct("Gauge");
        var optional = f.Optional(gauge);
        var first = f.Local("first", coalescing ? optional : gauge);
        var other = f.Local("other", gauge);
        var alternate = f.Local("alternate", gauge);
        var modifiers = new MemberModifiers { IsAsync = true, IsStatic = true };
        var use = new Method("Use", f.Int32, [LendingConventionTests.Declared(coalescing ? gauge : optional, "borrowed"),
            LendingConventionTests.Declared(gauge, "borrowed")], modifiers)
        { Body = HandBuiltModel.Block() };
        var touch = new Method("Touch", f.Boolean, [LendingConventionTests.Declared(first.Type, "borrowed")], new MemberModifiers { IsStatic = true });
        var firstReference = LifetimeFragments.Ref(first);
        Expression source = coalescing ? new CoalesceExpression(firstReference.Node, firstReference, LifetimeFragments.Ref(other), gauge) : firstReference;
        var later = Select(f, CloneFragments.Call(touch, null, 0, LifetimeFragments.Ref(first)),
            LifetimeFragments.Ref(other), LifetimeFragments.Ref(alternate));
        var call = CloneFragments.Call(use, null, 0, source, later);
        var body = HandBuiltModel.Block(LifetimeFragments.Declare(first, null), LifetimeFragments.Declare(other, null),
            LifetimeFragments.Declare(alternate, null), LifetimeFragments.Return(call));

        var emitted = Emit(body);

        var sourceKind = coalescing ? "FromOptional" : "FromStandalone";
        Assert.Contains($"MistAsyncOptionalLoan<Gauge>.{sourceKind}((() => ref first.Value))", emitted);
        var siblingCall = coalescing ? "Touch(new MistOptionalLoan<Gauge>(ref first.Value))" : "Touch(ref first.Value)";
        Assert.Matches($@"{Regex.Escape(siblingCall)}.*other.Value.*alternate.Value", emitted);
        Assert.DoesNotContain("MistOwnership.Filled", emitted);
        Assert.DoesNotContain("MistOwnership.Restoring", emitted);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ALoanSharesTheLocationWithAnExpandedArgument(bool tuple)
    {
        var f = new LifetimeFragments();
        var gauge = HandBuiltModel.OwnedStruct("Gauge");
        var first = f.Local("first", gauge);
        var optional = f.Optional(gauge);
        var rest = new Parameter("rest", tuple ? new TupleType([f.Int32, f.Int32]) : SizedSequenceTypes.ArrayOf(f.Int32, null)) { IsFlattened = true };
        var use = new Method("Use", f.Int32, [LendingConventionTests.Declared(optional, "borrowed"), rest],
            new MemberModifiers { IsAsync = true, IsStatic = true })
        { Body = HandBuiltModel.Block() };
        var touch = new Method("Touch", f.Int32, [LendingConventionTests.Declared(gauge, "borrowed")], new MemberModifiers { IsStatic = true });
        var call = CloneFragments.Call(use, null, 0, LifetimeFragments.Ref(first), HandBuiltModel.Literal(f.Int32, 1L),
            CloneFragments.Call(touch, null, 0, LifetimeFragments.Ref(first)));
        var body = HandBuiltModel.Block(LifetimeFragments.Declare(first, null), LifetimeFragments.Return(call));

        var emitted = Emit(body);

        Assert.Contains("Use(MistAsyncOptionalLoan<Gauge>.FromStandalone((() => ref first.Value)), ", emitted);
        Assert.Contains("Touch(ref first.Value)", emitted);
        Assert.DoesNotContain("MistOwnership.Filled", emitted);
        Assert.DoesNotContain("MistOwnership.Restoring", emitted);
    }

    [Fact]
    public void AFieldSelectedForAnAsyncCallRequiresTheFieldLoanRewrite()
    {
        var f = new LifetimeFragments();
        var type = HandBuiltModel.OwnedStruct("Gauge");
        var field = OwnedSlotFragments.Hold(f.Box, "Field", type);
        var box = LifetimeFragments.Ref(f.Local("box", f.Box));
        var node = HandBuiltModel.Node();
        var fallback = f.Local("other", type);
        var selected = new SwitchExpression(node, f.Condition(),
        [
            new SwitchArm(node, new ComparisonPattern(node, f.Boolean, ComparisonKind.Equal, HandBuiltModel.Literal(f.Boolean, true)), null, OwnedSlotFragments.Access(box, field)),
            new SwitchArm(node, new CatchAllPattern(node, f.Boolean, null), null, LifetimeFragments.Ref(fallback)),
        ], type);
        var method = new Method("Use", f.Int32, [LendingConventionTests.Declared(type, "borrowed"), new Parameter("n", f.Int32)],
            new MemberModifiers { IsAsync = true, IsStatic = true })
        {
            Body = HandBuiltModel.Block(),
        };
        var pending = f.Local("pending", f.ValueTaskOf(f.Int32));
        var call = CloneFragments.Call(method, null, 0, selected, LifetimeFragments.Drop(pending));
        var body = HandBuiltModel.Block(LifetimeFragments.Declare(fallback, null), LifetimeFragments.Return(call));
        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();
        using var lifetimes = LifetimeLowering.Enter(LifetimePlan.Empty);

        BodyEmitter.EmitBlock(body, writer, diagnostics);

        var reported = Assert.Single(diagnostics.ToImmutableArray());
        Assert.Equal(BackendDiagnostics.AsyncLenderUnavailable.Number, reported.Number);
        Assert.Equal(new EnumValue("a field cannot supply its storage cell. Move the field value into an owning local, lend that local, then put the value back"), reported.Arguments[1]);
    }

    [Theory]
    [InlineData(true, false, "Gauge?", "MistOwnership.PresentPayload(ref __e1.Value)[0]")]
    [InlineData(false, false, "Union_Gauge_Other", "__e1.Value.StoredGauge")]
    [InlineData(true, true, "Gauge?", "MistOwnership.PresentPayload(ref __e1.Value)[0]")]
    public void AnAsyncGenericBorrowUsesTheMemberOfItsClosedCarrier(bool optional, bool sibling, string carrier, string payload)
    {
        var f = new LifetimeFragments();
        var open = (TypeParameter)LendingConventionTests.Type("owned type parameter");
        var structure = HandBuiltModel.OwnedStruct("Gauge");
        var composite = new UnionType([open, optional ? f.Void : HandBuiltModel.Class("Other")]);
        var parameter = LendingConventionTests.Declared(composite, "borrowed");
        var modifiers = new MemberModifiers { IsAsync = true, IsStatic = true };
        var callee = new Method("Use", f.Int32, sibling ? [parameter, new Parameter("n", f.Int32)] : [parameter], modifiers)
        {
            Body = HandBuiltModel.Block(),
        };
        var lender = LendingConventionTests.Declared(open, "borrowed");
        var touch = new Method("Touch", f.Int32, [lender], new MemberModifiers { IsStatic = true });
        var argument = LifetimeFragments.Ref(lender);
        var call = sibling
            ? CloneFragments.Call(callee, null, 0, argument, CloneFragments.Call(touch, null, 0, LifetimeFragments.Ref(lender)))
            : CloneFragments.Call(callee, null, 0, argument);
        var body = HandBuiltModel.Block(LifetimeFragments.Return(call));
        var caller = new Method("Forward", f.Int32, [lender], modifiers) { Body = body };
        using var closing = TypeNameEmitter.Substituting(TypeSubstitution.ForParameters([open], [structure]));
        var diagnostics = new DiagnosticBag();

        var emitted = Emit(body, caller);

        var parameterType = optional ? "MistAsyncOptionalLoan<Gauge>" : $"System.Runtime.CompilerServices.StrongBox<{carrier}>";
        Assert.Equal($"{parameterType} p", ParameterEmitter.Emit([parameter], diagnostics, method: callee));
        Assert.Empty(diagnostics.ToImmutableArray());
        if(optional)
        {
            Assert.Contains("Use(MistAsyncOptionalLoan<Gauge>.FromStandalone((() => ref p.Value))", emitted);
            Assert.Equal(sibling, emitted.Contains(", Touch(ref p.Value)", StringComparison.Ordinal));
            Assert.DoesNotContain("Restoring(", emitted);
            Assert.DoesNotContain("LendCopy", emitted);
            return;
        }

        Assert.Contains($"MistOwnership.Restoring(Use(MistOwnership.HoldCell(new System.Runtime.CompilerServices.StrongBox<{carrier}>(", emitted);
        if(sibling)
        {
            Assert.Contains($"(), out var __e1), MistOwnership.Filled<int, {carrier}>(Touch(ref p.Value), __e1.Value = p.Value))", emitted);
        }

        Assert.Contains($", () => {{ p.Value = {payload}; }})", emitted);
        Assert.DoesNotContain("LendCopy", emitted);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AGenericOptionalLoanPreservesTheSelectedOrNarrowedLender(bool narrowed)
    {
        var f = new LifetimeFragments();
        var open = (TypeParameter)LendingConventionTests.Type("owned type parameter");
        var gauge = HandBuiltModel.OwnedStruct("Gauge");
        var optional = f.Optional(open);
        var modifiers = new MemberModifiers { IsAsync = true, IsStatic = true };
        var use = new Method("Use", f.Int32, [LendingConventionTests.Declared(optional, "borrowed")], modifiers)
        {
            Body = HandBuiltModel.Block(),
        };
        var lender = LendingConventionTests.Declared(narrowed ? optional : open, "borrowed");
        var right = LifetimeFragments.Owned("other", open, OwnershipKind.Borrowed);
        var reference = LifetimeFragments.Ref(lender);
        var payload = new LocalVariable("payload", open) { Ownership = OwnershipKind.Borrowed };
        var choice = Select(f, f.Condition(),
            new ImplicitConversionExpression(reference.Node, reference, optional, []),
            new ImplicitConversionExpression(reference.Node, LifetimeFragments.Ref(right), optional, []));
        var call = CloneFragments.Call(use, null, 0, narrowed ? LifetimeFragments.Ref(payload) : choice);
        var returned = LifetimeFragments.Return(call);
        var condition = new IsPatternExpression(reference.Node, reference, new TypeTestPattern(reference.Node, open, payload, open), f.Boolean);
        var body = narrowed
            ? HandBuiltModel.Block(new IfStatement(condition, HandBuiltModel.Block(returned), null, conditionBinds: true))
            : HandBuiltModel.Block(returned);
        var caller = new Method("Forward", f.Int32, narrowed ? [lender] : [lender, right], modifiers) { Body = body };
        using var closing = TypeNameEmitter.Substituting(TypeSubstitution.ForParameters([open], [gauge]));

        var emitted = Emit(body, caller);

        if(narrowed)
        {
            Assert.Contains("if (p.Value is Gauge _)", emitted);
            Assert.Contains("Use(MistAsyncOptionalLoan<Gauge>.FromStandalone((() => ref p.Member)))", emitted);
        }
        else
        {
            Assert.Contains("? MistAsyncOptionalLoan<Gauge>.FromStandalone((() => ref p.Value)) :", emitted);
            Assert.Contains("? MistAsyncOptionalLoan<Gauge>.FromStandalone((() => ref other.Value)) :", emitted);
        }

        Assert.DoesNotContain("Restoring(", emitted);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void AGenericAsyncLoanSharesTheNarrowedPayload(bool select, bool later)
    {
        var f = new LifetimeFragments();
        var open = (TypeParameter)LendingConventionTests.Type("owned type parameter");
        var optional = f.Optional(open);
        var lender = LifetimeFragments.Owned("owner", optional, OwnershipKind.Borrowed);
        var other = LifetimeFragments.Owned("other", open, OwnershipKind.Borrowed);
        var payload = new LocalVariable("payload", open) { Ownership = OwnershipKind.Borrowed };
        var reference = LifetimeFragments.Ref(lender);
        var narrowed = LifetimeFragments.Ref(payload);
        var condition = new IsPatternExpression(reference.Node, reference, new TypeTestPattern(reference.Node, open, payload, open), f.Boolean);
        var modifiers = new MemberModifiers { IsAsync = true, IsStatic = true };
        var parameter = LendingConventionTests.Declared(select ? optional : open, "borrowed");
        var use = new Method("Use", f.Int32, later ? [parameter, new Parameter("n", f.Int32)] : [parameter], modifiers)
        {
            Body = HandBuiltModel.Block(),
        };
        var pending = f.Local("pending", f.ValueTaskOf(f.Int32));
        var argument = select ? Select(f, f.Condition(), narrowed, LifetimeFragments.Ref(other)) : (Expression)narrowed;
        var call = CloneFragments.Call(use, null, 0, later ? [argument, LifetimeFragments.Drop(pending)] : [argument]);
        var body = HandBuiltModel.Block(new IfStatement(condition, HandBuiltModel.Block(LifetimeFragments.Return(call)), null, conditionBinds: true));
        var caller = new Method("Forward", f.Int32, [lender, other], modifiers) { Body = body };
        using var closing = TypeNameEmitter.Substituting(TypeSubstitution.ForParameters([open], [HandBuiltModel.OwnedStruct("Gauge")]));

        var emitted = Emit(body, caller);

        Assert.Contains("return Use(", emitted);
        if(select)
        {
            Assert.Contains("? MistAsyncOptionalLoan<Gauge>.FromStandalone((() => ref owner.Member)) :", emitted);
            Assert.Contains("? MistAsyncOptionalLoan<Gauge>.FromStandalone((() => ref other.Value)) :", emitted);
        }
        else
        {
            Assert.Contains("new MistAsyncLoan<Gauge>((() => ref owner.Member))", emitted);
        }

        Assert.Equal(later, emitted.Contains(", await pending)", StringComparison.Ordinal));
        Assert.DoesNotContain("Restoring(", emitted);
        Assert.DoesNotContain("LendCopy", emitted);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void AGenericAsyncCoalesceLoanUsesEitherPayload(bool wrap, bool later)
    {
        var f = new LifetimeFragments();
        var open = (TypeParameter)LendingConventionTests.Type("owned type parameter");
        var optional = f.Optional(open);
        var first = LifetimeFragments.Owned("first", optional, OwnershipKind.Borrowed);
        var second = LifetimeFragments.Owned("second", optional, OwnershipKind.Borrowed);
        var payload = new LocalVariable("payload", open) { Ownership = OwnershipKind.Borrowed };
        var fallback = LifetimeFragments.Ref(second);
        var condition = new IsPatternExpression(fallback.Node, fallback, new TypeTestPattern(fallback.Node, open, payload, open), f.Boolean);
        var choice = new CoalesceExpression(fallback.Node, LifetimeFragments.Ref(first), LifetimeFragments.Ref(payload), open);
        var modifiers = new MemberModifiers { IsAsync = true, IsStatic = true };
        var parameter = LendingConventionTests.Declared(wrap ? optional : open, "borrowed");
        var use = new Method("Use", f.Int32, later ? [parameter, new Parameter("n", f.Int32)] : [parameter], modifiers)
        {
            Body = HandBuiltModel.Block(),
        };
        var touch = new Method("Touch", f.Int32, [LendingConventionTests.Declared(optional, "borrowed")], new MemberModifiers { IsStatic = true });
        var call = CloneFragments.Call(use, null, 0, later ? [choice, CloneFragments.Call(touch, null, 0, LifetimeFragments.Ref(first))] : [choice]);
        var body = HandBuiltModel.Block(new IfStatement(condition, HandBuiltModel.Block(LifetimeFragments.Return(call)), null, conditionBinds: true));
        var caller = new Method("Forward", f.Int32, [first, second], modifiers) { Body = body };
        using var closing = TypeNameEmitter.Substituting(TypeSubstitution.ForParameters([open], [HandBuiltModel.OwnedStruct("Gauge")]));

        var emitted = Emit(body, caller);

        Assert.Contains("Use(((first).WhenPresent() ?? MistAsyncOptionalLoan<Gauge>.FromStandalone((() => ref second.Member)))", emitted);
        Assert.Equal(!wrap, emitted.Contains(".AsPlain()", StringComparison.Ordinal));
        Assert.Equal(later, emitted.Contains("Touch((first.IsStandalone ? new MistOptionalLoan<Gauge>(ref first.Member)", StringComparison.Ordinal));
        Assert.DoesNotContain("Restoring(", emitted);
        Assert.DoesNotContain("LendCopy", emitted);
    }

    [Theory]
    [InlineData("Gauge", "right")]
    [InlineData("Gauge?", "right")]
    [InlineData("Union_Gauge_Other", "right")]
    [InlineData("Gauge", "left")]
    [InlineData("Gauge?", "left")]
    [InlineData("Union_Gauge_Other", "left")]
    [InlineData("Gauge", "switch")]
    [InlineData("Gauge?", "switch")]
    [InlineData("Union_Gauge_Other", "switch")]
    [InlineData("Gauge", "outer switch")]
    [InlineData("Gauge?", "outer switch")]
    [InlineData("Union_Gauge_Other", "outer switch")]
    public void ANestedAsyncSelectionUsesTheSelectedPayload(string carrier, string nesting)
    {
        var f = new LifetimeFragments();
        var open = (TypeParameter)LendingConventionTests.Type("owned type parameter");
        var optional = f.Optional(open);
        var first = LifetimeFragments.Owned("first", optional, OwnershipKind.Borrowed);
        var middle = LifetimeFragments.Owned("middle", optional, OwnershipKind.Borrowed);
        var last = LifetimeFragments.Owned("last", optional, OwnershipKind.Borrowed);
        var payload = new LocalVariable("payload", open) { Ownership = OwnershipKind.Borrowed };
        var reference = LifetimeFragments.Ref(last);
        var node = reference.Node;
        var condition = new IsPatternExpression(node, reference, new TypeTestPattern(node, open, payload, open), f.Boolean);
        var inner = new CoalesceExpression(node, LifetimeFragments.Ref(middle), LifetimeFragments.Ref(payload), open);
        var coalesce = new CoalesceExpression(node, LifetimeFragments.Ref(first), inner, open);
        Expression choice = nesting switch
        {
            "left" => new CoalesceExpression(node, new CoalesceExpression(node, LifetimeFragments.Ref(first), LifetimeFragments.Ref(middle), optional),
                LifetimeFragments.Ref(payload), open),
            "switch" => new CoalesceExpression(node, LifetimeFragments.Ref(first), Select(f, f.Condition(), inner, LifetimeFragments.Ref(payload)), open),
            "outer switch" => Select(f, f.Condition(), coalesce, LifetimeFragments.Ref(payload)),
            _ => coalesce,
        };
        var target = carrier switch
        {
            "Gauge" => (IMistType)open,
            "Gauge?" => optional,
            _ => new UnionType([open, HandBuiltModel.OwnedClass("Other")]),
        };
        var modifiers = new MemberModifiers { IsAsync = true, IsStatic = true };
        var use = new Method("Use", f.Int32, [LendingConventionTests.Declared(target, "borrowed"), new Parameter("n", f.Int32)], modifiers)
        {
            Body = HandBuiltModel.Block(),
        };
        var pending = f.Local("pending", f.ValueTaskOf(f.Int32));
        var call = CloneFragments.Call(use, null, 0, choice, LifetimeFragments.Drop(pending));
        var body = HandBuiltModel.Block(new IfStatement(condition, HandBuiltModel.Block(LifetimeFragments.Return(call)), null, conditionBinds: true));
        var caller = new Method("Forward", f.Int32, [first, middle, last], modifiers) { Body = body };
        using var closing = TypeNameEmitter.Substituting(TypeSubstitution.ForParameters([open], [HandBuiltModel.OwnedStruct("Gauge")]));

        var emitted = Emit(body, caller);

        if(carrier is "Gauge" or "Gauge?")
        {
            Assert.Contains("(first).WhenPresent()", emitted);
            Assert.Contains(nesting == "left" ? "?? middle" : "(middle).WhenPresent()", emitted);
            const string lastLocation = "MistAsyncOptionalLoan<Gauge>.FromStandalone((() => ref last.Member))";
            Assert.Equal(nesting is "switch" or "outer switch" ? 2 : 1, Regex.Matches(emitted, Regex.Escape(lastLocation)).Count);
            Assert.Equal(carrier == "Gauge", emitted.Contains(".AsPlain()", StringComparison.Ordinal));
            Assert.Contains(", await pending)", emitted);
            Assert.DoesNotContain("Restoring(", emitted);
        }
        else
        {
            Assert.Contains($"Use(new System.Runtime.CompilerServices.StrongBox<{carrier}>(", emitted);
            Assert.Contains("(first).WhenPresent()", emitted);
            Assert.Contains(nesting == "left" ? "?? middle" : "(middle).WhenPresent()", emitted);
            Assert.Matches(@"Union_Gauge_Other\.Sharing\(\d+, \(MistOwnership\.LoanLocation<Gauge>\)\(\(\) => ref __e\d+\.Member\)\)", emitted);
            Assert.Contains("(() => ref last.Member)", emitted);
            Assert.Contains(", await pending)", emitted);
            Assert.DoesNotContain("Restoring(", emitted);
        }
    }

    [Theory]
    [InlineData(true, false, false, "Gauge?", "MistOwnership.PresentPayload(ref __e5.Value)[0]")]
    [InlineData(true, true, true, "Gauge?", "MistOwnership.PresentPayload(ref __e5.Value)[0]")]
    [InlineData(false, false, true, "Union_Gauge_Other", "__e5.Value.StoredGauge")]
    [InlineData(false, true, false, "Union_Gauge_Other", "__e5.Value.StoredGauge")]
    public void AMixedAsyncSwitchUsesOnlyTheSelectedLender(bool optional, bool lenderFirst, bool awaited, string carrier, string restored)
    {
        var f = new LifetimeFragments();
        var open = (TypeParameter)LendingConventionTests.Type("owned type parameter");
        var other = HandBuiltModel.Class("Other");
        var target = new UnionType([open, optional ? f.Void : other]);
        var lender = LifetimeFragments.Owned("lender", open, OwnershipKind.Borrowed);
        var reference = LifetimeFragments.Ref(lender);
        var alternative = new Method("MakeOther", other, [], new MemberModifiers { IsStatic = true });
        Expression fallback = optional
            ? new VoidLiteralExpression(reference.Node, VoidReading.Absence, target)
            : CloneFragments.Call(alternative, null, 0);
        var condition = f.Condition();
        var choice = new SwitchExpression(condition.Node, condition,
        [
            new SwitchArm(condition.Node, new ComparisonPattern(condition.Node, f.Boolean, ComparisonKind.Equal, HandBuiltModel.Literal(f.Boolean, true)),
                null, lenderFirst ? reference : fallback),
            new SwitchArm(condition.Node, new CatchAllPattern(condition.Node, f.Boolean, null), null, lenderFirst ? fallback : reference),
        ], target);
        var modifiers = new MemberModifiers { IsAsync = true, IsStatic = true };
        var callee = new Method("Use", f.Int32, [LendingConventionTests.Declared(target, "borrowed"), new Parameter("n", f.Int32)], modifiers)
        {
            Body = HandBuiltModel.Block(),
        };
        var pending = f.Local("pending", f.ValueTaskOf(f.Int32));
        Expression later = awaited ? LifetimeFragments.Drop(pending) : HandBuiltModel.Literal(f.Int32, 1);
        var body = HandBuiltModel.Block(LifetimeFragments.Return(CloneFragments.Call(callee, null, 0, choice, later)));
        var caller = new Method("Forward", f.Int32, [lender], modifiers) { Body = body };
        using var closing = TypeNameEmitter.Substituting(TypeSubstitution.ForParameters([open], [HandBuiltModel.OwnedStruct("Gauge")]));

        var emitted = Emit(body, caller);

        if(optional)
        {
            Assert.Contains("MistAsyncOptionalLoan<Gauge>.FromStandalone((() => ref lender.Value))", emitted);
            Assert.Contains("MistAsyncOptionalLoan<Gauge>.HoldOptional(default)", emitted);
            Assert.Contains(awaited ? ", await pending)" : ", 1)", emitted);
            Assert.DoesNotContain("Restoring(", emitted);
            return;
        }

        Assert.Contains("MistOwnership.Restoring(Use(", emitted);
        Assert.Contains($"MistOwnership.SelectedLoan<{carrier}>.FromLocation<Gauge>((() => ref lender.Value)", emitted);
        Assert.Contains($"new MistOwnership.SelectedLoan<{carrier}>(new System.Runtime.CompilerServices.StrongBox<{carrier}>(", emitted);
        Assert.Contains($"= {restored}", emitted);
        Assert.Contains($".Hold(out var __e1), MistOwnership.Filled<int, {carrier}>({(awaited ? "await pending" : "1")}, __e1.Fill())", emitted);
        Assert.Contains("() => { __e1.Restore(); }", emitted);
        Assert.DoesNotContain("LendCopy", emitted);
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(false, false, false)]
    public void ACoalescedMixedSwitchUsesTheSelectedLender(bool optionalLeft, bool optionalRight, bool awaited)
    {
        var f = new LifetimeFragments();
        var open = (TypeParameter)LendingConventionTests.Type("owned type parameter");
        var optional = f.Optional(open);
        var left = LifetimeFragments.Owned("left", optionalLeft ? optional : open, OwnershipKind.Borrowed);
        var right = LifetimeFragments.Owned("right", optionalRight ? optional : open, OwnershipKind.Borrowed);
        var reference = LifetimeFragments.Ref(left);
        var node = reference.Node;
        var absent = new VoidLiteralExpression(node, VoidReading.Absence, optional);
        var selection = new SwitchExpression(node, f.Condition(),
        [
            new SwitchArm(node, new ComparisonPattern(node, f.Boolean, ComparisonKind.Equal, HandBuiltModel.Literal(f.Boolean, true)), null, absent),
            new SwitchArm(node, new CatchAllPattern(node, f.Boolean, null), null, reference),
        ], optional);
        var choice = new CoalesceExpression(node, selection, LifetimeFragments.Ref(right), optionalRight ? optional : open);
        var modifiers = new MemberModifiers { IsAsync = true, IsStatic = true };
        var callee = new Method("Use", f.Int32, [LendingConventionTests.Declared(optional, "borrowed"), new Parameter("n", f.Int32)], modifiers)
        {
            Body = HandBuiltModel.Block(),
        };
        var pending = f.Local("pending", f.ValueTaskOf(f.Int32));
        Expression later = awaited ? LifetimeFragments.Drop(pending) : HandBuiltModel.Literal(f.Int32, 1);
        var body = HandBuiltModel.Block(LifetimeFragments.Return(CloneFragments.Call(callee, null, 0, choice, later)));
        var caller = new Method("Forward", f.Int32, [left, right], modifiers) { Body = body };
        using var closing = TypeNameEmitter.Substituting(TypeSubstitution.ForParameters([open], [HandBuiltModel.OwnedStruct("Gauge")]));

        var emitted = Emit(body, caller);

        Assert.Contains("MistAsyncOptionalLoan<Gauge>.HoldOptional(default)", emitted);
        Assert.Contains(optionalLeft ? "? left :" : "? MistAsyncOptionalLoan<Gauge>.FromStandalone((() => ref left.Value)) :", emitted);
        Assert.Contains(optionalRight ? ".WhenPresent() ?? right" : ".WhenPresent() ?? MistAsyncOptionalLoan<Gauge>.FromStandalone((() => ref right.Value))", emitted);
        Assert.Contains(awaited ? ", await pending)" : ", 1)", emitted);
        Assert.DoesNotContain("Restoring(", emitted);
    }

    [Theory]
    [InlineData(true, true, false, false)]
    [InlineData(true, false, true, false)]
    [InlineData(false, false, false, false)]
    [InlineData(true, true, false, true)]
    [InlineData(true, true, false, true, "coalesce")]
    [InlineData(true, true, false, false, "switch")]
    [InlineData(false, false, false, false, "coalesce")]
    [InlineData(false, false, false, true, "switch")]
    [InlineData(false, true, false, false, "coalesce")]
    [InlineData(false, true, false, false, "switch")]
    public void AnAsyncCoalesceLoanUsesAnArmBoundPayload(bool optionalFallback, bool awaited, bool bareAbsence, bool ownsSubject, string subjectSelection = "direct")
    {
        var f = new LifetimeFragments();
        var open = (TypeParameter)LendingConventionTests.Type("owned type parameter");
        var optional = f.Optional(open);
        var left = LifetimeFragments.Owned("left", optional, ownsSubject ? OwnershipKind.Owned : OwnershipKind.Borrowed);
        var right = LifetimeFragments.Owned("right", optionalFallback ? optional : open, OwnershipKind.Borrowed);
        var alternate = LifetimeFragments.Owned("alternate", optional, ownsSubject ? OwnershipKind.Owned : OwnershipKind.Borrowed);
        var first = LifetimeFragments.Ref(left);
        var node = first.Node;
        var directSubject = subjectSelection == "direct";
        Expression subject = subjectSelection switch
        {
            "coalesce" => new CoalesceExpression(node, first, LifetimeFragments.Ref(alternate), optional),
            "switch" => Select(f, f.Condition(), first, LifetimeFragments.Ref(alternate)),
            _ => first,
        };
        var payload = new LocalVariable("payload", open) { Ownership = OwnershipKind.Borrowed };
        var missing = new Method("Missing", optional, [], new MemberModifiers { IsStatic = true });
        Expression absent = bareAbsence
            ? new VoidLiteralExpression(node, VoidReading.Absence, optional)
            : CloneFragments.Call(missing, null, 0);
        var selection = new SwitchExpression(node, subject,
        [
            new SwitchArm(node, new TypeTestPattern(node, open, payload, open), null, LifetimeFragments.Ref(payload)),
            new SwitchArm(node, new CatchAllPattern(node, optional, null), null, absent),
        ], optional);
        var choice = new CoalesceExpression(node, selection, LifetimeFragments.Ref(right), optionalFallback ? optional : open);
        var modifiers = new MemberModifiers { IsAsync = true, IsStatic = true };
        var callee = new Method("Use", f.Int32, [LendingConventionTests.Declared(optional, "borrowed"), new Parameter("n", f.Int32)], modifiers)
        {
            Body = HandBuiltModel.Block(),
        };
        var pending = f.Local("pending", f.ValueTaskOf(f.Int32));
        Expression later = awaited ? LifetimeFragments.Drop(pending) : HandBuiltModel.Literal(f.Int32, 1);
        var body = HandBuiltModel.Block(LifetimeFragments.Return(CloneFragments.Call(callee, null, 0, choice, later)));
        var caller = new Method("Forward", f.Int32, directSubject ? [left, right] : [left, alternate, right], modifiers) { Body = body };
        using var closing = TypeNameEmitter.Substituting(TypeSubstitution.ForParameters([open], [HandBuiltModel.OwnedStruct("Gauge")]));

        var emitted = Emit(body, caller);

        Assert.Contains("return Use(", emitted);
        if(directSubject)
        {
            var location = ownsSubject ? $"MistOwnership.PresentPayload(ref {ownerCell("left")}.Value)[0]" : "left.Member";
            Assert.Contains($"MistAsyncOptionalLoan<Gauge>.FromStandalone((() => ref {location}))", emitted);
        }
        else
        {
            var locations = ownsSubject ? new[] { ownerCell("left"), ownerCell("alternate") } : ["left", "alternate"];
            if(ownsSubject)
            {
                foreach(var cell in locations)
                {
                    Assert.Contains($"MistAsyncOptionalLoan<Gauge>.FromOptional((() => ref {cell}.Value))", emitted);
                }
            }
            else
            {
                Assert.Contains(subjectSelection == "switch" ? "? left :" : "(left).WhenPresent()", emitted);
                Assert.Contains(subjectSelection == "switch" ? "? alternate :" : "?? alternate", emitted);
            }

            Assert.Matches(@"is var (__e\d+) && \1\.Value is .*MistAsyncOptionalLoan<Gauge>\.FromStandalone\(\(\(\) => ref \1\.Member\)", emitted);
        }

        Assert.Contains(optionalFallback ? "?? right" : "?? MistAsyncOptionalLoan<Gauge>.FromStandalone((() => ref right.Value))", emitted);
        Assert.Contains(bareAbsence ? "HoldOptional(default)" : "HoldOptional(Missing())", emitted);
        Assert.Contains(awaited ? ", await pending)" : ", 1)", emitted);
        Assert.DoesNotContain("Restoring(", emitted);
        Assert.DoesNotContain("LendCopy", emitted);

        string ownerCell(string parameter)
        {
            var allocation = Regex.Match(emitted, $@"var (__e\d+) = new System\.Runtime\.CompilerServices\.StrongBox<Gauge\?>\({parameter}\);");
            Assert.True(allocation.Success);
            return allocation.Groups[1].Value;
        }
    }

    private static SwitchExpression Select(LifetimeFragments f, Expression condition, Expression first, Expression fallback)
    {
        var node = condition.Node;
        return new SwitchExpression(node, condition,
        [
            new SwitchArm(node, new ComparisonPattern(node, f.Boolean, ComparisonKind.Equal, HandBuiltModel.Literal(f.Boolean, true)), null, first),
            new SwitchArm(node, new CatchAllPattern(node, f.Boolean, null), null, fallback),
        ], first.Type);
    }

    private static string Emit(Block body, Method? method = null)
    {
        using var lifetimes = LifetimeLowering.Enter(LifetimePlan.Empty);
        BodyEmitter.ResetTemporaries();
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        if(method is null)
        {
            BodyEmitter.EmitBlock(body, writer, diagnostics);
        }
        else
        {
            BodyEmitter.EmitMethodBody(method, body, writer, diagnostics);
        }

        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
    }
}