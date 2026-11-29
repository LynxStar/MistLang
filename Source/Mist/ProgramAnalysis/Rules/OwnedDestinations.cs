using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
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
/// The binder clones owned binding and parameter sources when Clone exists; other sources still need
/// judgment here. Every owned slot must contain an owned value in every scope, since the purity judge
/// trusts that invariant when assigning Own provenance (ownership-v2 Requirement 6.9).
/// </summary>
internal static class OwnedDestinations
{
    public static void Judge(AnalysisContext context, SourceRoot root)
    {
        var method = root.Member as Method;
        var origins = new Origins(root.Root, root.Member, ScopeKind.Readonly);

        switch(root.Member)
        {
            case Field field when ReferenceEquals(field.Initializer, root.Root) && OwnedSlots.IsOwned(field, field.DeclaringType):
                Require(context, field.Initializer, $"owned field '{field.Name}'", method, origins);
                break;

            case Constructor { ChainedConstructor: { } target } when TierAnalyzer.ChainedParameter(root) is { } chained
                && (IsOwned(chained) || ForeignMembers.Taken(chained, target, (Expression)root.Root, context.Model.Clones) != chained.Modifier):
                Require(context, (Expression)root.Root, $"owned parameter '{chained.Name}'", method, origins);
                break;
        }

        Visit(context, root.Root, method, origins, storesJudgedByPurity: Promised(root), OwnershipAnalyzer.Parents(root.Root));
    }

