using System.Collections.Immutable;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;

namespace Mist.Tests.Helpers;

internal sealed class StatementUsesFragments
{
    private readonly Dictionary<LocalVariable, Holder> aliases = new(ReferenceEqualityComparer.Instance);

    public StatementUsesFragments()
    {
        Pair = OwnedSlotFragments.Tuple(U.F.Engine, U.F.Int32);
    }

    public UsesFragments U { get; } = new();

    public IMistType Pair { get; }

    public BodyResult? Returns { get; set; }

    public LocalVariable Alias(string name, IMistType type, bool isReadonly, Holder tier = Holder.Owner)
    {
        var local = new LocalVariable(name, type) { IsRef = true, IsReadonly = isReadonly };
        aliases[local] = tier;
        return local;
    }

    public BodyView View(object root, params LocalVariable[] parameters)
    {
        var view = U.View(root);

        return view with
        {
            TierOf = local => aliases.TryGetValue(local, out var tier) ? tier : view.TierOf(local),
            Body = root,
            Parameters = [.. parameters],
            Returns = Returns,
        };
    }

    public ImmutableArray<Call> At(FlowStepKind kind, object node, object? root = null, LocalVariable? variable = null, params LocalVariable[] parameters)
    {
        return UsesTable.Of(new FlowStep(kind, node, variable), View(root ?? node, parameters));
    }

    public ImmutableArray<Call> Declared(LocalDeclarationStatement declaration, object? root = null)
    {
        return At(FlowStepKind.Declare, declaration, root, declaration.Local);
    }

    public Walked Walk(object root, params LocalVariable[] parameters)
    {
        return WalkWith(root, View(root, parameters));
    }

    public static Walked WalkWith(object root, BodyView view)
    {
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

        return new Walked(uses, rows, solution.AtExit);
    }

    public Method Sink(string tier = "owned", IMistType? type = null)
    {
        return U.Static($"Take_{tier.Replace(' ', '_')}", U.F.Int32, UsesFragments.Taking(tier, type ?? U.F.Engine));
    }

    public ForEachStatement Loop(LocalVariable variable, Expression collection, Block body, ImplicitConversionExpression? conversion = null)
    {
        return new ForEachStatement(variable, collection, body, conversion)
        {
            GetEnumerator = U.Method(U.Gauge, "GetEnumerator", U.F.Animal, ThisTier.Frozen),
            MoveNext = U.Method(U.F.Animal, "MoveNext", U.F.Int32, ThisTier.Borrowed),
            Current = U.Property(U.F.Animal, "Current", U.F.Engine, ThisTier.ReadonlyRef),
        };
    }

    public static ExpressionStatement Run(Expression expression)
    {
        return new ExpressionStatement(expression);
    }

    public static LocalDeclarationStatement Declare(LocalVariable local, Expression? value = null)
    {
        return new LocalDeclarationStatement(local, value);
    }

    public static string[][] Told(ImmutableArray<Call> calls)
    {
        return [.. calls.Select(Told)];
    }

    public static string[] Told(Call call)
    {
        return
        [
            .. call.Releases.Select(ended => $"~{(ended as LocalVariable)?.Name ?? ended.GetType().Name}"),
            .. call.Uses.Select(use => $"{Name(use.Place)}:{use.Action}"),
            .. call.Starts.Select(place => $"+{Name(place)}"),
            .. call.Refused.Select(refusal => $"!{refusal.Reason}"),
        ];
    }

    public static string Name(Place place)
    {
        var named = UsesFragments.Name(place);
        var root = place.Root switch
        {
            ForEachStatement => "enumerator",
            Block => "item",
            ElementReadExpression => "read",
            _ => null,
        };

        return root is null ? named : $"{root}{named[3..]}";
    }

    internal sealed record Walked(List<Refusal> Uses, List<RowRefusal> Rows, OwnershipState Exit)
    {
        public bool IsClean => Uses.Count == 0 && Rows.Count == 0 && Exit.Moved.IsEmpty && Exit.Grants.IsEmpty;
    }
}