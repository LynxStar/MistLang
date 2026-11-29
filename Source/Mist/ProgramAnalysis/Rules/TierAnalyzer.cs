using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

internal sealed class TierAnalyzer : IProgramAnalyzer
{
    public string Id => "ownership-borrow-checking";

    public void Analyze(AnalysisContext context)
    {
        var tiers = new ThisTiers();
        var assigned = context.Nodes.SelectMany(node => node switch
        {
            AssignmentExpression assignment => Deconstructions.Pairs(assignment).Select(pair => pair.Target),
            CompoundAssignmentExpression compound => [compound.Target],
            _ => [],
        }).ToHashSet(ReferenceEqualityComparer.Instance);

        foreach(var node in context.Nodes)
        {
            switch(node)
            {
                case InvocationExpression invocation:
                    if(invocation.Method is { Modifiers.IsStatic: false } method)
                    {
                        JudgeReceiver(context, tiers, invocation, method);
                    }

                    JudgeArguments(context, tiers, invocation);
                    break;

                case NewExpression or ObjectInitializerAssignment:
                    JudgeArguments(context, tiers, (Expression?)(node as NewExpression) ?? ((ObjectInitializerAssignment)node).Value, node);
                    break;

                case CompoundAssignmentExpression compound:
                    JudgeSetter(context, tiers, compound.Target);

                    if(CallArguments.IsOperatorCall(compound))
                    {
                        JudgeArguments(context, tiers, compound);
                    }

                    break;

                case Expression operation when CallArguments.IsOperatorCall(operation):
                    JudgeArguments(context, tiers, operation);
                    break;

                case LocalDeclarationStatement { Initializer: { } initializer } declaration:
                    var required = DeclarationTiers.Honoured(declaration.Local, context.Model.Clones) switch
                    {
                        OwnershipKind.Borrowed => ThisTier.Borrowed,
                        OwnershipKind.Frozen => ThisTier.Frozen,
                        _ => ThisTier.None,
                    };
                    JudgeAccess(context, tiers, initializer, initializer, required, declaration.Local.Name, "local");
                    break;

                case AssignmentExpression { IsCoalescing: true } coalescing:
                    JudgeSetter(context, tiers, coalescing.Target);
                    break;

                case AssignmentExpression { IsCoalescing: false } assignment:
                    foreach(var (target, _) in Deconstructions.Pairs(assignment))
                    {
                        JudgeSetter(context, tiers, target);
                    }

                    break;

                case CloneExpression { CopiesOwnedFields: false } clone when !LocalOwnership.IsElided(clone) && PurityJudge.CloneOf(clone.Source.Type) is { } copied
                    && !ThisTiers.IsOwnClone(context.MemberOf(clone)):
                    JudgeReceiver(context, tiers, clone, clone.Source, clone.Source.Type, copied.Name, tiers.Required(copied, clone.Source.Type));
                    break;

                case MemberAccessExpression or IndexExpression when !assigned.Contains(node) && tiers.GetterHolder(node) is { } read:
                    JudgeReceiver(context, tiers, (Expression)node, read, read.Type, (node as MemberAccessExpression)?.MemberName ?? "this[]", ThisTier.Borrowed, "read");
                    break;
            }
        }

        foreach(var root in context.Bodies)
        {
            if(ChainedParameter(root) is { } chained)
            {
                var argument = (Expression)root.Root;
                JudgeArgument(context, tiers, argument, argument, chained, ((Constructor)root.Member!).ChainedConstructor);
            }

            if(root.Member is Method { DeclaredThisTier: { } declared } method && ReferenceEquals(root.Root, method.Body)
                && (method.DeclaringType ?? method.DeclaringBlock?.ResolvedReceiverType) is { } receiverType && OwnedTypes.IsOwnedType(receiverType, context.Model.Clones)
                && tiers.Inferred(method) is var needed && needed > declared)
            {
                context.Report(
                    ProgramAnalysisDiagnostics.ThisTierInsufficient, method.DeclarationNode!, [],
                    new NameValue(method.Name), new EnumValue(ThisTiers.Display(declared)), new EnumValue(ThisTiers.Display(needed)),
                    new NameValue(method.DeclaringBlock?.Receiver?.Name ?? "this"));
            }

            JudgeGetter(context, root);
        }
    }