    private static void Visit(AnalysisContext context, object node, Method? method, Origins origins, bool storesJudgedByPurity, IReadOnlyDictionary<object, object> parents)
    {
        switch(node)
        {
            case LocalDeclarationStatement { Local: var local, Initializer: { } value } when Owned(local) || InferredOwned(context, local, value):
                Require(context, value, $"owned binding '{local.Name}'", method, origins);
                break;

            case LocalDeclarationStatement { Local: var local, Initializer: { } value }:
                RequireOwner(context, local, value, consumed: false);
                break;

            case AssignmentExpression refused when StorageLocations.NotAssignable(refused.Target) is not null:
                break;

            case AssignmentExpression or SwapExpression or ReplaceExpression:
                foreach(var operand in Deconstructions.Splits(node).Where(operand => OwnedTypes.IsOwnedValue(operand.Type, context.Model.Clones) && !RefusedSplit(context, node, operand)))
                {
                    Require(context, operand, "the deconstruction that takes it apart", method, origins);
                }

                foreach(var (target, value, operand) in node switch
                {
                    AssignmentExpression assignment => Deconstructions.Elements(assignment),
                    ReplaceExpression replace => [(replace.Slot, replace.Value, null)],
                    _ => [],
                })
                {
                    if(operand is not null)
                    {
                        if(target is LocalReferenceExpression { Local: var split })
                        {
                            RequireOwner(context, split, value, consumed: true);
                        }
                    }
                    else if(target is LocalReferenceExpression { Local: var local } && (Owned(local) || InferredOwned(context, local, value)))
                    {
                        Require(context, value, $"owned binding '{local.Name}'", method, origins);
                    }
                    else
                    {
                        if(target is LocalReferenceExpression { Local: var lease } && node is AssignmentExpression assigned && Exchanges.TakeOf(assigned) is null)
                        {
                            RequireOwner(context, lease, value, consumed: false);
                        }

                        if(!storesJudgedByPurity && Destination(target, origins) is { } destination)
                        {
                            Require(context, value, destination, method, origins);
                        }
                    }
                }

                break;

            case TupleDeconstructionStatement deconstruction:
                foreach(var operand in Deconstructions.Splits(node).Where(operand => OwnedTypes.IsOwnedValue(operand.Type, context.Model.Clones) && !RefusedSplit(context, node, operand)))
                {
                    Require(context, operand, "the deconstruction that takes it apart", method, origins);
                }

                if(Unwrapped(LocalOwnership.Taken(deconstruction)) is TupleLiteralExpression taken && taken.Elements.Count == deconstruction.Targets.Count)
                {
                    for(var i = 0; i < taken.Elements.Count; i++)
                    {
                        if(InferredOwned(context, deconstruction.Targets[i], taken.Elements[i]))
                        {
                            Require(context, taken.Elements[i], $"owned binding '{deconstruction.Targets[i].Name}'", method, origins);
                        }
                    }
                }

                break;

            case TupleLiteralExpression literal when Builds(literal, parents, context.Model.Clones):
                foreach(var element in literal.Elements.Where(element => OwnedTypes.IsOwnedValue(element.Type, context.Model.Clones)))
                {
                    Require(context, element, "an owned tuple", method, origins);
                }

                break;

            case CompoundAssignmentExpression { Target: LocalReferenceExpression { Local: var local } } compound when Owned(local):
                Require(context, compound, $"owned binding '{local.Name}'", method, origins);
                break;

            case CompoundAssignmentExpression compound when !storesJudgedByPurity && Destination(compound.Target, origins) is { } destination:
                Require(context, compound, destination, method, origins);
                break;

            case ObjectInitializerAssignment { IsTargetFailed: false, Add: null } entry when !storesJudgedByPurity && Destination(entry.Member, holder: null) is { } destination:
                Require(context, entry.Value, destination, method, origins);
                break;

            case CloneExpression { CopiesOwnedFields: true } copy when !LocalOwnership.IsElided(copy) && OwnedStructCopies.Of(copy.Type, context.Model.Clones).Refusal is { } refusal:
                var reason = CloneDerivation.Describe(copy.Type, refusal);
                if(!refusal.Remedied)
                {
                    reason += "; give that field's type a 'Clone()' of its own or move from an owned source";
                }

                context.Report(ProgramAnalysisDiagnostics.NotClonable, copy.Node, [copy], DiagnosticSnapshot.Type(copy.Type), new NameValue(reason));
                break;

            case InvocationExpression invocation:
                RequireDerivable(context, invocation);
                break;

            case CastExpression { Operator: CastOperator { CopiesDerivedClone: true } } cast:
                RequireDerivable(context, cast, context.Model.Clones.Judge(cast.Operand.Type).Kind == CloneKind.Refused ? cast.Operand.Type : cast.TargetType);
                break;
        }

        if(CallArguments.Of(node, context.Model.Clones) is { } arguments)
        {
            var consumed = ConsumedSpreads(node, arguments, context.Model.TypeInterner).ToList();

            foreach(var (operand, _) in consumed)
            {
                Require(context, operand, "the call its spread fills", method, origins);
            }

            var whole = consumed.Concat(RefusedSpreads(node, arguments, context.Model.TypeInterner)).ToList();
            Arguments(context, [.. arguments.Where(pair => !whole.Any(spread => spread.Slots.Any(slot => ReferenceEquals(slot.Argument, pair.Argument))))], method, origins);
        }

        var nested = storesJudgedByPurity && node is not (LambdaExpression or LocalFunctionStatement);

        foreach(var child in BodyWalker.ChildrenOf(node))
        {
            Visit(context, child, method, origins, nested, parents);
        }
    }

    internal static IEnumerable<(Expression Operand, IReadOnlyList<CallArgument> Slots)> ConsumedSpreads(
        object call, IReadOnlyList<CallArgument> pairs, TypeInterner? interner)
    {
        return Spreads(call, pairs, interner, refused: false);
    }

    internal static bool Builds(TupleLiteralExpression literal, IReadOnlyDictionary<object, object> parents, CloneDerivation clones)
    {
        return OwnedTypes.IsOwnedValue(literal.Type, clones) && !OwnedTypes.UndroppedTuple(literal.Type) && !Deconstructions.IsSplit(literal, parents)
            && literal.Elements.All(element => OwnedTypes.Holdable(element.Type, clones));
    }

    private static IEnumerable<(Expression Operand, IReadOnlyList<CallArgument> Slots)> RefusedSpreads(
        object call, IReadOnlyList<CallArgument> pairs, TypeInterner? interner)
    {
        return Spreads(call, pairs, interner, refused: true);
    }

