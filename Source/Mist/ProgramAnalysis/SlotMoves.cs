using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

internal sealed record SlotMove(Expression Leaf, string Location, string Action);

/// <summary>
/// Enforces <see cref="Common.Diagnostics.ProgramAnalysisDiagnostics.MoveOutOfOwningSlot"/> (ownership-v3 Requirement 9):
/// an Owned_Value an <see cref="OwningUses"/> use takes may not be named by a field or a <c>borrowed ref</c> parameter,
/// read through <see cref="RefAliases"/> so a <c>ref</c> local or call is the location it aliases. A clone moves nothing,
/// and a value a hand-out or capture rule already refuses is theirs. A type's own <c>Drop()</c> consumes the whole object
/// (9.2), so in its body, outside any closure, a field the type itself declares may leave unless the body also writes it.
/// </summary>
internal static class SlotMoves
{
    public static IReadOnlyList<SlotMove> For(object root, AnalysisContext context)
    {
        var nodes = BodyWalker.DescendantsAndSelf(root).ToList();
        var locals = LocalOwnership.For(root);
        var refused = HandOuts.For(root, context);
        var captured = HandOuts.Captured(nodes, context);
        var member = context.MemberOf(root) ?? FlowGraphs.Shared.MemberOf(root);
        var drop = member is Method method && OwnershipAnalyzer.IsOwnDrop(method) && ReferenceEquals(method.Body, root) ? method : null;
        var enclosed = drop is null ? [] : Enclosed(nodes);
        var moves = new List<SlotMove>();
        var judged = new HashSet<Expression>(ReferenceEqualityComparer.Instance);

        foreach(var use in OwningUses.Of(root, locals, new ThisTiers(), context.Model.Clones, context.Model.TypeInterner))
        {
            foreach(var leaf in locals.Selected(use.Value).Where(judged.Add))
            {
                var exempt = refused.Contains(leaf) || captured.Contains(leaf) || (drop is not null && !enclosed.Contains(leaf) && Consumable(leaf, drop));
                if(!exempt && Refusal(leaf, use.Kind, root, context.Model.Clones) is { } move)
                {
                    moves.Add(move);
                }
            }
        }

        return moves;
    }

    public static SlotMove? Refusal(Expression leaf, UseKind kind, object? root, CloneDerivation clones)
    {
        if(leaf is CloneExpression || !OwnedTypes.IsOwnedValue(leaf.Type, clones))
        {
            return null;
        }

        return RefAliases.Of(leaf, root).FirstOrDefault(IsSlot) is { } slot
            ? new SlotMove(leaf, slot.Spelled() ?? OwnershipFlow.Spelled(leaf) ?? "the location", Action(kind))
            : null;
    }

    public static bool Consumable(Expression leaf, Method drop)
    {
        var field = OwnershipAnalyzer.Unwrapped(leaf) switch
        {
            FieldReferenceExpression { Field: var direct } => direct,
            MemberAccessExpression { Receiver: ThisExpression, Member: FieldResult { Field: var direct } } => direct,
            _ => null,
        };

        return field is { Modifiers.IsStatic: false } && ReferenceEquals(Definition(field.DeclaringType), Definition(drop.DeclaringType))
            && drop.Body is { } body && !Writes(body, field);
    }

    private static bool IsSlot(RefAliases.Aliased alias)
    {
        return !alias.Path.IsEmpty || alias.Root switch
        {
            FieldReferenceExpression { Field.Modifiers.IsStatic: false } => true,
            MemberAccessExpression { Member: FieldResult { Field.Modifiers.IsStatic: false } } => true,
            LocalReferenceExpression { Local.Parameter.Modifier: { IsRef: true, Ownership: OwnershipKind.Borrowed } } => true,
            _ => false,
        };
    }

    private static string Action(UseKind kind)
    {
        return kind switch
        {
            UseKind.Argument => "pass on",
            UseKind.Receiver => "consume",
            UseKind.Return => "return",
            UseKind.Element => "put in a tuple",
            UseKind.Split => "take apart",
            UseKind.Install => "install",
            _ => "move out of",
        };
    }

    private static bool Writes(Block body, Field field)
    {
        bool names(Expression target)
        {
            return OwnershipAnalyzer.Unwrapped(target) switch
            {
                FieldReferenceExpression { Field: var written } => ReferenceEquals(written, field),
                MemberAccessExpression { Receiver: ThisExpression, Member: FieldResult { Field: var written } } => ReferenceEquals(written, field),
                _ => false,
            };
        }

        var nodes = BodyWalker.DescendantsAndSelf(body).ToList();
        return nodes.OfType<AssignmentExpression>().SelectMany(Deconstructions.Pairs).Any(pair => names(pair.Target))
            || nodes.OfType<CompoundAssignmentExpression>().Any(compound => names(compound.Target))
            || nodes.SelectMany(Exchanges.Written).Any(names);
    }

    private static HashSet<object> Enclosed(IReadOnlyList<object> nodes)
    {
        var enclosed = new HashSet<object>(ReferenceEqualityComparer.Instance);

        foreach(var closure in nodes.Where(node => node is LambdaExpression or LocalFunctionStatement or AsyncBlockExpression))
        {
            enclosed.UnionWith(BodyWalker.DescendantsAndSelf(closure));
        }

        return enclosed;
    }

    private static object? Definition(object? type)
    {
        return type is ConstructedType constructed ? constructed.Definition : type;
    }
}