    private static void JudgeGetter(AnalysisContext context, SourceRoot root)
    {
        var (getter, setter, declaring, receiver, name) = root.Member switch
        {
            Property property => (property.Getter, property.Setter, property.DeclaringType ?? property.DeclaringBlock?.ResolvedReceiverType, property.DeclaringBlock?.Receiver, property.Name),
            Indexer indexer => (indexer.Getter, indexer.Setter, indexer.DeclaringType, null, "this[]"),
            _ => (null, null, null, null, ""),
        };

        if(getter is null || declaring is null || !OwnedTypes.IsOwnedType(declaring, context.Model.Clones)
            || !ReferenceEquals(PurityInference.AccessorOf(getter, setter, root.Root), getter))
        {
            return;
        }

        foreach(var written in ThisTiers.GetterWrites(root.Member!, root.Root))
        {
            context.Report(
                ProgramAnalysisDiagnostics.AccessorChangesThis, written.Node, [written],
                new NameValue(OwnershipFlow.Spelled(written) ?? Display(written)), new NameValue(name), new NameValue(receiver?.Name ?? "this"),
                new EnumValue(ThisTiers.Display(ThisTier.Borrowed)));
        }
    }

    internal static Parameter? ChainedParameter(SourceRoot root)
    {
        return root is { Member: Constructor { ChainedConstructor: { } chained } constructor, Root: Expression argument }
            && constructor.ChainArgumentsList.IndexOf(argument) is var index and >= 0
            && CallArguments.ParameterAt(chained.ParametersList, index) is { } parameter && !DeclarationTiers.Refuses(parameter, chained, OwnedSlots.Clones)
            ? parameter
            : null;
    }

    private static void JudgeReceiver(AnalysisContext context, ThisTiers tiers, InvocationExpression invocation, Method method)
    {
        if(ThisTiers.ReceiverOf(invocation) is { } receiver)
        {
            if(OwnershipAnalyzer.Refused(context, receiver) || (method.IsDerivedClone && context.Model.Clones.Judge(receiver.Type).Refusal is not null))
            {
                return;
            }

            var required = ThisTiers.IsValue(Requirement.Unrefined(receiver.Type)) && tiers.ChangesOrdinary(method) ? ThisTier.Borrowed : tiers.Required(method, receiver.Type);
            var filler = SlotFillers.IsSlot(method) ? tiers.Neediest(method, receiver.Type) : null;
            JudgeReceiver(context, tiers, invocation, receiver, receiver.Type, method.Name, required,
                because: filler is { } found && found.Tier > (method.DeclaredThisTier ?? ThisTier.None) ? $", which may be a '{TypeDisplay.Mist(found.Type)}' whose '{found.Filler.Name}' needs it,"
                    : FlowGraphs.Shared.Reads.InstalledThrough(method) is { } read ? $", which '{method.Name}' installs for '{read.Through}' to read from context as a {TypeDisplay.Mist(read.Key)}," : "");
        }
        else if(CallOperands.OnThis(invocation) && (method.DeclaringType ?? OwningType(context, invocation)) is { } declaring && !InConstructor(context, invocation, method))
        {
            JudgeReceiver(context, tiers, invocation, null, declaring, method.Name, tiers.Required(method, declaring));
        }
    }

    /// <summary>
    /// A local function's body is judged against the constructor's <c>this</c>, so every demand it makes is reported where it
    /// is made, and its call adds none of its own.
    /// </summary>
    private static bool InConstructor(AnalysisContext context, object at, Method function)
    {
        return context.MemberOf(at) is Constructor { Body: { } built } && BodyWalker.DescendantsAndSelf(built).OfType<LocalFunctionStatement>().Any(local => ReferenceEquals(local.Function, function));
    }