    private static IEnumerable<(Expression Operand, IReadOnlyList<CallArgument> Slots)> Spreads(
        object call, IReadOnlyList<CallArgument> pairs, TypeInterner? interner, bool refused)
    {
        var foreign = ForeignMembers.Is(CallArguments.Callee(call));

        return Deconstructions.Spreads(pairs).Where(spread => Deconstructions.Consumes(spread.Slots)
            && refused == (!foreign && HandOuts.RefusesAny(spread.Slots.Select(slot => (slot.Argument.Type, slot.Parameter.Type)), OwnedSlots.Clones, interner)));
    }

    private static bool RefusedSplit(AnalysisContext context, object node, Expression operand)
    {
        if(node is AssignmentExpression assignment)
        {
            return HandOuts.RefusesAny(
                Deconstructions.Elements(assignment).Where(element => ReferenceEquals(element.Operand, operand)).Select(element => (element.Value.Type, element.Target.Type)),
                context.Model.Clones, context.Model.TypeInterner);
        }

        return node is TupleDeconstructionStatement deconstruction && ValueTargets.Elements(operand.Type) is { } elements && elements.Count == deconstruction.Targets.Count
            && HandOuts.RefusesAny(elements.Select((element, i) => (element, deconstruction.Targets[i].Type)), context.Model.Clones, context.Model.TypeInterner);
    }

    private static void RequireOwner(AnalysisContext context, LocalVariable local, Expression value, bool consumed)
    {
        var tier = DeclarationTiers.Honoured(local, OwnedSlots.Clones) switch
        {
            OwnershipKind.Borrowed => "borrowed",
            OwnershipKind.Frozen => "frozen",
            _ => PatternLease(context, local, value),
        };

        if(local.IsRef || local.Parameter is { Modifier.IsRef: true } || tier is null)
        {
            return;
        }

        var unowned = consumed ? "an element of the tuple this deconstruction consumes"
            : OwnershipAnalyzer.Selected(value).Any(leaf => OwnedTypes.IsOwnedValue(leaf.Type, context.Model.Clones) && Fresh(leaf)) ? "a fresh value" : null;

        if(unowned is not null)
        {
            context.Report(
                ProgramAnalysisDiagnostics.LeaseOfUnownedValue, value.Node, [value],
                new EnumValue(tier), new NameValue(local.Name), new NameValue(unowned));
        }
    }

    private static string? PatternLease(AnalysisContext context, LocalVariable local, Expression value)
    {
        return LocalOwnership.IsCandidate(local) && LocalOwnership.For(context.RootOf(value) ?? value) is var locals && locals.PatternOf(local) is not null && !locals.Failed(local)
            ? locals.Of(local) switch
            {
                ThisTier.Borrowed => "borrowed",
                ThisTier.Frozen => "frozen",
                ThisTier.ReadonlyRef => "readonly ref",
                _ => null,
            }
            : null;
    }

    private static bool Fresh(Expression leaf)
    {
        return leaf switch
        {
            _ => LocalOwnership.Fresh(leaf),
        };
    }

    private static bool Promised(SourceRoot root)
    {
        var modifiers = root.Member switch
        {
            Method member when ReferenceEquals(member.Body, root.Root) => member.Modifiers,
            Property property => PurityInference.AccessorOf(property.Getter, property.Setter, root.Root) is { } accessor ? accessor.OwnModifiers ?? property.Modifiers : null,
            Indexer indexer => PurityInference.AccessorOf(indexer.Getter, indexer.Setter, root.Root) is { } accessor ? accessor.OwnModifiers ?? indexer.Modifiers : null,
            _ => (MemberModifiers?)null,
        };

        return modifiers is { IsPure: true } or { IsLocal: true };
    }

    public static void JudgeDefaults(AnalysisContext context, ConcreteType type)
    {
        if(type.DefaultBlock is { } block)
        {
            JudgeEntries(context, block.Entries, type);
        }
    }

