using System.Collections.Immutable;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Helpers;

/// <summary>
/// Hand-built patterns, and a walk over their flow graph. An <c>End</c>, a switch arm's <c>Run</c> and a switch
/// belong to other groups' rows, so the walk stands in for them with what the design states: an <c>End</c> ends
/// the Grants of the names its patterns bind, and an arm's <c>Run</c> reads the scrutinee unless it is a discard.
/// </summary>
internal sealed class PatternFragments
{
    public UsesFragments U { get; } = new();

    public ClassType Boolean => U.F.Model.Type("Boolean");

    public ExtensionBlock Block { get; } = new("self", "Probe", new Scope(null), null);

    public IsPatternExpression Is(Expression scrutinee, Pattern pattern)
    {
        return new IsPatternExpression(HandBuiltModel.Node(), scrutinee, pattern, Boolean);
    }

    public BinaryExpression And(Expression left, Expression right)
    {
        return new BinaryExpression(HandBuiltModel.Node(), left, BinaryOperatorKind.LogicalAnd, right, Boolean);
    }

    public BinaryExpression Or(Expression left, Expression right)
    {
        return new BinaryExpression(HandBuiltModel.Node(), left, BinaryOperatorKind.LogicalOr, right, Boolean);
    }

    public ComparisonPattern Three()
    {
        return new ComparisonPattern(HandBuiltModel.Node(), U.F.Int32, ComparisonKind.Equal, HandBuiltModel.Literal(U.F.Int32, 3L));
    }

    public static TypeTestPattern Test(IMistType type, LocalVariable? name = null, bool moves = false, Pattern? refinement = null)
    {
        return new TypeTestPattern(HandBuiltModel.Node(), type, name, refinement: refinement) { MovesScrutinee = moves };
    }

    public static CatchAllPattern Any(IMistType type, LocalVariable? name = null)
    {
        return new CatchAllPattern(HandBuiltModel.Node(), type, name);
    }

    public static PropertySubpattern On(Field field, IMistType holder, Pattern pattern)
    {
        return new PropertySubpattern(HandBuiltModel.Node(), field.Name, pattern, field.Type, new FieldResult(field, holder, []));
    }

    public static PropertySubpattern On(Property property, IMistType holder, Pattern pattern)
    {
        return new PropertySubpattern(HandBuiltModel.Node(), property.Name, pattern, property.Type, new PropertyResult(property, holder, []));
    }

    public static PropertySubpattern On(Property property, ExtensionBlock block, Pattern pattern)
    {
        return new PropertySubpattern(HandBuiltModel.Node(), property.Name, pattern, property.Type, new ExtensionPropertyResult(property, block));
    }

    public static PropertyPattern Members(IMistType type, LocalVariable? name, params PropertySubpattern[] subpatterns)
    {
        return new PropertyPattern(HandBuiltModel.Node(), type, subpatterns, name);
    }

    public static TuplePattern Tuple(IMistType type, LocalVariable? name, bool moves, params Pattern[] elements)
    {
        return new TuplePattern(HandBuiltModel.Node(), elements, type, null, name) { MovesScrutinee = moves };
    }

    public static SwitchExpression Switch(Expression scrutinee, IMistType type, params SwitchArm[] arms)
    {
        return new SwitchExpression(HandBuiltModel.Node(), scrutinee, arms, type);
    }

    public static SwitchArm Arm(Pattern pattern, Expression result, Expression? guard = null)
    {
        return new SwitchArm(HandBuiltModel.Node(), pattern, guard, result);
    }

    public (List<Refusal> Uses, List<RowRefusal> Rows, OwnershipState Exit) Walk(Expression root)
    {
        var view = U.View(root);
        var walk = new OwnershipWalk(step => Calls(step, view), view.Order);
        var solution = FlowSolution<OwnershipState>.Solve(FlowGraphBuilder.Build(root), walk, OwnershipState.Empty);
        var uses = new List<Refusal>();
        var rows = new List<RowRefusal>();

        solution.Replay((state, step) =>
        {
            var refused = walk.Judge(state, step);
            uses.AddRange(refused.Uses);
            rows.AddRange(refused.Rows);
        });

        return (uses, rows, solution.AtExit);
    }

    private static ImmutableArray<Call> Calls(FlowStep step, BodyView view)
    {
        return step switch
        {
            { Kind: FlowStepKind.End } => [new Call { Releases = [.. BodyWalker.DescendantsAndSelf(step.Node).OfType<Pattern>().Select(pattern => pattern.Binding).OfType<object>()] }],
            { Kind: FlowStepKind.Run, Node: SwitchArm arm } => Tested(arm, view),
            { Node: SwitchExpression } => [],
            _ => UsesTable.Of(step, view),
        };
    }

    private static ImmutableArray<Call> Tested(SwitchArm arm, BodyView view)
    {
        if(arm.Pattern is CatchAllPattern { Binding: null } || view.Taker(arm) is not SwitchExpression switched)
        {
            return [];
        }

        return [new Call { Uses = Takes.By(UsesTable.Operand(switched.Scrutinee, view), UseAction.Read, switched.Scrutinee, view) }];
    }
}