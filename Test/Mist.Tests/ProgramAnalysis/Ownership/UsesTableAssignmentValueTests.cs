using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;
using static Mist.Tests.Helpers.PatternFragments;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "1")]
public sealed class UsesTableAssignmentValueTests
{
    private readonly OwnedSlotFragments f = new();

    [Theory]
    [InlineData("plain", "initializer")]
    [InlineData("plain", "argument")]
    [InlineData("plain", "scrutinee")]
    [InlineData("plain", "return")]
    [InlineData("compound", "initializer")]
    [InlineData("compound", "argument")]
    [InlineData("compound", "scrutinee")]
    [InlineData("compound", "return")]
    [InlineData("deconstructing", "initializer")]
    [InlineData("deconstructing", "argument")]
    [InlineData("deconstructing", "scrutinee")]
    [InlineData("deconstructing", "return")]
    public void AUsedOwnedResultIsRefusedAtItsAssignment(string kind, string use)
    {
        var assignment = Assignment(kind, f.Engine);
        var one = HandBuiltModel.Literal(f.Int32, 1L);
        object taker = use switch
        {
            "initializer" => Declare(Local("result", assignment.Type), assignment),
            "argument" => Call(Static("Read", f.Int32, Parameter("value", assignment.Type, OwnershipKind.Frozen)), assignment),
            "scrutinee" => Switch(assignment, f.Int32, Arm(Any(assignment.Type), one)),
            "return" => new ReturnStatement(assignment, assignment.Type),
            _ => throw new ArgumentOutOfRangeException(nameof(use)),
        };

        var refusal = Assert.Single(Refusals(assignment, View(assignment, taker)));

        Assert.Equal(RowReason.AssignmentValueUsed, refusal.Reason);
        Assert.Same(assignment, refusal.At);
    }

    [Theory]
    [InlineData("plain")]
    [InlineData("compound")]
    [InlineData("deconstructing")]
    public void ADiscardedOwnedResultDoesNotRefuseTheStore(string kind)
    {
        var assignment = Assignment(kind, f.Engine);

        Assert.Empty(Refusals(assignment, View(assignment, Run(assignment))));
    }

    [Theory]
    [InlineData("plain")]
    [InlineData("compound")]
    [InlineData("deconstructing")]
    public void AUsedOrdinaryResultIsAdmitted(string kind)
    {
        var assignment = Assignment(kind, f.Int32);
        var taker = Declare(Local("result", assignment.Type), assignment);

        Assert.Empty(Refusals(assignment, View(assignment, taker)));
    }

    [Theory]
    [InlineData(SubstructuralDiscipline.Linear)]
    [InlineData(SubstructuralDiscipline.Affine)]
    public void AUsedResultContainingADisciplinedElementIsRefused(SubstructuralDiscipline discipline)
    {
        var element = Class("Token", new MemberModifiers { Discipline = discipline });
        var assignment = Assignment("deconstructing", new UnionType([element, f.Void]));

        var refusal = Assert.Single(Refusals(assignment, View(assignment, new ReturnStatement(assignment, assignment.Type))));

        Assert.Equal(RowReason.AssignmentValueUsed, refusal.Reason);
        Assert.Same(assignment, refusal.At);
    }

    [Theory]
    [InlineData("plain")]
    [InlineData("compound")]
    [InlineData("deconstructing")]
    public void AUsedRelevantResultIsAdmitted(string kind)
    {
        var task = Class("Task<>", new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant });
        var assignment = Assignment(kind, new ConstructedType(task, [f.Int32]));

        Assert.Empty(Refusals(assignment, View(assignment, new ReturnStatement(assignment, assignment.Type))));
    }

    [Theory]
    [InlineData("plain")]
    [InlineData("compound")]
    [InlineData("deconstructing")]
    public void AUsedResultWithAnUnusedDisciplinedTypeArgumentIsRefused(string kind)
    {
        var marker = Class("Marker<>", default);
        var ticket = Class("Ticket", new MemberModifiers { Discipline = SubstructuralDiscipline.Linear });
        var assignment = Assignment(kind, new ConstructedType(marker, [ticket]));
        var taker = new ReturnStatement(assignment, assignment.Type);
        var refusal = Assert.Single(Refusals(assignment, View(assignment, taker)));

        Assert.Equal(RowReason.AssignmentValueUsed, refusal.Reason);
        Assert.Same(assignment, refusal.At);
        Assert.Empty(Refusals(assignment, View(assignment, Run(assignment))));
    }

    [Fact]
    public void AForIteratorDiscardsTheResult()
    {
        var assignment = Assignment("plain", f.Engine);
        var iterator = new ForStatement(null, null, assignment, HandBuiltModel.Block());

        Assert.Empty(Refusals(assignment, View(assignment, iterator)));
    }

    [Fact]
    public void AnExpressionBodyUsesTheResultOnlyWhenItReturnsTheValue()
    {
        var assignment = Assignment("plain", f.Engine);
        var body = View(assignment, null) with { Body = assignment };

        Assert.Empty(Refusals(assignment, body));
        Assert.Equal(RowReason.AssignmentValueUsed, Assert.Single(Refusals(assignment, body with { Returns = new BodyResult(assignment.Type, IsRef: false) })).Reason);
    }

    private Expression Assignment(string kind, IMistType type)
    {
        var target = Ref(Local("a", type));
        var value = Ref(Local("b", type));
        var number = Ref(Local("n", f.Int32));
        var one = HandBuiltModel.Literal(f.Int32, 1L);

        return kind switch
        {
            "plain" => Assign(target, value),
            "compound" => StoreFragments.Compound(target, value, ReferenceEquals(type, f.Int32) ? null : Plus(type)),
            "deconstructing" => Assign(Literal(Tuple(type, f.Int32), target, number), Literal(Tuple(type, f.Int32), value, one)),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
    }

    private static Operator Plus(IMistType type)
    {
        return new Operator(OperatorKind.Plus, type, [Parameter("left", type, OwnershipKind.Owned), Parameter("right", type, OwnershipKind.Owned)],
            new MemberModifiers { IsStatic = true });
    }

    private BodyView View(Expression assignment, object? taker)
    {
        return new BodyView(_ => Holder.Owner, Holder.ReadonlyRef, node => ReferenceEquals(node, assignment) ? taker : null, Signatures.Empty, f.Clones());
    }

    private static RowRefusal[] Refusals(Expression assignment, BodyView view)
    {
        return UsesTable.Of(new FlowStep(FlowStepKind.Evaluate, assignment), view).SelectMany(call => call.Refused).ToArray();
    }
}