    private static void JudgeSetter(AnalysisContext context, ThisTiers tiers, Expression target)
    {
        var (receiver, member, name, declaring) = target switch
        {
            MemberAccessExpression { Member: PropertyResult { Property: { Modifiers.IsStatic: false, Setter: not null } found }, Receiver: var holder }
                => (holder, (object?)found, found.Name, found.DeclaringType),
            PropertyReferenceExpression { Property: { Modifiers.IsStatic: false, Setter: not null } found } => (null, found, found.Name, found.DeclaringType),
            IndexExpression { Indexer: { Setter: not null } indexer, Receiver: var holder } => (holder, indexer, "this[]", indexer.DeclaringType),
            _ => (null, null, "", null),
        };

        if(member is null || (ForeignMembers.Is(member) && !ChangesForeignStruct(receiver)) || (receiver?.Type ?? declaring) is not { } holderType)
        {
            return;
        }

        JudgeReceiver(context, tiers, target, receiver, holderType, name, ThisTier.Borrowed, "set");
    }

    private static bool ChangesForeignStruct(Expression? receiver)
    {
        return receiver is not null && Requirement.Unrefined(receiver.Type) is var held && ((held as ConstructedType)?.Definition ?? held) is StructType { IsIntrinsic: false, IsReadonly: false };
    }

    private static void JudgeReceiver(
        AnalysisContext context, ThisTiers tiers, Expression at, Expression? receiver, IMistType type, string member, ThisTier required, string action = "call", string because = "")
    {
        var ordinary = !OwnedTypes.IsOwnedType(type, context.Model.Clones);
        if((ordinary && (receiver is null || !ThisTiers.IsValue(Requirement.Unrefined(type)) || required < ThisTier.Borrowed))
            || ReportedAsThisTierInsufficient(context, tiers, at, receiver))
        {
            return;
        }

        var locals = LocalOwnership.For(context.RootOf(at) ?? at);
        var holder = receiver;
        if(ThisTiers.IsValue(type) && !OwnedSlots.IsOwnedValue(type))
        {
            if(required < ThisTier.Borrowed || (receiver is not null && !Stored(receiver, out holder)))
            {
                return;
            }
        }

        var provided = holder switch
        {
            null => ThisTiers.Source(context.MemberOf(at), context.RootOf(at), tiers),
            ThisExpression or FieldReferenceExpression => tiers.Provided(holder, context.MemberOf(at), context.RootOf(at)),
            MemberAccessExpression { Member: FieldResult { Field: var field } } access when OwnedSlots.IsOwned(field, access.Receiver.Type)
                => locals.Lends(holder),
            _ => locals.Provided(holder),
        };

        if(required > provided)
        {
            context.Report(
                ProgramAnalysisDiagnostics.ThisTierMismatch, at.Node, receiver is null ? [at] : [at, receiver],
                new EnumValue(action), new NameValue(member), new EnumValue(ThisTiers.Display(required)), new TextValue($"the receiver '{(receiver is null ? "this" : Display(receiver))}'{because}"), new EnumValue(ThisTiers.Display(provided)));
        }
    }

    /// <summary>
    /// A copyable struct owns nothing of its own, so a member that changes it changes the storage it sits in (ownership-v3
    /// Requirement 7.2): a field's is that of its nearest class holder, or of <c>this</c>, across every struct field between,
    /// and a tiered root's is the root's. An untiered local is the caller's own copy, and a computed value a copy no one names.
    /// </summary>
    private static bool Stored(Expression receiver, out Expression? holder)
    {
        var current = OwnershipAnalyzer.Unwrapped(receiver);
        while(current is MemberAccessExpression { Member: FieldResult { Field.Modifiers.IsStatic: false }, Receiver: var next }
            && ThisTiers.IsValueHolder(next.Type))
        {
            current = OwnershipAnalyzer.Unwrapped(next);
        }

        holder = current switch
        {
            MemberAccessExpression { Member: FieldResult { Field: var field }, Receiver: var owner } when OwnedSlots.IsOwned(field, owner.Type) => owner,
            LocalReferenceExpression { Local: var root } when OwnedSlots.IsOwnedValue(root.Type) || ThisTiers.Declared(root) != ThisTier.None => current,
            _ => null,
        };

        return holder is not null || (current is ThisExpression { Type: var self } && OwnedTypes.IsOwnedType(self, OwnedSlots.Clones))
            || (current is FieldReferenceExpression { Field: { Modifiers.IsStatic: false, DeclaringType: { } declaring } } && OwnedTypes.IsOwnedType(declaring, OwnedSlots.Clones));
    }

