using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// Moves and leases belong to <see cref="OwnershipFlow"/> and destinations to <see cref="OwnedDestinations"/>.
/// Owned returns use <see cref="Origins"/> without flow; an owned receiver includes its owned fields.
/// </summary>
internal sealed class OwnershipAnalyzer : IProgramAnalyzer
{
    public string Id => "ownership-borrow-checking";

    public void Analyze(AnalysisContext context)
    {
        var tiers = new ThisTiers();

        foreach(var root in context.Bodies)
        {
            var graph = context.GraphOf(root);
            var self = ThisPlaces.Root(root.Member, root.Root);
            var flow = new OwnershipFlow(context, tiers, DeclaringBlocks(root.Root), WithScopes.Of(root.Root, self), Parents(root.Root), OwningMethod(root, context.Model.Clones), LocalOwnership.For(root.Root),
                self: self, handOuts: RefusedLeaves.For(root.Root, context), moving: PatternOwnershipAnalyzer.Moving(context, root));
            flow.Judge(graph, flow.Entry(root));

            foreach(var (returned, method) in UnownedReturns(context, root))
            {
                context.Report(ProgramAnalysisDiagnostics.OwnedReturnNotOwned, returned.Node, [returned], new NameValue(method.Name), new NameValue(Unowned(returned, method)));
            }

            OwnedDestinations.Judge(context, root);
        }

        foreach(var type in context.Types.OfType<ConcreteType>())
        {
            OwnedDestinations.JudgeDefaults(context, type);
        }
    }

    private static Method? OwningMethod(SourceRoot root, CloneDerivation clones)
    {
        return root.Member is Method { Body: { } body } method && ReferenceEquals(body, root.Root) && ReturnsOwned(method)
            && !FreshReturns.Judged(method, clones) && !DeclarationTiers.Refuses(method, clones) ? method : null;
    }

    internal static bool ReturnsOwned(Method method)
    {
        return method.Modifiers.IsOwned || method.ReturnOwnership == OwnershipKind.Owned;
    }

    internal static IEnumerable<(Expression Returned, Method Method)> UnownedReturns(AnalysisContext context, SourceRoot root)
    {
        return OwningMethod(root, context.Model.Clones) is { Body: { } body } owning
            ? UnownedReturns(context, owning, body, body, new Origins(body, owning, ScopeKind.Readonly)).Select(returned => (returned, owning))
            : [];
    }

    /// <summary>
    /// A local whose tier is inferred owns what it returns only when its inference made it owned: purity's reading of a struct
    /// local as the scope's own copy is field-blind, and a copy of <c>this</c> in a type's own <c>Clone()</c> is never cloned,
    /// so it shares the receiver's owned fields.
    /// </summary>
    private static bool? InferredOwner(Expression returned, object root)
    {
        var leaf = Unwrapped(returned) is CloneExpression clone && LocalOwnership.IsElided(clone) ? Unwrapped(clone.Source) : Unwrapped(returned);
        return leaf is LocalReferenceExpression { Local: var local } && LocalOwnership.IsCandidate(local) && LocalOwnership.For(root) is var locals && !locals.Failed(local)
            ? locals.Of(local) == ThisTier.Owned
            : null;
    }

    private static IEnumerable<Expression> UnownedReturns(AnalysisContext context, Method method, object body, object node, Origins origins)
    {
        foreach(var child in BodyWalker.ChildrenOf(node))
        {
            if(child is LambdaExpression or LocalFunctionStatement or AsyncBlockExpression)
            {
                continue;
            }

            if(child is ReturnStatement { Value: { } value })
            {
                var locals = LocalOwnership.For(body);
                foreach(var returned in Unrefused(context, value).SelectMany(kept => Unwrapped(locals.Effective(kept)) is SwitchExpression or CoalesceExpression ? locals.Selected(kept) : [kept])
                    .Where(returned => !(InferredOwner(returned, body) ?? YieldsOwned(returned, method, origins))))
                {
                    yield return returned;
                }
            }

            foreach(var returned in UnownedReturns(context, method, body, child, origins))
            {
                yield return returned;
            }
        }
    }

    internal static bool Refused(AnalysisContext context, Expression value)
    {
        return Unrefused(context, value, consumed: false) is [];
    }

