using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static void EmitStoredLocal(LocalDeclarationStatement declaration, CSharpWriter writer, DiagnosticBag diagnostics, bool awaitFollows,
        IEnumerable<Statement>? following = null)
    {
        ShiftedPackElements.Refuse(declaration, diagnostics);
        EmitRefReplays(declaration, writer);
        using var emitting = Emitting(declaration);
        DeclareKeptLocals(declaration, writer);
        using var patterns = EnterStatementPatterns(declaration, writer);
        var local = declaration.Local;
        if(LocalReceiverLambdas.Of(local) is { } receiver && declaration.Initializer is LambdaExpression lambda)
        {
            EmitLocalReceiverLambda(local, lambda, receiver, writer, diagnostics);
        }
        else if(!LocalNames.HasCell(local))
        {
            EmitLocalDeclaration(declaration, writer, diagnostics, awaitFollows, following);
        }
        else
        {
            EmitInitializerCell(declaration, writer, diagnostics);
        }

        EmitRefReplays(declaration, writer, after: true);
    }

    private static void EmitInitializerCell(LocalDeclarationStatement declaration, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var local = declaration.Local;
        var receivers = LifetimeLowering.ScopedInitializerReceivers(declaration);
        if(receivers.Count == 0)
        {
            EvaluateAhead(declaration.Captures, writer, diagnostics);
        }

        var construction = ConstructionLowering.Declare(local, writer);
        writer.WriteLine($"var {LocalNames.Identifier(local)} = new {AsyncLentLocations.CellType(TypeNameEmitter.EmitInferable(local.Type))}();");
        CapturedReceivers.EmitCellBinding(local, writer);
        if(declaration.Initializer is { } value)
        {
            EmitWithInitializerReceivers(declaration.Captures, value, receivers, () =>
                EmitWithPatternOwners(LifetimeLowering.Active.Bound(declaration),
                    () => EmitSequenced(value, $"{LocalNames.Of(local)} = ", writer, diagnostics, slot: local.Type, construction: construction), writer), writer, diagnostics);
        }
    }

    private static string ReleaseLocal(LocalVariable local, bool dropsResult = false, bool absentable = false)
    {
        if(awaitsCleanup && !blockingAwaits && LocalNames.HasCell(local) && DropInsertion.StructDrop(local.Type) is { } drop && AsyncStructReceiver.NeedsCell(drop))
        {
            var call = $"{TypeNameEmitter.Emit(local.Type)}.{IdentifierSpelling.Of(drop.Name)}({LocalNames.Identifier(local)})";
            var result = AsyncPromotion.IsPromoted(drop) ? drop.ReturnType : TaskResult.Of(drop.ReturnType);
            if(result is not null && DropInsertion.Releases(result))
            {
                return $"{DropInsertion.ScopeExitChain($"(await {call})", result)};";
            }

            return $"await {call};";
        }

        if(LifetimeLowering.Active.TaskOf(local) is { } held)
        {
            return TaskReleases.Held(LocalSlot(local), local.Type, held, !AwaitsReleases, dropsResult, absentable, LifetimeLowering.Active.MayHandOn(local));
        }

        return ConstructionLowering.Guard(local, LocalSlot(local), local.Type, blockingAwaits, dropsResult, AwaitsReleases);
    }

    private static void EmitLocalReceiver(Method? callee, bool more, CSharpWriter writer)
    {
        if(StructReceivers.LocalPassing(callee, EnclosingType) is { } pass)
        {
            writer.Append($"{pass} {ReceiverSpelling.This}{(more ? ", " : "")}");
        }
    }

    private static bool EmitLentReceiver(Expression receiver, CSharpWriter writer, DiagnosticBag diagnostics, bool lendSelection, bool awaitFollows)
    {
        if(!MayBeStruct(receiver) || LifetimeLowering.Active.HoldsOperand(Operands.Unwrapped(receiver)))
        {
            return false;
        }

        if(LifetimeLowering.LentAt(receiver) is { } held && UnitHoisting.ReplacementOf(receiver)?.StoredText == held.Temp)
        {
            writer.Append(held.Temp);
            return true;
        }

        if(EmitHeldLocation(receiver, writer, diagnostics))
        {
            return true;
        }

        var source = LocationOperand(receiver);
        var plan = PlanLocation(source);
        if((awaitFollows || !LendsHeldSelection(receiver))
            && !(lendSelection && plan.MayHoldSource && (awaitFollows ? HasLenderSelection(source) : SelectsLocation(source))))
        {
            return false;
        }

        writer.Append("(");
        EmitLocation(source, plan, writer, diagnostics, readOnly: false);
        writer.Append(")");
        return true;
    }

    internal static bool LendsHeldSelection(Expression receiver)
    {
        return MayBeStruct(receiver) && SelectsHeldValue(receiver);
    }

    private static bool MayBeStruct(Expression receiver)
    {
        var type = Requirement.Unrefined(TypeNameEmitter.Closed(receiver.Type));
        return type is TypeParameter || OwnedTypes.IsValue(type);
    }

    internal static bool HoldsReceiverAcrossAwait(Expression receiver, IReadOnlyList<Expression> arguments)
    {
        return !blockingAwaits && MayBeStruct(receiver) && arguments.Any(ContainsAwait) && !LendsHeldSelection(receiver)
            && (NeedsHeldLocation(receiver) || HeldFieldOwner(receiver) is not null || NeedsResumableSelection(SelectedStruct(receiver) ?? receiver));
    }

    internal static bool HoldsElementFieldAcrossAwait(IndexExpression element)
    {
        return !blockingAwaits && MayBeStruct(element.Receiver) && ContainsAwait(element.Index)
            && (HeldFieldOwner(element.Receiver) is not null || HeldSelection(element.Receiver) is not null);
    }

    internal static bool LendsHeldElementReceiver(Expression receiver)
    {
        return LendingConvention.LendsStorage(receiver.Type) && !LifetimeLowering.Active.HoldsOperand(Operands.Unwrapped(receiver))
            && (NeedsHeldLocation(receiver) || SelectsHeldValue(receiver));
    }

    internal static bool LendsElementReceiver(IndexExpression index)
    {
        return LendsHeldElementReceiver(index.Receiver) || ResumesElementSelection(index)
            || (LendsSelectedReceiver(index.Receiver, StructWrites.Members(index)) && (!ContainsAwait(index.Index) || ResumesSelection(index)));
    }

    private static bool EmitLentElementReceiver(IndexExpression index, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var receiver = index.Receiver;
        if(boundParts?.ContainsKey(receiver) == true || !LendsElementReceiver(index))
        {
            return false;
        }

        if(UnitHoisting.ReplacementOf(receiver) is null && EmitHeldLocation(receiver, writer, diagnostics))
        {
            return true;
        }

        writer.Append("(");
        EmitLocation(receiver, writer, diagnostics);
        writer.Append(")");
        return true;
    }

    private static string RenderElementReceiver(IndexExpression index, DiagnosticBag diagnostics)
    {
        var held = new CSharpWriter();
        return EmitLentElementReceiver(index, held, diagnostics) ? held.ToString() : RenderAt(index.Receiver, PostfixPrecedence, diagnostics);
    }

    private static bool SelectsHeldValue(Expression receiver)
    {
        var source = LocationOperand(receiver);
        return HasLenderSelection(source)
            && Operands.Selected(source).SelectMany(leaf => PatternBindings.YieldedOwners(EmissionFlow.Graphs, source, leaf).Prepend(leaf)).Concat(PatternBindings.LentTemporaries(EmissionFlow.Graphs, source))
                .Any(held => LifetimeLowering.LentAt(held) is not null && !LifetimeLowering.Active.HoldsOperand(held));
    }

    internal static Expression? HeldSelection(Expression source)
    {
        return Operands.Unwrapped(source) is MemberAccessExpression { IsConditional: false, Member: FieldResult { Field.Modifiers.IsStatic: false }, Receiver: var receiver }
            && OwnedTypes.IsValue(Requirement.Unrefined(receiver.Type))
                ? LendsHeldSelection(receiver) ? receiver : HeldSelection(receiver)
                : null;
    }

    internal static void EmitLocation(Expression argument, CSharpWriter writer, DiagnosticBag diagnostics, bool readOnly = false)
    {
        using var throughBase = LocatingThroughBase(argument);
        EmitLocation(argument, PlanLocation(argument), writer, diagnostics, readOnly);
    }

    internal static Expression LocationOperand(Expression source)
    {
        while(InnerLocationOperand(source) is { } inner)
        {
            source = inner;
        }

        return source;
    }

    internal static bool LendsFieldStorage(Expression argument)
    {
        var source = LocationOperand(argument);
        return source is FieldReferenceExpression or MemberAccessExpression { Member: FieldResult, IsConditional: false }
            && PlanLocation(source).KindFor(source, readOnly: false) == LocationKind.Direct;
    }

    private static Expression? InnerLocationOperand(Expression source)
    {
        return source is CloneExpression clone && CloneDemand.IsSkipped(clone) ? clone.Source : SameValueConversion(source);
    }

    private static LentLocation PlanArgument(IReadOnlyList<Expression> arguments, int index, IMistType? target)
    {
        var argument = arguments[index];
        var lendsStorage = LendingConvention.LendsStorage(argument.Type)
            || LendingConvention.LendsStorage(TypeNameEmitter.Closed(argument.Type));
        if(target is not null && !SameLocationType(argument.Type, target))
        {
            return new LentLocation(LocationKind.Temporary, false, target);
        }

        return lendsStorage
            ? PlanStorageArgument(LocationOperand(argument), arguments.Skip(index + 1).Any(ContainsAwait))
            : new LentLocation(LocationKind.Temporary, false);
    }

    private static LentLocation PlanStorageArgument(Expression source, bool acrossAwait)
    {
        var location = PlanLocation(source);
        return NeedsPrivateStorage(source, location, acrossAwait)
            || (acrossAwait && location.Kind == LocationKind.SelectedField && !NeedsResumableSelection(SelectedStruct(source)!))
            ? new LentLocation(LocationKind.Temporary, false)
            : location;
    }

    internal static bool NeedsLocationPreparation(Expression argument, bool acrossAwait)
    {
        var source = LocationOperand(argument);
        return (acrossAwait && (NeedsHeldLocation(argument) || NeedsHeldLocation(source) || HeldFieldOwner(source) is not null
                || HeldSelection(source) is not null || NeedsResumableSelection(source)))
            || (acrossAwait && SelectedStruct(source) is { } selected && NeedsResumableSelection(selected))
            || NeedsPrivateStorage(source, PlanLocation(source), acrossAwait);
    }

    internal static bool NeedsResumableSelection(Expression argument)
    {
        var source = LocationOperand(argument);
        return !blockingAwaits && source is CoalesceExpression or SwitchExpression
            && !LendingConvention.AllowsPrivateCopy(source.Type) && (!SelectionOwnsScrutinee(source) || YieldsHeldBinding(source));
    }

    /// <summary>
    /// An arm's owning binding that the statement holds outlives the switch, so the selection can be
    /// resumed by tag as long as no other leaf reaches into storage the switch itself releases.
    /// </summary>
    private static bool YieldsHeldBinding(Expression source)
    {
        var leaves = Operands.Selected(source).ToList();
        if(!leaves.Exists(leaf => leaf is LocalReferenceExpression && NeedsHeldLocation(leaf)))
        {
            return false;
        }

        var bindings = BodyWalker.DescendantsAndSelf(source).OfType<Pattern>().Select(pattern => pattern.Binding).OfType<LocalVariable>()
            .ToHashSet(ReferenceEqualityComparer.Instance);
        return leaves.TrueForAll(leaf => NeedsHeldLocation(leaf)
            || !BodyWalker.DescendantsAndSelf(leaf).OfType<LocalReferenceExpression>().Any(read => bindings.Contains(read.Local)));
    }

    private static bool SelectionOwnsScrutinee(Expression source)
    {
        return LocationOperand(source) switch
        {
            SwitchExpression choice => SwitchHoldsScrutinee(choice) || choice.Arms.Any(arm => LifetimeLowering.Active.Bound(arm).Count > 0)
                || PackTuplePatterns.Reached(choice).Any(arm => SelectionOwnsScrutinee(arm.Result)),
            CoalesceExpression coalesce => SelectionOwnsScrutinee(coalesce.Left) || SelectionOwnsScrutinee(coalesce.Right),
            _ => false,
        };
    }

    private static bool NeedsPrivateStorage(Expression source, LentLocation location, bool acrossAwait)
    {
        if(!LendingConvention.AllowsPrivateCopy(source.Type))
        {
            return false;
        }

        if(!acrossAwait)
        {
            return SuspendsWithPayload(source);
        }

        if(CanReplayLocalLocation(source))
        {
            return false;
        }

        return location.KindFor(source, readOnly: false) switch
        {
            LocationKind.Temporary => false,
            LocationKind.Direct => source is LocalReferenceExpression { IsNarrowed: true }
                || LenderStorage.Of(source) is null or { RequiresSelection: false, Place.Root: LocalVariable { IsRef: true } },
            _ => true,
        };
    }

    private static bool SuspendsWithPayload(Expression expression)
    {
        return LocationOperand(expression) switch
        {
            SwitchExpression choice => PackTuplePatterns.Reached(choice).Any(arm => SuspendsWithPayload(arm.Result)),
            CoalesceExpression coalesce when ReachedField(coalesce, readOnly: false) is { } field =>
                HoldsValuePayload(field.Receiver) ? ContainsAwait(coalesce.Right) : SuspendsWithPayload(coalesce.Right),
            CoalesceExpression coalesce => ContainsAwait(coalesce.Right) || SuspendsWithPayload(coalesce.Left),
            _ => false,
        };
    }

    private static LentLocation PlanLocation(Expression source, IMistType? target = null)
    {
        source = LocationOperand(source);
        var (kind, mayHoldSource) = source switch
        {
            SwitchExpression selection => (LocationKind.Switch, PackTuplePatterns.Reached(selection)
                .Any(arm => PlanLocation(arm.Result, selection.Type).MayHoldSource)),
            CoalesceExpression coalesce => (LocationKind.Coalesce, CoalesceMayHoldSource(coalesce)),
            MemberAccessExpression { Receiver: var owner } when SelectedStruct(source) is { } selected
                && (PlanLocation(selected).MayHoldSource || SelectsHeldValue(selected)) => (LocationKind.SelectedField, PlanLocation(owner).MayHoldSource),
            MemberAccessExpression { IsConditional: false } access when SelectedField(access) is not null
                => (LocationKind.FieldProjection, MaySelectLender(access.Receiver)),
            AssignmentExpression { IsCoalescing: false } assignment
                when IsDirectLocation(assignment.Target) && SameLocationType(assignment.Target.Type, assignment.Type)
                => (LocationKind.Assignment, true),
            CompoundAssignmentExpression compound
                when IsDirectLocation(compound.Target) && SameLocationType(compound.Target.Type, compound.Type)
                => (LocationKind.CompoundAssignment, true),
            LocalReferenceExpression when NeedsHeldLocation(source) => (LocationKind.Temporary, false),
            _ when IsDirectLocation(source) => (LocationKind.Direct, true),
            _ => (LocationKind.Temporary, false),
        };

        return new LentLocation(kind, mayHoldSource && (target is null || SameLocationType(source.Type, target)));
    }

    private static bool CoalesceMayHoldSource(CoalesceExpression coalesce)
    {
        var left = Requirement.Unrefined(TypeNameEmitter.Closed(coalesce.Left.Type));
        var result = Requirement.Unrefined(TypeNameEmitter.Closed(coalesce.Type));
        var present = OptionalUnion.IsOptional(result) ? left : OptionalUnion.InnerType(left);
        return ReachedField(coalesce, readOnly: true) is not null
            || (present is not null && SameLocationType(present, result) && PlanLocation(coalesce.Left, left).MayHoldSource)
            || PlanLocation(coalesce.Right, result).MayHoldSource;
    }

    internal static bool SameLocationType(IMistType left, IMistType right)
    {
        return ReferenceEquals(left, right) || TypeNameEmitter.Emit(left) == TypeNameEmitter.Emit(right);
    }

    internal static Expression? SameValueConversion(Expression source)
    {
        return source is ImplicitConversionExpression { Operator: null } or CastExpression { Operator: null } or AsExpression
            && Operands.Unwrapped(source) is var inner
            && !ReferenceEquals(inner, source)
            && TypeNameEmitter.EmitInferable(inner.Type) == TypeNameEmitter.EmitInferable(source.Type)
                ? inner
                : null;
    }

    private static bool IsHeld(Expression source)
    {
        return Operands.Selected(source).ToList() is { Count: > 0 } leaves
            && leaves.TrueForAll(leaf => LifetimeLowering.LentAt(leaf) is not null);
    }

    private static bool IsDirectLocation(Expression source)
    {
        return source switch
        {
            MemberAccessExpression { IsConditional: true }
                or InvocationExpression { Receiver: MemberAccessExpression { IsConditional: true } } => false,
            ImplicitConversionExpression { Operator: null } or CastExpression { Operator: null } or AsExpression
                => SameValueConversion(source) is { } inner && IsDirectLocation(inner),
            _ when LenderStorage.Of(source) is not null => true,
            MemberAccessExpression { Member: FieldResult { Field.Modifiers.IsStatic: false }, Receiver: var receiver }
                when OwnedTypes.IsValue(Requirement.Unrefined(receiver.Type)) => HeldFieldOwner(source) is not null || HeldSelection(source) is not null || IsDirectLocation(receiver),
            ResultPropagationExpression propagation => ResultPayloads.HasLocation(propagation),
            _ => NotALocation(source) is null && !LentCopies.Fresh(source, EmissionFlow.Graphs.Clones),
        };
    }

    private static void EmitLocation(Expression argument, LentLocation location, CSharpWriter writer, DiagnosticBag diagnostics, bool readOnly)
    {
        if(location.TemporaryType is { } target)
        {
            EmitTemporaryLocation(argument, writer, diagnostics, target: target);
            return;
        }

        if(location.Kind != LocationKind.Temporary && BoundPart(argument, writer))
        {
            return;
        }

        if(UnitHoisting.ReplacementOf(argument) is { } replacement)
        {
            writer.Append(replacement.IsLocation ? replacement.Location : RenderTemporaryLocation(argument, replacement.Value, diagnostics));
            return;
        }

        if(InnerLocationOperand(argument) is { } operand)
        {
            EmitLocation(operand, location, writer, diagnostics, readOnly);
            return;
        }

        switch(location.KindFor(argument, readOnly))
        {
            case LocationKind.Switch:
                if(!EmitAdaptedSelectionLocation(argument, writer, diagnostics, readOnly))
                {
                    EmitSwitchLocation((SwitchExpression)argument, writer, diagnostics, readOnly);
                }

                break;
            case LocationKind.Coalesce:
                if(!EmitAdaptedSelectionLocation(argument, writer, diagnostics, readOnly))
                {
                    EmitCoalescedLocation((CoalesceExpression)argument, writer, diagnostics, readOnly);
                }

                break;
            case LocationKind.FieldProjection:
                if(PlanLender(argument, stack: true) is LenderPlan.FieldProjection field)
                {
                    EmitProjectedFieldLocation(field, readOnly, writer, diagnostics);
                }
                else
                {
                    EmitTemporaryLocation(argument, writer, diagnostics);
                }

                break;
            case LocationKind.SelectedField:
                var selected = SelectedStruct(argument)!;
                var chosen = new CSharpWriter();
                EmitLocation(selected, chosen, diagnostics, readOnly);
                writer.Append(RenderSelectedField(argument, selected, $"({chosen})", diagnostics));
                break;
            case LocationKind.Assignment:
                EmitAssignedLocation((AssignmentExpression)argument, writer, diagnostics);
                break;
            case LocationKind.CompoundAssignment:
                EmitCompoundLocation((CompoundAssignmentExpression)argument, writer, diagnostics);
                break;
            case LocationKind.Direct when argument is LocalReferenceExpression local && BorrowedCarrierLocation(local, readOnly) is { } borrowed:
                writer.Append(borrowed);
                break;
            case LocationKind.Direct when argument is LocalReferenceExpression { IsNarrowed: true } narrowed:
                if(StoredLocations.Of(LocalNames.Of(narrowed.Local), narrowed.Local.Type, narrowed.Type, narrowed: true) is { } payload)
                {
                    LifetimeLowering.RequireRuntime();
                    writer.Append(payload);
                }
                else
                {
                    EmitTemporaryLocation(argument, writer, diagnostics);
                }

                break;
            case LocationKind.Direct when ReturnedLoanCall(argument) is { } call:
                EmitReturnedLoan(call, writer, diagnostics);
                writer.Append(".ReadonlyNative");
                break;
            case LocationKind.Direct when HandedMarks(Operands.Unwrapped(argument)) is { Count: > 0 } marks:
                var (handed, passing) = readOnly ? ("HandedIn", "in") : ("HandedRef", "ref");
                writer.Append(string.Concat(marks.Select(_ => $"{TypeNames.Of("MistOwnership")}.{handed}({passing} ")));
                EmitUnmarked(Operands.Unwrapped(argument), writer, diagnostics);
                LifetimeLowering.Close(marks, writer);
                break;
            case LocationKind.Direct when ConvertsAlongPath(Operands.Unwrapped(argument)):
                writer.Append(RenderDirectLocation(argument, diagnostics));
                break;
            case LocationKind.Direct:
                EmitExpression(Operands.Unwrapped(argument), writer, diagnostics);
                break;
            case LocationKind.Temporary:
                EmitTemporaryLocation(argument, writer, diagnostics);
                break;
        }
    }

    private static IReadOnlyList<(string Flag, bool Owned, string? Receiver)> HandedMarks(Expression location)
    {
        var marks = LifetimeLowering.MarksAfter(location);
        return marks.All(mark => mark is { Owned: false, Receiver: null }) ? marks : [];
    }

    internal static IEnumerable<Expression> PrivateLocations(Expression argument, bool acrossAwait)
    {
        var source = LocationOperand(argument);
        return PlanStorageArgument(source, acrossAwait).KindFor(source, readOnly: false) switch
        {
            LocationKind.Temporary => [source],
            LocationKind.Switch when source is SwitchExpression choice => PackTuplePatterns.Reached(choice)
                .SelectMany(arm => PrivateLocations(arm.Result, acrossAwait: false)),
            LocationKind.Coalesce when source is CoalesceExpression coalesce =>
                ReachedField(coalesce, readOnly: false) is null
                    ? PrivateLocations(coalesce.Left, acrossAwait: false).Concat(PrivateLocations(coalesce.Right, acrossAwait: false))
                    : PrivateLocations(coalesce.Right, acrossAwait: false),
            _ => [],
        };
    }

    internal static bool SpillsAsTemporary(Expression argument, bool acrossAwait = false)
    {
        if(!LendingConvention.LendsStorage(argument.Type))
        {
            return true;
        }

        var source = LocationOperand(argument);
        return !NeedsHeldLocation(source)
            && PlanStorageArgument(source, acrossAwait).KindFor(source, readOnly: false) == LocationKind.Temporary;
    }

    private static bool NeedsHeldLocation(Expression value)
    {
        return LendingConvention.LendsStorage(value.Type) && LifetimeLowering.LentAt(value) is not null;
    }

    private static Expression? HeldFieldOwner(Expression source)
    {
        return Operands.Unwrapped(source) is MemberAccessExpression { IsConditional: false, Member: FieldResult { Field.Modifiers.IsStatic: false }, Receiver: var receiver }
            && OwnedTypes.IsValue(Requirement.Unrefined(receiver.Type))
                ? LifetimeLowering.LentAt(receiver) is not null ? receiver : HeldFieldOwner(receiver)
                : null;
    }

    internal static bool NeedsWritableTemporary(Expression argument)
    {
        return ReadonlyStorage.Of(argument, constructing, EmissionFlow.Graphs.Clones) is not null
            || (ReceiverSpelling.IsReadonly && LenderStorage.Of(argument) is { RequiresSelection: false, Place.Root: var root }
                && ReferenceEquals(root, BodyView.ThisRoot))
            || (argument is IndexExpression { Receiver.Type: ConstructedType { Definition.FullyQualifiedName: var name } }
                && name == WellKnownTypes.ReadOnlySpan.FullyQualifiedName)
            || (argument is FieldReferenceExpression or MemberAccessExpression
                && LenderStorage.Of(argument, WritableField) is null && LenderStorage.Of(argument) is not null);
    }

    private static string RenderDirectLocation(Expression source, DiagnosticBag diagnostics, bool replayStable = false)
    {
        var held = new CSharpWriter();
        if(BoundPart(source, held) || EmitHeldLocation(source, held, diagnostics))
        {
            return held.ToString();
        }

        var location = Operands.Unwrapped(source);
        if(replayStable && location is LocalReferenceExpression && AsyncLenderLocation(location) is { } lender)
        {
            return lender;
        }

        if(location is MemberAccessExpression { IsConditional: false, Member: FieldResult { Field.Modifiers.IsStatic: false }, Receiver: var receiver } access
            && OwnedTypes.IsValue(Requirement.Unrefined(receiver.Type)) && (replayStable || ConvertsAlongPath(receiver)))
        {
            var reached = UnsafeReach.Access(access, () => RenderDirectLocation(receiver, diagnostics, replayStable));
            return reached ?? $"{RenderDirectLocation(receiver, diagnostics, replayStable)}.{IdentifierSpelling.Of(TupleMemberNames.For(access))}";
        }

        return Render(location, diagnostics);
    }

    private static bool ConvertsAlongPath(Expression location)
    {
        var inner = Operands.Unwrapped(location);
        return !ReferenceEquals(inner, location)
            || (inner is MemberAccessExpression { Member: FieldResult { Field.Modifiers.IsStatic: false }, Receiver: var receiver }
                && OwnedTypes.IsValue(Requirement.Unrefined(receiver.Type)) && ConvertsAlongPath(receiver));
    }

    private enum LocationKind
    {
        Temporary,
        Direct,
        Switch,
        Coalesce,
        FieldProjection,
        SelectedField,
        Assignment,
        CompoundAssignment,
    }

    private readonly record struct LentLocation(LocationKind Kind, bool MayHoldSource, IMistType? TemporaryType = null)
    {
        public LocationKind KindFor(Expression argument, bool readOnly)
        {
            return Kind == LocationKind.Direct && !readOnly && NeedsWritableTemporary(argument) ? LocationKind.Temporary : Kind;
        }
    }

    internal static string RenderTemporaryLocation(Expression value, string rendered, DiagnosticBag diagnostics)
    {
        var writer = new CSharpWriter();
        EmitTemporaryLocation(value, writer, diagnostics, rendered);
        return writer.ToString();
    }

    private static void EmitTemporaryLocation(Expression value, CSharpWriter writer, DiagnosticBag diagnostics,
        string? rendered = null, IMistType? target = null)
    {
        if(target is null && NeedsHeldLocation(value) && EmitHeldLocation(value, writer, diagnostics, rendered))
        {
            return;
        }

        // C# can retain an array across a later argument's await and reacquire its element, unlike a ref returned by a helper.
        writer.Append($"(new {TypeNameEmitter.EmitInferable(target ?? value.Type)}[] {{ ");
        if(target is not null)
        {
            EmitCoerced(value, target, writer, diagnostics);
        }
        else if(CloneDemand.PrivateCopy(value) is { } copy)
        {
            writer.Append(RenderPrivateCopy(value, copy, diagnostics, rendered));
        }
        else if(rendered is not null)
        {
            writer.Append(rendered);
        }
        else
        {
            EmitExpression(value, writer, diagnostics);
        }

        writer.Append(" })[0]");
    }

    private static string RenderPrivateCopy(Expression source, OwnedCopy copy, DiagnosticBag diagnostics, string? rendered = null)
    {
        var read = rendered ?? RenderAt(source, PostfixPrecedence, diagnostics);
        return StructCopyEmitter.Copy(read, copy, CloneDemand.Clones!, ref temporaries);
    }

    private static void EmitAssignedLocation(AssignmentExpression assignment, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        LifetimeLowering.RequireRuntime();
        writer.Append($"{TypeNames.Of("MistOwnership")}.Lent(ref ");
        writer.Append(RenderLocation(assignment.Target, diagnostics));
        writer.Append(", ");
        EmitEntering(assignment.Value, assignment.Target.Type, writer, diagnostics);

        if(LifetimeLowering.MarksAfter(assignment) is [{ Flag: var flag, Owned: true }])
        {
            writer.Append($", ref {flag}");
        }

        writer.Append(")");
    }

    private static void EmitCompoundLocation(CompoundAssignmentExpression compound, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        LifetimeLowering.RequireRuntime();
        var type = TypeNameEmitter.EmitInferable(compound.Type);
        var slot = RenderLocation(compound.Target, diagnostics);
        writer.Append("(");
        if(compound.Target is not LocalReferenceExpression)
        {
            var carrier = IndexerLocations.Carrier(type);
            var bound = TemporaryName();
            writer.Append($"new {carrier}(ref {slot}) is var {bound} && ");
            slot = $"{carrier}.Reference({bound})";
        }

        var marks = LifetimeLowering.MarksAfter(compound);
        writer.Append("(");
        LifetimeLowering.Open(marks, writer);
        writer.Append(CarriedOperator.Applies(compound)
            ? $"{slot} = {Operation(compound, slot, diagnostics)}"
            : OperatorUpdate(compound, slot, diagnostics, updatedLocation: true));
        LifetimeLowering.Close(marks, writer);
        writer.Append($") is var _ ? ref {slot} : ref {TypeNames.Of("MistOwnership")}.NoMatchingLocation<{type}>())");
    }

    private static bool EmitHeldLocation(Expression value, CSharpWriter writer, DiagnosticBag diagnostics, string? rendered = null)
    {
        if(LifetimeLowering.LentAt(value) is not var (temp, flag))
        {
            return false;
        }

        LifetimeLowering.RequireRuntime();
        writer.Append($"{TypeNames.Of("MistOwnership")}.Lent(ref {temp}, ");
        EmitLentValue(value, temp, writer, diagnostics, rendered);
        writer.Append($", ref {flag})");
        return true;
    }

    private static void EmitLentValue(Expression value, string temp, CSharpWriter writer, DiagnosticBag diagnostics, string? rendered)
    {
        if(rendered is null)
        {
            EmitHeldValue(value, temp, writer, diagnostics);
        }
        else
        {
            var marks = LifetimeLowering.MarksAfter(value);
            LifetimeLowering.Open(marks, writer);
            writer.Append(rendered);
            LifetimeLowering.Close(marks, writer);
        }
    }

    internal static bool ClonesLentArgument(Expression argument, Parameter parameter)
    {
        return LentCopies.ClonesArgument(parameter, argument, CloneDemand.Clones ?? EmissionFlow.Graphs.Clones);
    }

    private static bool EmitClonedArgument(Expression argument, Parameter? parameter, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(parameter is null || !ClonesLentArgument(argument, parameter))
        {
            return false;
        }

        writer.Append(RenderAt(argument, PostfixPrecedence, diagnostics));
        writer.Append(".Clone()");
        return true;
    }

    private static string LentOperand(CastOperator? conversion, Expression operand, DiagnosticBag diagnostics)
    {
        if(conversion is null || CloneDemand.Clones is not { } clones || !LentCopies.ClonesOperand(conversion.SourceParameter, operand, clones))
        {
            return conversion is not null && DynamicOperands.TypeInGeneric(operand) is { } typed
                ? $"({typed}){RenderAt(operand, PrefixPrecedence, diagnostics)}" : Render(operand, diagnostics);
        }

        var counter = 0;
        return StructCopyEmitter.Copy(RenderAt(operand, PostfixPrecedence, diagnostics), OwnedStructCopies.Of(operand.Type, clones), clones, ref counter);
    }
}