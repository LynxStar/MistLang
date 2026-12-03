using System.Collections.Immutable;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Helpers;

// The statement rows and the ends handler belong to another group of the uses table, so Walk makes no call for
// their steps and hands a with body's Leave to UsesTable.WithExit itself, which is what that handler does with it.
internal sealed class NestedFragments
{
    private readonly Dictionary<object, MemberSignature> signed = new(ReferenceEqualityComparer.Instance);

    public NestedFragments()
    {
        Conn = OwnedSlotFragments.Class("Conn", new MemberModifiers { IsOwned = true });
        _ = OwnedSlotFragments.Hold(Conn, "Id", U.F.Int32);
        Close = new Method("Drop", U.F.Int32, [], default) { DeclaringType = Conn };
        Conn.MethodsList.Add(Close);
    }

    public UsesFragments U { get; } = new();

    public ClassType Conn { get; }

    public Method Close { get; }

    public List<Installed> Context { get; } = [];

    public static MemberSignature Level(ThisTier level)
    {
        return MemberSignature.Nothing with { Level = level };
    }

    public static MemberSignature Reading(IMistType type, Holder tier)
    {
        return MemberSignature.Nothing with { Reads = [new ContextRead(type, tier)] };
    }

    public static MemberSignature Needing(params Need[] needs)
    {
        return MemberSignature.Nothing with { Needs = [.. needs] };
    }

    public static WithBlockStatement With(Expression value, LocalVariable? binding, params Statement[] body)
    {
        return new WithBlockStatement(value, HandBuiltModel.Block(body), binding);
    }

    public static ExpressionStatement Run(Expression expression)
    {
        return new ExpressionStatement(expression);
    }

    public T Signed<T>(T member, MemberSignature signature)
        where T : class
    {
        signed[member] = signature;
        return member;
    }

    public Method Method(MemberType owner, string name, IMistType returns, MemberSignature signature, params Parameter[] parameters)
    {
        return Signed(new Method(name, returns, [.. parameters], default) { DeclaringType = owner }, signature);
    }

    public Method Static(string name, IMistType returns, MemberSignature signature, params Parameter[] parameters)
    {
        return Signed(new Method(name, returns, [.. parameters], new MemberModifiers { IsStatic = true }) { DeclaringType = U.Gauge }, signature);
    }

    public AsyncBlockExpression Spawn(params Need[] needs)
    {
        return Signed(new AsyncBlockExpression(HandBuiltModel.Node(), HandBuiltModel.Block(), U.Pending, isValueTask: false), Needing(needs));
    }

    public LambdaExpression Lambda(MemberSignature signature, Expression? result = null, params LocalVariable[] parameters)
    {
        return Signed(new LambdaExpression(HandBuiltModel.Node(), parameters, result ?? HandBuiltModel.Literal(U.F.Int32, 1L), null, isStatic: false, U.Top), signature);
    }

    public BodyView View(params object[] roots)
    {
        var none = new Dictionary<object, MemberSignature>();

        return U.View(roots) with { Signatures = new Signatures(signed, none, none), Context = [.. Context] };
    }

    public ImmutableArray<Call> At(object node, object? root = null, FlowStepKind kind = FlowStepKind.Evaluate, LocalVariable? variable = null)
    {
        return UsesTable.Of(new FlowStep(kind, node, variable), View(root ?? node));
    }

    public StepRefusals Walk(Block body)
    {
        var view = View(body);
        var walk = new OwnershipWalk(step => Calls(step, view), view.Order);
        var solution = FlowSolution<OwnershipState>.Solve(FlowGraphBuilder.Build(body), walk, OwnershipState.Empty);
        var uses = new List<Refusal>();
        var rows = new List<RowRefusal>();

        solution.Replay((state, step) =>
        {
            var judged = walk.Judge(state, step);
            uses.AddRange(judged.Uses);
            rows.AddRange(judged.Rows);
        });

        return new StepRefusals([.. uses], [.. rows]);
    }

    private static ImmutableArray<Call> Calls(FlowStep step, BodyView view)
    {
        return step switch
        {
            { Kind: FlowStepKind.Leave, Node: Block left } when view.Taker(left) is WithBlockStatement scope => UsesTable.WithExit(scope, view),
            { Kind: FlowStepKind.Leave or FlowStepKind.End } or { Node: ExpressionStatement or LocalDeclarationStatement } => [],
            _ => UsesTable.Of(step, view),
        };
    }
}