    /// <summary>
    /// A consumed value also leaves out a context binding of an owned value: its <c>with</c> scope keeps the value, so the ownership
    /// flow refuses every use that would consume it (MIST0479, ownership-v3 20.1).
    /// </summary>
    internal static IReadOnlyList<Expression> Unrefused(AnalysisContext context, Expression value, bool consumed = true)
    {
        var root = context.RootOf(value) ?? value;
        var refused = RefusedLeaves.For(root, context);

        if(refused.Contains(Unwrapped(value)) || (consumed && IsInstalledContext(value)))
        {
            return [];
        }

        var leaves = LocalOwnership.For(root).Selected(value).ToList();
        return leaves.Exists(leaf => refused.Contains(leaf) || (consumed && IsInstalledContext(leaf)))
            ? [.. leaves.Where(leaf => !refused.Contains(leaf) && !(consumed && IsInstalledContext(leaf)))]
            : [value];
    }

    private static bool IsInstalledContext(Expression value)
    {
        return Unwrapped(value) is LocalReferenceExpression { Local: var bound } && IsInstalledContext(bound);
    }

    internal static bool IsInstalledContext(LocalVariable local)
    {
        return local.IsContextBound && OwnedSlots.IsOwnedValue(local.Type);
    }

    internal static bool YieldsOwned(Expression value, Method? method, Origins origins)
    {
        if((Origins.IsUnchangeable(value.Type) && !OwnedSlots.IsOwnedValue(value.Type))
            || (Unwrapped(value) is LocalReferenceExpression { Local: var parameter } && DeclarationTiers.RefusesParameter(parameter, OwnedSlots.Clones))
            || ClrBoundary.RefusedResult(value, OwnedSlots.Clones)
            || (Unwrapped(value) is InvocationExpression { Signature: { } called } && DeclarationTiers.RefusesRefReturn(called)))
        {
            return true;
        }

        if(Unwrapped(value) is SwitchExpression or CoalesceExpression)
        {
            return Selected(value).All(leaf => YieldsOwned(leaf, method, origins));
        }

        if(Unwrapped(value) is LocalReferenceExpression { Local: var held } && IsDeclaredLease(held))
        {
            return false;
        }

        if(origins.Of(value) is Origin.Own)
        {
            return Unwrapped(value) is not LocalReferenceExpression { Local: { Ownership: not OwnershipKind.Owned } local } || !origins.Escapes(local);
        }

        if(method?.DeclaredThisTier != ThisTier.Owned && !IsOwnDrop(method))
        {
            return false;
        }

        return Unwrapped(value) switch
        {
            ThisExpression => method?.DeclaredThisTier == ThisTier.Owned,
            LocalReferenceExpression { Local: var receiver } when ReferenceEquals(receiver, ThisTiers.ExtensionReceiver(method)) => method?.DeclaredThisTier == ThisTier.Owned,
            FieldReferenceExpression or MemberAccessExpression { Receiver: ThisExpression, Member: FieldResult } => IsOwnDrop(method),
            _ => false,
        };
    }

    /// <summary>
    /// A local declared <c>borrowed</c>, <c>frozen</c> or <c>readonly ref</c>: a Lease (ownership-v3 glossary), which never
    /// hands over the value it names, whatever destination it reaches.
    /// </summary>
    internal static bool IsDeclaredLease(LocalVariable local)
    {
        return local is { Parameter: null, IsContextBound: false }
            && (local.IsRef ? local.IsReadonly : local.Ownership is OwnershipKind.Borrowed or OwnershipKind.Frozen);
    }

    /// <summary>
    /// A type's own <c>Drop()</c> may hand back a field only where calling it consumes the whole object, so the field
    /// leaves nothing behind (ownership-v3 Requirements 1.8 and 9.2): a linear or affine type's, or one taking
    /// <c>this</c> owned. On any other type an explicit call is an ordinary call, and the field would gain a second owner.
    /// </summary>
    internal static bool IsOwnDrop(Method? method)
    {
        return method is { Name: "Drop", ParametersList.Count: 0, Modifiers.IsStatic: false, DeclaringType: ConcreteType declaring }
            && (method.DeclaredThisTier == ThisTier.Owned || Substructural(declaring) is SubstructuralDiscipline.Linear or SubstructuralDiscipline.Affine);
    }

