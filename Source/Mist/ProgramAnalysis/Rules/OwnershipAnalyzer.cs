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
            var owning = OwningMethod(root, context.Model.Clones);
            var flow = new OwnershipFlow(context, tiers, DeclaringBlocks(root.Root), WithScopes.Of(root.Root), Parents(root.Root), owning, LocalOwnership.For(root.Root),
                self: ThisPlaces.Root(root.Member, root.Root, tiers), handOuts: HandOuts.For(root.Root, context));
            flow.Judge(graph, flow.Entry(root));

            if(owning is { Body: { } body })
            {
                JudgeOwnedReturns(context, owning, body, new Origins(body, owning, ScopeKind.Readonly));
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

    private static void JudgeOwnedReturns(AnalysisContext context, Method method, object node, Origins origins)
    {
        foreach(var child in BodyWalker.ChildrenOf(node))
        {
            if(child is LambdaExpression or LocalFunctionStatement or AsyncBlockExpression)
            {
                continue;
            }

            if(child is ReturnStatement { Value: { } value } && !YieldsOwned(value, method, origins))
            {
                context.Report(ProgramAnalysisDiagnostics.OwnedReturnNotOwned, value.Node, [value], new NameValue(method.Name), new NameValue(Unowned(value, method)));
            }

            JudgeOwnedReturns(context, method, child, origins);
        }
    }

    internal static bool YieldsOwned(Expression value, Method? method, Origins origins)
    {
        if((Origins.IsUnchangeable(value.Type) && !OwnedSlots.IsOwnedValue(value.Type))
            || (Unwrapped(value) is LocalReferenceExpression { Local: var parameter } && DeclarationTiers.RefusesParameter(parameter, OwnedSlots.Clones))
            || ClrBoundary.RefusedResult(value, OwnedSlots.Clones))
        {
            return true;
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
            FieldReferenceExpression field => OwnedSlots.IsV2(field.Field) || IsOwnDrop(method),
            MemberAccessExpression { Receiver: ThisExpression, Member: FieldResult found } => OwnedSlots.IsV2(found.Field) || IsOwnDrop(method),
            _ => false,
        };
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

    internal static string? HeldByAnotherOwner(Expression value, Method? method)
    {
        return HeldBy(value, method, (field, _) => OwnedSlots.IsV2(field));
    }

    internal static string? HeldInSlot(Expression value, Method? method)
    {
        return HeldBy(value, method, OwnedSlots.IsOwned);
    }

    private static string? HeldBy(Expression value, Method? method, Func<Field, IMistType?, bool> owned)
    {
        var (field, receiver) = Unwrapped(value) switch
        {
            FieldReferenceExpression reference when owned(reference.Field, reference.Field.DeclaringType) => (reference.Field.Name, null),
            MemberAccessExpression { Member: FieldResult found } access when owned(found.Field, access.Receiver.Type) => (found.Field.Name, access.Receiver),
            _ => (null, null),
        };

        return field is not null && !(method?.DeclaredThisTier == ThisTier.Owned && receiver is null or ThisExpression) ? field : null;
    }

    internal static string Unowned(Expression value, Method? method = null)
    {
        return Unwrapped(value) switch
        {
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
            var leaf => [leaf],
        };
    }

    private static Dictionary<LocalVariable, Block> DeclaringBlocks(object root)
    {
        var blocks = new Dictionary<LocalVariable, Block>(ReferenceEqualityComparer.Instance);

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