    private static void JudgeEntries(AnalysisContext context, IReadOnlyList<DefaultEntry> entries, MemberType? holder)
    {
        foreach(var entry in entries)
        {
            var field = (holder as ConcreteType)?.FieldsList.Find(candidate => candidate.Name == entry.FieldName && !candidate.Modifiers.IsStatic);

            switch(entry)
            {
                case DefaultValueEntry valued when field is not null && OwnedSlots.IsOwned(field, holder):
                    Require(context, valued.Value, $"owned field '{field.Name}'", null, new Origins(valued.Value, null, ScopeKind.Readonly));
                    break;

                case DefaultBindingEntry binding:
                    JudgeEntries(context, binding.NestedEntries, PurityJudge.DefinitionOf(binding.BoundType ?? field?.Type ?? UnknownType.Instance) as MemberType);
                    break;
            }
        }
    }

    private static void Arguments(
        AnalysisContext context, IReadOnlyList<CallArgument> arguments, Method? method, Origins origins)
    {
        foreach(var pair in arguments.Where(pair => pair.Taken.Ownership == OwnershipKind.Owned
            && (pair.Taken == pair.Parameter.Modifier || pair.Converted ? !pair.Parameter.IsFlattened : !ClrBoundary.Obligation(pair.Argument.Type))))
        {
            Require(context, pair.Argument, pair.Converted ? "the copy its conversion makes" : $"owned parameter '{pair.Parameter.Name}'", method, origins);
        }
    }

    private static bool IsOwned(Parameter parameter)
    {
        return parameter.Modifier.Ownership == OwnershipKind.Owned && !parameter.IsFlattened;
    }

    private static bool InferredOwned(AnalysisContext context, LocalVariable local, Expression value)
    {
        return LocalOwnership.IsCandidate(local) && LocalOwnership.For(context.RootOf(value) ?? value) is var locals
            && locals.Of(local) == ThisTier.Owned && !locals.Failed(local) && OwnedTypes.IsOwnedValue(value.Type, context.Model.Clones)
            && !locals.Selected(value).All(LocalOwnership.Fresh);
    }

    private static bool Owned(LocalVariable local)
    {
        return DeclarationTiers.Honoured(local, OwnedSlots.Clones) == OwnershipKind.Owned;
    }

    private static string? Destination(Expression target, Origins origins)
    {
        return target switch
        {
            FieldReferenceExpression { Field: var field } when OwnedSlots.IsOwned(field, field.DeclaringType) && !OwnedFieldTypes.RefusedType(field, OwnedSlots.Clones)
                => $"owned field '{field.Name}'",
            MemberAccessExpression { Member: var member, Receiver: var receiver } => Destination(member, receiver.Type),
            LocalReferenceExpression { Local: { IsRef: true } local } when origins.ReferentOf(local) is { } referent && IsOwningSlot(referent, origins) => $"the owned slot '{local.Name}' refers to",
            InvocationExpression { Signature: { Modifiers.IsRef: true } called } => $"the slot '{called.Name}' returns a reference to",
            _ => null,
        };
    }

    private static bool IsOwningSlot(Expression referent, Origins origins)
    {
        return Unwrapped(referent) switch
        {
            FieldReferenceExpression { Field: var field } => OwnedSlots.IsOwned(field, field.DeclaringType),
            MemberAccessExpression { Member: FieldResult { Field: var field }, Receiver: var receiver } => OwnedSlots.IsOwned(field, receiver.Type),
            LocalReferenceExpression { Local: { IsRef: true } local } => origins.ReferentOf(local) is { } inner && IsOwningSlot(inner, origins),
            _ => origins.IsOwnedSlot(referent),
        };
    }

    private static string? Destination(LookupResult? member, IMistType? holder)
    {
        return member switch
        {
            FieldResult { Field: var field } when OwnedSlots.IsOwned(field, holder) && !OwnedFieldTypes.RefusedType(field, OwnedSlots.Clones) => $"owned field '{field.Name}'",
            _ => null,
        };
    }