    private static bool ReportedAsThisTierInsufficient(AnalysisContext context, ThisTiers tiers, Expression at, Expression? receiver)
    {
        var self = ThisTiers.ExtensionReceiver(context.MemberOf(at));
        return context.MemberOf(at) is Method { DeclaredThisTier: { } declared } method && tiers.Inferred(method) > declared
            && (receiver is null || ThisTiers.IsSelf(receiver, self)
                || (context.RootOf(at) is { } root && ThisTiers.ReachesSelf(receiver, self, new LeaseViews(BodyWalker.DescendantsAndSelf(root), LocalOwnership.For(root).IsView))));
    }

    private static IMistType? OwningType(AnalysisContext context, InvocationExpression invocation)
    {
        return context.MemberOf(invocation) switch
        {
            Method { DeclaringType: { } type } => type,
            Method { DeclaringBlock.ResolvedReceiverType: { } type } => type,
            Property { DeclaringType: { } type } => type,
            Indexer { DeclaringType: { } type } => type,
            _ => null,
        };
    }

    private static void JudgeArguments(AnalysisContext context, ThisTiers tiers, Expression call, object? node = null)
    {
        var method = CallArguments.Callee(node ?? call);
        var callee = method ?? (object?)((node ?? call) as IndexExpression)?.Indexer;
        foreach(var pair in CallArguments.WithContext(node ?? call, context.Model.Clones))
        {
            JudgeArgument(context, tiers, call, pair.Argument, pair.Parameter, callee, ForeignMembers.Is(method) && pair.Taken is { IsRef: true, IsReadonly: true } ? method : null);
        }
    }

    private static void JudgeArgument(AnalysisContext context, ThisTiers tiers, Expression call, Expression argument, Parameter parameter, object? callee, Method? foreignRef = null)
    {
        if(PassedByBareRef(argument, parameter.Modifier, context.Model.Clones, context.RootOf(argument), foreignRef is not null) is var (kind, name))
        {
            if(foreignRef is not null)
            {
                context.Report(ProgramAnalysisDiagnostics.OwnedPassedByRefToClr, argument.Node, [argument], new EnumValue(kind), new NameValue(name), new NameValue(parameter.Name), new NameValue(foreignRef.Name));
            }
            else
            {
                context.Report(
                    ProgramAnalysisDiagnostics.OwnedPassedByRef, argument.Node, [argument], new EnumValue(kind), new NameValue(name), new NameValue(parameter.Name),
                    new TextValue(BareRefRemedy(
                        ForeignMembers.Is(callee), kind, FrozenLease(argument, context.Model.Clones, context.RootOf(argument)),
                        OwnedTypes.Unwrapped(parameter.Type) is TypeParameter generic ? $"'{generic.Name}' '{DeclarationTiers.Constraint(argument.Type)}'" : null)));
            }
        }

        JudgeLend(context, tiers, call, argument, parameter);
    }

    internal static string BareRefRemedy(bool foreign, string kind, bool frozen = false, string? constraint = null)
    {
        var lease = kind == "lease";
        if(foreign)
        {
            return lease
                ? "A .NET member's 'ref' parameter cannot take an owned value, and a lease has no location to lend, so write a Mist member that takes the value at the lease's own tier, and call it instead."
                : "A .NET member's 'ref' parameter cannot take an owned value, so write a Mist member that does the same through a 'borrowed ref' parameter, and call it instead.";
        }

        var lend = (lease, frozen) switch
        {
            (true, true) => "lend it as 'frozen'",
            (true, false) => "lend it as 'borrowed' to change it in place or as 'frozen' to read it",
            _ when kind is "owned field" or "slot borrow" => "lend it as 'borrowed' to change it in place or as 'borrowed ref' to let the callee replace it",
            _ => "lend it as 'borrowed' to change it in place or as 'borrowed ref' to let the callee replace it, or pass it to an 'owned' parameter and take the replacement from an 'owned' return",
        };
        var advice = $"{(constraint is null ? "" : $"constrain {constraint} and ")}{lend}.";
        return lease ? $"{(frozen ? "A frozen lease" : "A lease")} has no location to lend, so {advice}" : DeclarationTiers.Capitalised(advice);
    }

