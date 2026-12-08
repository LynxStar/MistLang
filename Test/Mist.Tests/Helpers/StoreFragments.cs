using System.Collections.Immutable;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Helpers;

// The signatures are this fixture's own: a setter of an indexer and a Drop() that reads context have no entry
// in the ones UsesFragments builds, so a member a test calls on a receiver is made here.
internal sealed class StoreFragments
{
    private readonly Dictionary<object, MemberSignature> members = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, MemberSignature> getters = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, MemberSignature> setters = new(ReferenceEqualityComparer.Instance);

    public StatementUsesFragments S { get; } = new();

    public UsesFragments U => S.U;

    public List<Installed> Context { get; } = [];

    public T Signed<T>(T member, MemberSignature signature)
        where T : class
    {
        members[member] = signature;
        return member;
    }

    public Method Method(MemberType owner, string name, IMistType returns, ThisTier level, params Parameter[] parameters)
    {
        return Signed(new Method(name, returns, [.. parameters], default) { DeclaringType = owner }, NestedFragments.Level(level));
    }

    public Operator Plus(IMistType type, string left, string right)
    {
        return new Operator(OperatorKind.Plus, type, [UsesFragments.Taking(left, type), UsesFragments.Taking(right, type)], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = U.Gauge,
        };
    }

    public Property Property(MemberType owner, string name, IMistType type, ThisTier getter)
    {
        var property = new Property(name, type, default) { DeclaringType = owner };
        getters[property] = NestedFragments.Level(getter);
        setters[property] = NestedFragments.Level(ThisTier.Borrowed);
        return property;
    }

    public Indexer Indexer(MemberType owner, IMistType type, ThisTier getter, Parameter? index = null)
    {
        var indexer = new Indexer(type, [index ?? new Parameter("i", U.F.Int32)], default) { DeclaringType = owner };
        getters[indexer] = NestedFragments.Level(getter);
        setters[indexer] = NestedFragments.Level(ThisTier.Borrowed);
        return indexer;
    }

    public BodyView View(object root, params LocalVariable[] parameters)
    {
        return S.View(root, parameters) with { Signatures = new Signatures(members, getters, setters), Context = [.. Context] };
    }

    public ImmutableArray<Call> At(object node, object? root = null, FlowStepKind kind = FlowStepKind.Evaluate)
    {
        return UsesTable.Of(new FlowStep(kind, node), View(root ?? node));
    }

    public string[][] Told(object node, object? root = null, FlowStepKind kind = FlowStepKind.Evaluate)
    {
        return StatementUsesFragments.Told(At(node, root, kind));
    }

    public string Stood(object node, object? root = null)
    {
        var stands = UsesTable.Operand(node, View(root ?? node));

        return string.Join(' ', stands.Places.Select(StatementUsesFragments.Name).Prepend($"{stands.As}"));
    }

    public StatementUsesFragments.Walked Walk(object root, params LocalVariable[] parameters)
    {
        var view = View(root, parameters);
        var walk = new OwnershipWalk(step => UsesTable.Of(step, view), view.Order);
        var solution = FlowSolution<OwnershipState>.Solve(FlowGraphBuilder.Build(root), walk, OwnershipState.Empty);
        var uses = new List<Refusal>();
        var rows = new List<RowRefusal>();

        solution.Replay((state, step) =>
        {
            var judged = walk.Judge(state, step);
            uses.AddRange(judged.Uses);
            rows.AddRange(judged.Rows);
        });

        return new StatementUsesFragments.Walked(uses, rows, solution.AtExit);
    }

    public static AssignmentExpression Assign(Expression target, Expression value, bool isCoalescing = false)
    {
        return new AssignmentExpression(HandBuiltModel.Node(), target, value, target.Type, isCoalescing);
    }

    public static CompoundAssignmentExpression Compound(Expression target, Expression value, Operator? called = null)
    {
        return new CompoundAssignmentExpression(HandBuiltModel.Node(), target, BinaryOperatorKind.Add, value, target.Type, called, IncrementForm.None);
    }

    public static SwapExpression Swap(Expression left, Expression right)
    {
        return new SwapExpression(HandBuiltModel.Node(), left, right, left.Type);
    }

    public static ReplaceExpression Replace(Expression slot, Expression value)
    {
        return new ReplaceExpression(HandBuiltModel.Node(), slot, value, slot.Type);
    }

    public static ReplaceExpression Take(Expression source)
    {
        return new ReplaceExpression(HandBuiltModel.Node(), source, new VoidLiteralExpression(HandBuiltModel.Node(), VoidReading.Absence, source.Type), source.Type, isTake: true);
    }

    public static CoalesceExpression Coalesce(Expression left, Expression right)
    {
        return new CoalesceExpression(HandBuiltModel.Node(), left, right, right.Type);
    }

    public static TupleLiteralExpression Tuple(params Expression[] elements)
    {
        return new TupleLiteralExpression(HandBuiltModel.Node(), elements, [.. elements.Select(_ => (string?)null)], new TupleType([.. elements.Select(element => element.Type)]));
    }

    public InterpolatedStringExpression Text(params Expression[] holes)
    {
        return new InterpolatedStringExpression(
            HandBuiltModel.Node(), [new InterpolatedStringText("at "), .. holes.Select(hole => new InterpolatedStringHole(hole))], U.Text);
    }

    public IsPatternExpression Is(Expression scrutinee, Pattern pattern)
    {
        return new IsPatternExpression(HandBuiltModel.Node(), scrutinee, pattern, U.F.Model.Type("Boolean"));
    }

    public LiteralExpression One()
    {
        return HandBuiltModel.Literal(U.F.Int32, 1L);
    }
}