    private static void Require(AnalysisContext context, Expression value, string destination, Method? method, Origins origins)
    {
        var selected = Unwrapped(LocalOwnership.For(context.RootOf(value) ?? value).Effective(value)) is SwitchExpression or CoalesceExpression;
        if(OwnershipAnalyzer.Unrefused(context, value) is not [var judged] || !ReferenceEquals(judged, value) || selected)
        {
            foreach(var leaf in OwnershipAnalyzer.Unrefused(context, value).SelectMany(kept => ReferenceEquals(kept, value) ? LocalOwnership.For(context.RootOf(value) ?? value).Selected(value) : [kept]))
            {
                Require(context, leaf, destination, method, origins);
            }

            return;
        }

        if(Unwrapped(value) switch
        {
            FieldReferenceExpression { Field: var field } => field,
            MemberAccessExpression { Member: FieldResult { Field: var field } } => field,
            _ => null,
        } is { } read && DisciplineAnalyzer.StaticOwned(read, context.Model.Clones))
        {
            return;
        }

        var locals = LocalOwnership.For(context.RootOf(value) ?? value);
        value = locals.Effective(value);
        var localSource = Unwrapped(value) as LocalReferenceExpression;
        if((localSource is { Local: var failed } && (locals.Failed(failed) || locals.RefusedSource(failed) || InstalledContext(failed) || DeclarationTiers.RefusesParameter(failed, context.Model.Clones)))
            || RefusedConversion(value))
        {
            return;
        }

        if(localSource is { Local: { Parameter: null, IsContextBound: false, IsRef: false, Ownership: OwnershipKind.Borrowed } } && OwnedTypes.IsOwnedValue(value.Type, context.Model.Clones))
        {
            context.Report(
                ProgramAnalysisDiagnostics.OwnedSourceNotOwned, value.Node, [value], new NameValue(destination),
                new NameValue(OwnershipAnalyzer.Unowned(value, method) + WhyNotCloned(context, value.Type)));
            return;
        }

        if(method is Constructor && Unwrapped(value) is ThisExpression && OwnedTypes.IsOwnedValue(value.Type, context.Model.Clones))
        {
            context.Report(
                ProgramAnalysisDiagnostics.OwnedSourceNotOwned, value.Node, [value], new NameValue(destination),
                new NameValue("'this' is the object this constructor is building, which the construction's caller will own"));
            return;
        }

        if((localSource is { Local: var inferred } && LocalOwnership.IsCandidate(inferred) && locals.Of(inferred) < ThisTier.Owned && NeedsAnOwner(value.Type))
            || (!OwnershipAnalyzer.YieldsOwned(value, method, origins) && !InfersOwnedThis(value, method, origins) && !(localSource is { Local: var inferredOwner } && ((LocalOwnership.IsCandidate(inferredOwner) && locals.Of(inferredOwner) == ThisTier.Owned) || locals.OwnsBinding(inferredOwner)))))
        {
            if(UnclonableOnlyThroughRefusedFields(value.Type, context.Model.Clones))
            {
                return;
            }

            context.Report(
                ProgramAnalysisDiagnostics.OwnedSourceNotOwned, value.Node, [value], new NameValue(destination),
                new NameValue(OwnershipAnalyzer.Unowned(value, method) + WhyNotCloned(context, value.Type)));
        }
        else if(Unwrapped(value) is LocalReferenceExpression { Local: var local } && !OwnershipAnalyzer.Tracked(local) && !(LocalOwnership.IsCandidate(local) && locals.Of(local) == ThisTier.Owned) && !locals.OwnsBinding(local)
            && OwnedProvenance.OwnershipOf(Unwrapped(value), context.Model.Clones) != OwnershipKind.Owned
            && !(locals.IsReceiver(local) && locals.Of(local) == ThisTier.Owned) && OwnershipFlow.Changeable(local.Type))
        {
            context.Report(
                ProgramAnalysisDiagnostics.OwnedSourceNotOwned, value.Node, [value], new NameValue(destination),
                new NameValue($"local '{local.Name}' is not an owned binding, so nothing stops it being used after the move"));
        }
    }