    internal static string Unowned(Expression value, Method? method = null)
    {
        return Unwrapped(value) switch
        {
            CloneExpression clone when LocalOwnership.IsElided(clone) => Unowned(clone.Source, method),
            ThisExpression => "'this' is the receiver, which the caller still holds",
            LocalReferenceExpression { Local: var local } when ReferenceEquals(local, ThisTiers.ExtensionReceiver(method))
                => $"'{local.Name}' is the receiver, which the caller still holds",
            LocalReferenceExpression { Local: { Parameter: not null } parameter } => $"parameter '{parameter.Name}' is not owned, so the caller may still hold its value",
            LocalReferenceExpression { Local: var local } => $"local '{local.Name}' is neither owned nor a fresh value nothing else keeps",
            FieldReferenceExpression field => $"field '{field.Field.Name}' is storage other references reach",
            MemberAccessExpression { Member: FieldResult found } => $"field '{found.Field.Name}' is storage other references reach",
            InvocationExpression { Method: { } called } => $"'{called.Name}' does not return owned",
            _ => "it is neither fresh, moved from an owned binding, nor of a type that cannot change",
        };
    }

    internal static Expression Unwrapped(Expression expression)
    {
        return expression switch
        {
            ImplicitConversionExpression { Operator: null } conversion => Unwrapped(conversion.Operand),
            CastExpression { Operator: null } cast => Unwrapped(cast.Operand),
            AsExpression converted => Unwrapped(converted.Operand),
            _ => expression,
        };
    }

    // A selection (switch, coalescing) forwards one of several values without owning any, so provenance
    // reads through it to the value each arm selects, just as <see cref="Unwrapped"/> reads through a
    // transparent conversion. A selection whose arms all name one place IS that place; one whose arms
    // disagree, or that selects a fresh value, has no single place and stays opaque here.
    internal static Expression Resolved(Expression expression)
    {
        var unwrapped = Unwrapped(expression);

        if(unwrapped is not (SwitchExpression or CoalesceExpression))
        {
            return unwrapped;
        }

        var leaves = Selected(unwrapped).ToList();
        var places = leaves.Select(Place.Of).ToList();

        return places.Count != 0 && places.All(place => place is { } named && named.Equals(places[0])) ? leaves[0] : unwrapped;
    }

    internal static IEnumerable<Expression> Selected(Expression expression)
    {
        return Unwrapped(expression) switch
        {
            SwitchExpression choice => choice.Arms.SelectMany(arm => Selected(arm.Result)),
            CoalesceExpression coalesce => Selected(coalesce.Left).Concat(Selected(coalesce.Right)),
            AssignmentExpression stored => Selected(stored.Target),
            var leaf => [leaf],
        };
    }

    private static Dictionary<LocalVariable, object> DeclaringBlocks(object root)
    {
        var blocks = PatternBindings.Homes(root);

        foreach(var scope in BodyWalker.DescendantsAndSelf(root).OfType<WithBlockStatement>().Where(scope => scope.Binding is not null))
        {
            blocks[scope.Binding!] = scope.Body;
        }

        foreach(var block in BodyWalker.DescendantsAndSelf(root).OfType<Block>())
        {
            foreach(var declaration in block.Statements.OfType<LocalDeclarationStatement>())
            {
                blocks[declaration.Local] = block;
            }

            foreach(var target in block.Statements.OfType<TupleDeconstructionStatement>().SelectMany(deconstruction => deconstruction.Targets))
            {
                blocks[target] = block;
            }
        }

        return blocks;
    }

    internal static Dictionary<object, object> Parents(object root)
    {
        var parents = new Dictionary<object, object>(ReferenceEqualityComparer.Instance);

        foreach(var node in BodyWalker.DescendantsAndSelf(root))
        {
            foreach(var child in BodyWalker.ChildrenOf(node))
            {
                parents[child] = node;
            }
        }

        return parents;
    }

    internal static bool Tracked(LocalVariable local)
    {
        if(Substructural(local.Type) is SubstructuralDiscipline.Linear or SubstructuralDiscipline.Affine)
        {
            return true;
        }

        return DeclarationTiers.Honoured(local, OwnedSlots.Clones) == OwnershipKind.Owned
            && (OwnedSlots.IsOwnedValue(local.Type) || ResultTransfers.Payloads(local.Type).Count > 0);
    }

    internal static SubstructuralDiscipline Substructural(IMistType type)
    {
        return ResultTransfers.Discipline(type);
    }
}