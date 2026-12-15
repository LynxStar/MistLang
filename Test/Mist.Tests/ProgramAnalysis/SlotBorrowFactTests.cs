using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class SlotBorrowFactTests
{
    private readonly HandBuiltRefinements h = new();

    [Fact]
    public void AFactAboutALentLocalHoldsUpToTheLendAndNotAfterIt()
    {
        var x = HandBuiltRefinements.Local(h.Int, "x");
        var ten = h.Refine(h.Int, ComparisonKind.Equal, 10L, "Ten");

        Assert.Empty(Analyze(HandBuiltRefinements.Give(x, h.Literal(10L)), HandBuiltRefinements.Need(x, ten), Lend(x)));
        Assert.Equal("MIST0272", Assert.Single(Analyze(HandBuiltRefinements.Give(x, h.Literal(10L)), Lend(x), HandBuiltRefinements.Need(x, ten))).Number.Value);
    }

    [Fact]
    public void AFactAboutAStableMemberOfALentLocationIsGoneAfterTheLend()
    {
        var holder = HandBuiltModel.OwnedClass("Holder");
        var count = new Field("N", h.Int, OwnershipKind.Unrestricted, DeclarationFragments.Public with { IsReadonly = true }) { DeclaringType = holder };
        holder.FieldsList.Add(count);
        var b = HandBuiltRefinements.Local(holder, "b");
        var small = h.Refine(h.Int, ComparisonKind.LessThan, 5L, "Small");
        Statement guarded(params Statement[] inside)
        {
            return HandBuiltRefinements.If(h.Binary(N(b, count), BinaryOperatorKind.LessThan, h.Literal(5L)), inside);
        }

        Assert.Empty(Analyze(guarded(HandBuiltRefinements.Need(N(b, count), small))));
        Assert.Equal("MIST0272", Assert.Single(Analyze(guarded(Lend(b), HandBuiltRefinements.Need(N(b, count), small)))).Number.Value);
    }

    [Fact]
    public void ALentLocationKeepsTheRefinementItIsDeclaredWith()
    {
        var positive = h.Refine(h.Int, ComparisonKind.GreaterThan, 0L, "Positive");
        var p = HandBuiltRefinements.Local(positive, "p");

        Assert.Empty(Analyze(HandBuiltRefinements.Give(p, h.Literal(3L)), Lend(p, positive), HandBuiltRefinements.Need(p, positive)));
    }

    [Fact]
    public void ALendInALoopBodyEndsWhatTheBodyNeededOnItsFirstPass()
    {
        var x = HandBuiltRefinements.Local(h.Int, "x");
        var ten = h.Refine(h.Int, ComparisonKind.Equal, 10L, "Ten");
        Statement loop(bool lent)
        {
            return new WhileStatement(
            HandBuiltRefinements.Local(h.Bool, "flag"), lent ? HandBuiltModel.Block(HandBuiltRefinements.Need(x, ten), Lend(x)) : HandBuiltModel.Block(HandBuiltRefinements.Need(x, ten)));
        }

        Assert.Empty(Analyze(HandBuiltRefinements.Give(x, h.Literal(10L)), loop(lent: false)));
        Assert.Equal("MIST0272", Assert.Single(Analyze(HandBuiltRefinements.Give(x, h.Literal(10L)), loop(lent: true))).Number.Value);
    }

    [Theory]
    [InlineData(0, "borrowed", false)]
    [InlineData(2, "borrowed", false)]
    [InlineData(0, "borrowed ref", false)]
    [InlineData(2, "borrowed ref", false)]
    [InlineData(0, "borrowed", true)]
    [InlineData(2, "borrowed", true)]
    [InlineData(0, "borrowed ref", true)]
    [InlineData(2, "borrowed ref", true)]
    public void ALendAfterAValuePackEndsOnlyTheLentLocationsFacts(int packedCount, string tier, bool looped)
    {
        var ticket = (ConcreteType)LendingConventionTests.Type("linear struct");
        var count = new Field("N", h.Int, OwnershipKind.Unrestricted, DeclarationFragments.Public with { IsReadonly = true }) { DeclaringType = ticket };
        ticket.FieldsList.Add(count);
        var location = HandBuiltRefinements.Local(ticket, "ticket");
        var packed = HandBuiltRefinements.Local(h.Int, "packed");
        var pack = new TypeParameter("TArgs", 0, ticket.Scope, null) { PackKind = TypePackKind.Unbracketed };
        var rest = new Parameter("args", new TupleType([new SpreadType(pack)])) { IsFlattened = true };
        var lend = LendingConventionTests.Declared(ticket, tier);
        var callee = new Method("Lend", h.Int, [rest, lend], new MemberModifiers { IsStatic = true, IsReadonly = true });
        callee.TypeParametersList.Add(pack);
        Expression[] values = packedCount == 0 ? [] : [h.Literal(0L), packed];
        var call = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), callee),
            [.. values, location], h.Int, callee, [new TupleType([.. values.Select(value => value.Type)]), ticket])
        {
            WrittenRef = [.. values.Select(_ => false), lend.Modifier.IsRef],
        };

        var ten = h.Refine(h.Int, ComparisonKind.Equal, 10L, "Ten");
        var small = h.Refine(h.Int, ComparisonKind.LessThan, 5L, "Small");
        var needLent = HandBuiltRefinements.Need(N(location, count, 30), small);
        var needPacked = HandBuiltRefinements.Need(HandBuiltRefinements.Read(packed.Local, 40), ten);
        var evaluate = HandBuiltRefinements.Evaluate(call);
        Statement guarded = looped
            ? new WhileStatement(HandBuiltRefinements.Local(h.Bool, "flag"), HandBuiltModel.Block(needLent, needPacked, evaluate))
            : HandBuiltModel.Block(evaluate, needLent, needPacked);

        var findings = Analyze(HandBuiltRefinements.Give(packed, h.Literal(10L)),
            HandBuiltRefinements.If(h.Binary(N(location, count), BinaryOperatorKind.LessThan, h.Literal(5L)), guarded));

        var finding = Assert.Single(findings);
        Assert.Equal("MIST0272", finding.Number.Value);
        Assert.Equal(31, finding.Position().Start.Column);
    }

    [Fact]
    public void ASlotBorrowForgetsTheArgumentNarrowingAndUsesTheLocationType()
    {
        var x = HandBuiltRefinements.Local(h.Int, "x");
        var ten = h.Refine(h.Int, ComparisonKind.Equal, 10L, "Ten");
        var narrowed = new LocalReferenceExpression(HandBuiltModel.Node(), x.Local, ten);

        var findings = Analyze(HandBuiltRefinements.Give(x, h.Literal(10L)), Lend(narrowed, x.Type), HandBuiltRefinements.Need(x, ten));

        Assert.Equal("MIST0272", Assert.Single(findings).Number.Value);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ConstructorSlotLendEndsStableMemberFactsBeforeTheInitializer(bool byLocation)
    {
        var held = HandBuiltModel.OwnedClass("Held");
        var count = new Field("Count", h.Int, OwnershipKind.Unrestricted, DeclarationFragments.Public with { IsReadonly = true }) { DeclaringType = held };
        held.FieldsList.Add(count);
        var location = HandBuiltRefinements.Local(held);
        var small = h.Refine(h.Int, ComparisonKind.LessThan, 5L, "Small");
        var modifier = byLocation
            ? new ParameterModifier(false, true, OwnershipKind.Borrowed, ByRefDirection.Ref)
            : new ParameterModifier(false, false, OwnershipKind.Frozen, ByRefDirection.None);
        var inInitializer = N(location, count, 31);
        var afterInitializer = N(location, count, 41);
        var construction = Construct(location, modifier, inInitializer, small);
        var guard = h.Binary(N(location, count), BinaryOperatorKind.LessThan, h.Literal(5L));

        var findings = Analyze(HandBuiltRefinements.If(guard, construction, HandBuiltRefinements.Need(afterInitializer, small)));

        Assert.Equal(byLocation ? [("MIST0272", 32), ("MIST0272", 42)] : [],
            findings.Select(finding => (finding.Number.Value, finding.Position().Start.Column)));
    }

    [Fact]
    public void ConstructorSlotLendPreservesFactsRestoredByTheInitializer()
    {
        var location = HandBuiltRefinements.Local(h.Int);
        var ten = h.Refine(h.Int, ComparisonKind.Equal, 10L, "Ten");
        var modifier = new ParameterModifier(false, true, OwnershipKind.Borrowed, ByRefDirection.Ref);
        var restore = HandBuiltRefinements.Assign(HandBuiltRefinements.Read(location.Local), h.Literal(10L));
        var construction = Construct(location, modifier, restore, h.Int);

        Assert.Empty(Analyze(HandBuiltRefinements.Give(location, h.Literal(10L)), construction,
            HandBuiltRefinements.Need(HandBuiltRefinements.Read(location.Local, 41), ten)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ConstructorWritesForgetMutableFieldFactsBeforeTheInitializer(bool restoreInInitializer)
    {
        var owner = HandBuiltModel.Class("Owner");
        var field = new Field("Count", h.Int, OwnershipKind.Unrestricted, DeclarationFragments.Public with { IsStatic = true }) { DeclaringType = owner };
        owner.FieldsList.Add(field);
        var slot = HandBuiltRefinements.Local(HandBuiltModel.OwnedClass("Held"), "slot");
        var modifier = new ParameterModifier(false, true, OwnershipKind.Borrowed, ByRefDirection.Ref);
        var ten = h.Refine(h.Int, ComparisonKind.Equal, 10L, "Ten");
        var setup = HandBuiltRefinements.Assign(new FieldReferenceExpression(HandBuiltModel.Node(), field), h.Literal(10L));
        var read = new FieldReferenceExpression(HandBuiltModel.Node(30), field);
        var construction = restoreInInitializer
            ? Construct(slot, modifier, HandBuiltRefinements.Assign(read, h.Literal(10L)), h.Int)
            : Construct(slot, modifier, read, ten);
        var after = HandBuiltRefinements.Need(new FieldReferenceExpression(HandBuiltModel.Node(40), field), ten);

        var findings = Analyze(HandBuiltRefinements.Evaluate(setup), construction, after);

        Assert.Equal(restoreInInitializer ? [] : [("MIST0272", 31), ("MIST0272", 41)],
            findings.Select(finding => (finding.Number.Value, finding.Position().Start.Column)));
    }

    [Fact]
    public void ConstructorValueArgumentUsesTheProofBeforeTheSlotLend()
    {
        var location = HandBuiltRefinements.Local(h.Int);
        var ten = h.Refine(h.Int, ComparisonKind.Equal, 10L, "Ten");
        var modifier = new ParameterModifier(false, true, OwnershipKind.Borrowed, ByRefDirection.Ref);
        var box = HandBuiltModel.Class("Box");
        var constructor = new Constructor(box.Name, box,
            [new Parameter("slot", h.Int, modifier), new Parameter("value", ten)], DeclarationFragments.Public);
        var field = new Field("Item", h.Int, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = box };
        box.FieldsList.Add(field);
        var entry = new ObjectInitializerAssignment(HandBuiltModel.Node(), field.Name, h.Literal(0L), h.Int, member: new FieldResult(field, box, []));
        var construction = new NewExpression(HandBuiltModel.Node(), box, [location, HandBuiltRefinements.Read(location.Local, 31)], constructor, [entry], [h.Int, ten])
        {
            WrittenRef = [true, false],
        };

        Assert.Empty(Analyze(HandBuiltRefinements.Give(location, h.Literal(10L)), HandBuiltRefinements.Evaluate(construction)));
    }

    private static ExpressionStatement Construct(LocalReferenceExpression location, ParameterModifier modifier, Expression value, IMistType target)
    {
        var box = HandBuiltModel.Class("Box");
        var constructor = new Constructor(box.Name, box, [new Parameter("slot", location.Type, modifier)], DeclarationFragments.Public);
        var field = new Field("Item", target, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = box };
        box.FieldsList.Add(field);

        var entry = new ObjectInitializerAssignment(HandBuiltModel.Node(), field.Name, value, target, member: new FieldResult(field, box, []));
        return HandBuiltRefinements.Evaluate(new NewExpression(HandBuiltModel.Node(), box, [location], constructor, [entry], [location.Type])
        {
            WrittenRef = [modifier.IsRef],
        });
    }

    private static MemberAccessExpression N(LocalReferenceExpression holder, Field field, int offset = 0)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(offset), holder, field.Name, field.Type, member: new FieldResult(field, holder.Type, []));
    }

    private ExpressionStatement Lend(LocalReferenceExpression location, IMistType? declared = null)
    {
        var type = declared ?? location.Type;
        var parameter = new Parameter("slot", type, new ParameterModifier(IsReadonly: false, IsRef: true, OwnershipKind.Borrowed, ByRefDirection.Ref));
        var reset = new Method("Reset", h.Int, [parameter], new MemberModifiers { IsStatic = true });

        return HandBuiltRefinements.Evaluate(new InvocationExpression(HandBuiltModel.Node(), h.Literal(0L), [location], h.Int, reset, [type]) { WrittenRef = [true] });
    }

    private IReadOnlyList<Mist.Common.Diagnostics.Diagnostic> Analyze(params Statement[] statements)
    {
        return h.Built.Analyze(new RefinementAnalyzer(), HandBuiltModel.Block(statements));
    }
}