    // The flow's MIST0479 refuses the move of a linear or affine context binding (OwnershipFlow.Installed); any other
    // context binding is judged here like a local that is not owned.
    internal static bool InstalledContext(LocalVariable local)
    {
        return local.IsContextBound && OwnershipAnalyzer.Substructural(local.Type) is SubstructuralDiscipline.Linear or SubstructuralDiscipline.Affine;
    }

    private static bool RefusedConversion(Expression value)
    {
        var converted = Unwrapped(value) switch
        {
            ImplicitConversionExpression conversion => conversion.Operator,
            CastExpression cast => cast.Operator,
            _ => null,
        };

        return converted is not null && DeclarationTiers.GivesOwned(converted) && !OwnershipAnalyzer.ReturnsOwned(converted);
    }

    private static bool InfersOwnedThis(Expression value, Method? method, Origins origins)
    {
        var leaves = OwnershipAnalyzer.Selected(value).ToList();
        var self = ThisTiers.ExtensionReceiver(method);
        return leaves.Exists(leaf => ThisTiers.IsSelf(Unwrapped(leaf), self)) && leaves.TrueForAll(leaf => ThisTiers.IsSelf(Unwrapped(leaf), self) || OwnershipAnalyzer.YieldsOwned(leaf, method, origins))
            && method is { DeclaredThisTier: null, Body: not null } && new ThisTiers().Inferred(method) == ThisTier.Owned;
    }

    private static bool NeedsAnOwner(IMistType type)
    {
        return (!Origins.IsUnchangeable(type) && !ThisTiers.IsValue(type)) || OwnedSlots.IsOwnedValue(type);
    }

    private static void RequireDerivable(AnalysisContext context, InvocationExpression invocation)
    {
        if((invocation.Method?.SourceDeclaration ?? invocation.Method) is { IsDerivedClone: true }
            && invocation.Receiver is MemberAccessExpression { Receiver: { } receiver })
        {
            RequireDerivable(context, invocation, receiver.Type);
        }
    }

    private static void RequireDerivable(AnalysisContext context, Expression copying, IMistType type)
    {
        if(context.Model.Clones.Judge(type).Refusal is { } refusal)
        {
            context.Report(
                ProgramAnalysisDiagnostics.NotClonable, copying.Node, [copying],
                DiagnosticSnapshot.Type(type), new NameValue(CloneDerivation.Describe(type, refusal)));
        }
    }

    /// <summary>
    /// A field refused at its declaration (MIST0237) is that mistake's one report, so a type it alone keeps from being cloned
    /// leaves the move that would have cloned it silent; any other reason the type cannot be cloned is still reported.
    /// </summary>
    internal static bool UnclonableOnlyThroughRefusedFields(IMistType type, CloneDerivation clones)
    {
        return clones.Judge(type).Refusal is not null && IndependentRefusal(type, clones) is null;
    }

    private static CloneRefusal? IndependentRefusal(IMistType type, CloneDerivation clones)
    {
        return clones.Judge(type, (slot, declaring) => OwnedTypes.IsOwnedType(declaring, clones) && OwnedFieldTypes.WhyRefused(slot.Type, clones) is not null).Refusal;
    }

    private static string WhyNotCloned(AnalysisContext context, IMistType type)
    {
        return CloneDerivation.IsInMist((type is ConstructedType constructed ? constructed.Definition : type) as MistType)
            && IndependentRefusal(type, context.Model.Clones) is { } refusal
                ? $"; {CloneDerivation.Describe(type, refusal)}"
                : "";
    }

    private static Expression Unwrapped(Expression expression)
    {
        return expression switch
        {
            ImplicitConversionExpression { Operator: null } conversion => Unwrapped(conversion.Operand),
            CastExpression { Operator: null } cast => Unwrapped(cast.Operand),
            AsExpression converted => Unwrapped(converted.Operand),
            _ => expression,
        };
    }
}