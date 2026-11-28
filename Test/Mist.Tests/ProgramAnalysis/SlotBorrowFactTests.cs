using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// After a slot borrow the caller keeps only what the location's declared type guarantees (ownership-v3 Requirement 7.3): a
/// fact it proved about the location or a stable member of it is gone, a refinement the location is declared with stays,
/// and the argument owes no refinement of the parameter's type, since the slot rule demands the same type.
/// </summary>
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

    [Fact]
    public void ASlotBorrowArgumentOwesNoRefinementOfItsParameterButAValueArgumentDoes()
    {
        var positive = h.Refine(h.Int, ComparisonKind.GreaterThan, 0L, "Positive");
        var x = HandBuiltRefinements.Local(h.Int, "x");
        var take = new Method("Take", h.Int, [new Parameter("value", positive)], new MemberModifiers());

        Assert.Empty(Analyze(HandBuiltRefinements.Give(x, h.Literal(-1L)), Lend(x, positive)));
        Assert.NotEmpty(Analyze(HandBuiltRefinements.Give(x, h.Literal(-1L)), HandBuiltRefinements.Evaluate(new InvocationExpression(HandBuiltModel.Node(), h.Literal(0L), [x], h.Int, take, [positive]))));
    }

    private static MemberAccessExpression N(LocalReferenceExpression holder, Field field)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(), holder, field.Name, field.Type, member: new FieldResult(field, holder.Type, []));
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