    private static bool FrozenLease(Expression argument, CloneDerivation clones, object? root)
    {
        return RefAliases.Of(argument, root).Any(place => place is { Path.IsEmpty: true, Root: LocalReferenceExpression { Local: var local } }
            && DeclarationTiers.Honoured(local, clones) == OwnershipKind.Frozen);
    }

    /// <summary>
    /// Enforces <see cref="ProgramAnalysisDiagnostics.OwnedPassedByRef"/> (ownership-v2 Requirement 9.9) through <see cref="RefAliases"/>.
    /// </summary>
    internal static (string Kind, string Name)? PassedByBareRef(Expression argument, ParameterModifier parameter, CloneDerivation clones, object? root, bool foreignRef = false)
    {
        if(!(BareRef(parameter) || foreignRef) || (clones.Judge(argument.Type).Kind == CloneKind.Unchangeable && !OwnedTypes.IsOwnedValue(argument.Type, clones)))
        {
            return null;
        }

        return RefAliases.Of(argument, root).Select(place => Owned(place, clones)).FirstOrDefault(found => found is not null);
    }

    private static (string Kind, string Name)? Owned(RefAliases.Aliased place, CloneDerivation clones)
    {
        if(!place.Path.IsEmpty)
        {
            var holder = place.Path.Length > 1 ? place.Path[^2].Type : place.Root?.Type;
            return OwnedSlots.IsOwned(place.Path[^1], holder, clones) ? ("owned field", place.Spelled()!) : null;
        }

        return place.Root switch
        {
            LocalReferenceExpression { Local: { IsRef: false } local } when DeclarationTiers.Honoured(local, clones) == OwnershipKind.Owned => ("owned binding", local.Name),
            LocalReferenceExpression { Local: { IsRef: false, Ownership: OwnershipKind.Unrestricted } local } when OwnedTypes.IsOwnedValue(local.Type, clones) => ("owned value", local.Name),
            LocalReferenceExpression { Local: { IsRef: false } lease } when OwnedTypes.IsOwnedValue(lease.Type, clones)
                && DeclarationTiers.Honoured(lease, clones) is OwnershipKind.Borrowed or OwnershipKind.Frozen => ("lease", lease.Name),
            LocalReferenceExpression { Local: { IsRef: true } slot } when OwnedTypes.IsOwnedValue(slot.Type, clones)
                && DeclarationTiers.Honoured(slot, clones) == OwnershipKind.Borrowed => ("slot borrow", slot.Name),
            FieldReferenceExpression { Field: var field } when OwnedSlots.IsOwned(field, field.DeclaringType, clones) => ("owned field", field.Name),
            MemberAccessExpression { Member: FieldResult { Field: var field } } access when OwnedSlots.IsOwned(field, access.Receiver.Type, clones)
                => ("owned field", OwnershipFlow.Spelled(access) ?? field.Name),
            _ => null,
        };
    }

    private static void JudgeLend(AnalysisContext context, ThisTiers tiers, Expression call, Expression argument, Parameter parameter)
    {
        if(SlotBorrowArguments.IsSlotBorrow(parameter, CallArguments.Callee(call) ?? ChainOwner(context, argument)))
        {
            return;
        }

        JudgeAccess(context, tiers, call, argument, ThisTiers.LendTier(parameter), parameter.Name);
    }

    private static Method? ChainOwner(AnalysisContext context, Expression argument)
    {
        return context.MemberOf(argument) is Constructor { ChainedConstructor: { } chained } ? chained : null;
    }

