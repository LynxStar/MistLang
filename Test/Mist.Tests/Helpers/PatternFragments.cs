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
/// Hand-built patterns, and a walk over their flow graph that asks the uses table for every step.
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

    public SwitchExpression Mixed(IMistType type, Expression owned)
    {
        return Switch(
            UsesFragments.Ref(U.Local("first", Boolean)), type,
            Arm(Any(Boolean), owned), Arm(Any(Boolean), UsesFragments.Ref(U.Local("other", type))));
    }

    public (List<Refusal> Uses, List<RowRefusal> Rows, OwnershipState Exit) Walk(Expression root)
    {
        var view = U.View(root);
        var walk = new OwnershipWalk(step => UsesTable.Of(step, view), view.Order);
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
}