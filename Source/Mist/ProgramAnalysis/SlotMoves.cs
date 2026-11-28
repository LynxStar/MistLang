using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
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
/// read through <see cref="RefAliases"/> so a <c>ref</c> local or call is the location it aliases, and a copy the binder
/// makes of a bare <c>ref</c> local is a move out of what it aliases. A field reached through a frozen or readonly ref view
/// is no slot. A local leasing a field never moves it, so a use its tier cannot serve is the move out of that field. A clone moves nothing,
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
        var leases = Leases(nodes, locals, context.Model.Clones);

        foreach(var use in OwningUses.Of(root, locals, new ThisTiers(), context.Model.Clones, context.Model.TypeInterner).Concat(Initialized(root, member, context)))
        {
            foreach(var leaf in locals.Selected(use.Value).Where(judged.Add))
            {
                var exempt = refused.Contains(leaf) || captured.Contains(leaf) || (drop is not null && !enclosed.Contains(leaf) && Consumable(leaf, drop));
                var move = exempt ? null : Refusal(Aliased(leaf), use.Kind, root, context.Model.Clones) ?? Through(leaf, use.Kind, leases, locals, root, context.Model.Clones);
                if(move is not null)
                {
                    moves.Add(move with { Leaf = leaf });
                }
            }
        }

        return moves;
    }

    private static IEnumerable<OwningUse> Initialized(object root, object? member, AnalysisContext context)
    {
        if(root is not Expression value)
        {
            yield break;
        }

        if((member is Field field && ReferenceEquals(field.Initializer, value))
            || (member is null && context.OwnerOf(value) is ConcreteType { DefaultBlock: { } block } && DefaultValues(block.Entries).Contains(value)))
        {
            yield return new OwningUse(value, UseKind.Store, "the field it initializes");
        }
    }

    private static IEnumerable<Expression> DefaultValues(IReadOnlyList<DefaultEntry> entries)
    {
        return entries.SelectMany(entry => entry switch
        {
            DefaultValueEntry valued => [valued.Value],
            DefaultBindingEntry binding => DefaultValues(binding.NestedEntries),
            _ => [],
        });
    }

    private static Expression Aliased(Expression leaf)
    {
        return leaf is CloneExpression { Source: var source } && OwnershipAnalyzer.Unwrapped(source) is LocalReferenceExpression { Local: { IsRef: true, IsReadonly: false, Parameter: null } }
            ? source
            : leaf;
    }

    private static SlotMove? Through(Expression leaf, UseKind kind, Dictionary<Expression, Expression> leases, LocalOwnership locals, object root, CloneDerivation clones)
    {
        return leases.TryGetValue(leaf, out var initializer)
            ? locals.Selected(initializer).Select(source => Refusal(source, kind, root, clones)).FirstOrDefault(move => move is not null) is { } move ? move with { Leaf = leaf } : null
            : null;
    }

    private static Dictionary<Expression, Expression> Leases(IReadOnlyList<object> nodes, LocalOwnership locals, CloneDerivation clones)
    {
        var initializers = nodes.OfType<LocalDeclarationStatement>().Where(declaration => declaration.Initializer is not null && LocalOwnership.IsCandidate(declaration.Local, clones))
            .DistinctBy(declaration => declaration.Local).ToDictionary(declaration => declaration.Local, declaration => declaration.Initializer!);
        var leases = new Dictionary<Expression, Expression>(ReferenceEqualityComparer.Instance);

        foreach(var (local, site, _) in locals.Failures)
        {
            var leaf = site is InvocationExpression call ? ThisTiers.ReceiverOf(call) : site;
            if(leaf is LocalReferenceExpression { Local: var used } && ReferenceEquals(used, local) && Lender(local, initializers, locals) is { } initializer)
            {
                leases[leaf] = initializer;
            }
        }

        return leases;
    }

    private static Expression? Lender(LocalVariable local, Dictionary<LocalVariable, Expression> initializers, LocalOwnership locals)
    {
        if(initializers.TryGetValue(local, out var initializer))
        {
            return initializer;
        }

        var seen = new HashSet<LocalVariable>(ReferenceEqualityComparer.Instance);
        var lender = locals.PatternOf(local)?.Scrutinee;
        while(lender is not null && OwnershipAnalyzer.Unwrapped(lender) is LocalReferenceExpression { Local: var source } && seen.Add(source) && locals.IsLoan(source)
            && (initializers.GetValueOrDefault(source) ?? locals.PatternOf(source)?.Scrutinee) is { } next)
        {
            lender = next;
        }

        return lender;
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
        if(alias.Root is { } start && OwnedProvenance.ThroughView(start))
        {
            return false;
        }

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
            UseKind.Pattern => "move into a pattern",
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