    private static void JudgeAccess(AnalysisContext context, ThisTiers tiers, Expression call, Expression argument, ThisTier required, string target, string targetKind = "parameter")
    {
        var locals = LocalOwnership.For(context.RootOf(call) ?? call);
        if(required == ThisTier.None || !OwnedTypes.IsOwnedType(argument.Type, context.Model.Clones)
            || (ThisTiers.IsValue(argument.Type) && !OwnedSlots.IsOwnedValue(argument.Type)))
        {
            return;
        }

        var leaves = OwnershipAnalyzer.Selected(argument).ToList();
        var judged = leaves.Where(leaf => !HandOuts.RefusedSource(leaf, context.Model.Clones)).ToList();
        if(judged.Count == 0)
        {
            return;
        }

        var given = argument is ThisExpression ? tiers.Provided(argument, context.MemberOf(call), context.RootOf(call))
            : judged.Count == leaves.Count ? locals.Lends(argument) : judged.Min(locals.Lends);

        if(given >= required || ReportedAsThisTierInsufficient(context, tiers, call, argument))
        {
            return;
        }

        if(OwnershipAnalyzer.Selected(argument).OfType<NewExpression>().FirstOrDefault(LocalOwnership.Retains) is { } creation)
        {
            context.Report(
                ProgramAnalysisDiagnostics.LentConstructionNotFresh, creation.Node, [creation],
                new EnumValue(ThisTiers.Display(required)), new NameValue(target), DiagnosticSnapshot.Type(creation.Type));
            return;
        }

        var lender = judged.FirstOrDefault(leaf => locals.Lends(leaf) == given) ?? argument;
        context.Report(
            ProgramAnalysisDiagnostics.IncompatibleLend, argument.Node, [argument],
            new EnumValue(ThisTiers.Display(given)), new NameValue(Lender(lender)), new EnumValue(ThisTiers.Display(required)), new NameValue(target), new EnumValue(targetKind));
    }

    internal static bool BareRef(ParameterModifier parameter)
    {
        return parameter is { IsRef: true, IsReadonly: false, Ownership: OwnershipKind.Unrestricted };
    }

    internal static bool RefusesLend(Expression argument, ThisTier required, LocalOwnership? locals = null)
    {
        return !ThisTiers.IsValue(argument.Type) && (locals is not null ? locals.Provided(argument) < required
            : OwnershipAnalyzer.Selected(argument).OfType<LocalReferenceExpression>().Any(reference => Given(reference.Local) < required));
    }

    internal static bool RefusesReceiver(Expression? receiver, ThisTier required, LocalOwnership? locals = null)
    {
        if(receiver is not null && locals is not null)
        {
            return locals.Provided(receiver) < required;
        }

        return receiver switch
        {
            LocalReferenceExpression { Local: var local } => Given(local) < required,
            FieldReferenceExpression { Field: var field } => !OwnedSlots.IsOwned(field, field.DeclaringType) && required > ThisTier.None,
            _ => false,
        };
    }

    private static ThisTier Given(LocalVariable local)
    {
        return local.Parameter is null && local.Ownership == OwnershipKind.Unrestricted && !local.IsRef
            ? Exclusive(local.Type) ? ThisTier.Owned : ThisTier.None
            : ThisTiers.Declared(local);
    }

    /// <summary>
    /// Linear and affine bindings have one holder, so they lend with owned access despite an unrestricted binding modifier.
    /// </summary>
    private static bool Exclusive(IMistType type)
    {
        return OwnershipAnalyzer.Substructural(type) is SubstructuralDiscipline.Linear or SubstructuralDiscipline.Affine;
    }

    private static string Lender(Expression source)
    {
        return OwnershipAnalyzer.Unwrapped(source) switch
        {
            MemberAccessExpression { Member: FieldResult { Field.Modifiers.IsStatic: true } } access => $"static field '{Path(access)}'",
            MemberAccessExpression { Member: FieldResult } access => $"field '{Path(access)}'",
            MemberAccessExpression { Member: PropertyResult } access => $"property '{Path(access)}'",
            PropertyReferenceExpression property => $"property '{property.Property.Name}'",
            ExtensionPropertyAccessExpression property => $"property '{property.Property.Name}'",
            IndexExpression index => $"element of '{Path(index.Receiver)}'",
            InvocationExpression { Signature: { } method } => $"result of '{method.Name}'",
            InvocationExpression { Receiver: var callee } => OwnershipFlow.Spelled(callee) is { } named ? $"result of '{named}'" : "result of a function value",
            var other => Display(other),
        };
    }

    private static string Path(Expression expression)
    {
        return OwnershipFlow.Spelled(expression) ?? Display(expression);
    }

    private static string Display(Expression receiver)
    {
        return receiver switch
        {
            LocalReferenceExpression local => local.Local.Name,
            FieldReferenceExpression field => field.Field.Name,
            ThisExpression => "this",
            _ => OwnershipFlow.Spelled(receiver) ?? receiver.GetType().Name,
        };
    }
}