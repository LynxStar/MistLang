using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    [ThreadStatic]
    private static Dictionary<Expression, string>? boundParts;

    /// <summary>
    /// C#'s own <c>op=</c>, <c>++</c> and <c>--</c>, because C# evaluates their target once, which is the order
    /// compound assignment promises; spelling the long form would read a receiver or an index twice. Where C#
    /// has no compound form -- an operator the backend carries as a method, or a member a conversion reaches
    /// through accessors -- the receiver and index are bound once and the target is read and written through
    /// those bindings, in the same order. A value-typed receiver is the storage itself, so it is not copied.
    /// </summary>
    private static string CompoundAssignment(CompoundAssignmentExpression compound, DiagnosticBag diagnostics)
    {
        if(compound.Value is FlagChangeExpression change)
        {
            return FlagChange(compound, change, diagnostics);
        }

        if(UnitHoisting.CompoundRead(compound.Target) is { } old)
        {
            // Updating the saved value preserves C#'s compound-assignment conversions when the original field is reacquired.
            var updated = CarriedOperator.Applies(compound)
                ? $"{old} = {Operation(compound, old, diagnostics)}"
                : OperatorUpdate(compound, old, diagnostics);
            return WriteSavedCompound(compound.Target, Target(compound, diagnostics), $"({updated})", diagnostics);
        }

        if(UnsafeReach.StoredLater(compound, old => CarriedOperator.Applies(compound) ? Operation(compound, old, diagnostics)
            : $"({TypeNameEmitter.Emit(compound.Target.Type)})({Operation(compound, old, diagnostics)})", diagnostics) is { } stored)
        {
            return stored;
        }

        if(UnsafeReach.Compound(compound, RenderReached(compound.Target, diagnostics), old => Operation(compound, old, diagnostics), () => ReplayTarget(compound.Target, diagnostics)) is { } reached)
        {
            return reached;
        }

        if(MayWriteConstructedContents(compound.Target)
            && ConstructedLocation(compound.Target, RenderLocation(compound.Target, diagnostics), diagnostics) is { } location
            && ConstructedCompound(compound, location, diagnostics) is { } constructed)
        {
            return constructed;
        }

        if(CarriedOperator.Applies(compound) || EnteringTarget(compound) is not null)
        {
            return Carried(compound, diagnostics);
        }

        return OperatorUpdate(compound, Target(compound, diagnostics), diagnostics);
    }

    internal static bool SavesHeldCompoundTarget(Expression expression)
    {
        return expression is CompoundAssignmentExpression { Value: not FlagChangeExpression } compound && PackedComponents.Written(compound.Target, ImplicitReceiver) is null && (ReplaysHeldPatternLocation(compound.Target) || (compound.Target is not IndexExpression && ReplaysLentReceiver(compound)))
            && !OwnedTypes.IsOwnedValue(compound.Target.Type, CloneDemand.Clones ?? FlowGraphs.Shared.Clones)
            && ContainsAwait(compound.Value);
    }

    internal static string EmitHeldCompoundUpdate(CompoundAssignmentExpression compound, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var target = Target(compound, diagnostics);
        var value = TemporaryName();
        writer.WriteLine($"{TypeNameEmitter.EmitInferable(compound.Target.Type)} {value} = {target};");
        using var hoisted = EmitHoisted(compound.Value, writer, diagnostics);
        var update = CarriedOperator.Applies(compound)
            ? $"{value} = {Operation(compound, value, diagnostics)}"
            : OperatorUpdate(compound, value, diagnostics);
        writer.WriteLine($"{update};");
        writer.WriteLine($"{WriteSavedCompound(compound.Target, target, value, diagnostics)};");
        return value;
    }

    private static string WriteSavedCompound(Expression target, string storage, string value, DiagnosticBag diagnostics)
    {
        var write = $"{storage} = {value}";
        return MayWriteConstructedContents(target) && ConstructedLocation(target, RenderLocation(target, diagnostics), diagnostics) is { } location
            ? $"{ConstructionLowering.Runtime()}.State.AfterContentsWrite({write}, ref {location}.Constructed)"
            : write;
    }

    private static string? ConstructedCompound(CompoundAssignmentExpression compound, string location, DiagnosticBag diagnostics)
    {
        var runtime = ConstructionLowering.Runtime();
        if(blockingAwaits || IsFlagChange(compound) || !ContainsAwait(compound.Value))
        {
            var slot = TemporaryName();
            return $"({location} switch {{ var {slot} => {runtime}.State.AfterContentsWrite({update($"{slot}.Value")}, ref {slot}.Constructed) }})";
        }

        var (capture, replayed, storage) = ReplayConstructionLocation(compound.Target, location, diagnostics);
        if(capture is null && !FixedCompoundStorage(compound.Target))
        {
            return null;
        }

        var written = $"{runtime}.State.AfterContentsWrite({update(storage)}, ref {replayed}.Constructed)";
        return capture is null ? written : $"({capture} ? {written} : default)";

        string update(string target)
        {
            return compound.Value is FlagChangeExpression change ? ChangedLocation(change, target, diagnostics)
                : CarriedOperator.Applies(compound) ? CarriedUpdate(compound, target, diagnostics)
                : OperatorUpdate(compound, target, diagnostics);
        }
    }

    private static bool FixedCompoundStorage(Expression target)
    {
        return target switch
        {
            FieldReferenceExpression or LocalReferenceExpression { Local.IsRef: false } or ThisExpression => true,
            MemberAccessExpression { IsConditional: false, Member: FieldResult, Receiver: var receiver } => FixedCompoundStorage(receiver),
            _ => false,
        };
    }

    private static string OperatorUpdate(CompoundAssignmentExpression compound, string target, DiagnosticBag diagnostics, bool updatedLocation = false)
    {
        var symbol = MapBinaryOperator(compound.OperatorKind);

        return compound.IncrementForm switch
        {
            IncrementForm.Postfix when !updatedLocation => target + symbol + symbol,
            IncrementForm.Prefix or IncrementForm.Postfix => symbol + symbol + target,
            _ when EnteringTarget(compound) is not null => $"{target} = {Operation(compound, target, diagnostics)}",
            _ => $"{target} {symbol}= {CompoundValue(compound, diagnostics)}",
        };
    }

    private static (string Opening, string Closing)? EnteringTarget(CompoundAssignmentExpression compound)
    {
        if(SlotPredicates.Entering(CompoundAssignments.LongForm(compound).Value, compound.Target.Type) is { } spelled)
        {
            return spelled;
        }

        if(RespelledOperands.Target(compound) is { } conversion)
        {
            return ($"(({conversion})", ")");
        }

        if(compound is not { Operator.IsSupplied: false, ParameterTypes: [var parameter, ..] } || TypeNameEmitter.TupleSlots(compound.Target.Type) is null)
        {
            return null;
        }

        var bound = TemporaryName();
        return UnionEntry.Decomposed(compound.Target.Type, parameter, bound) is { } entering ? ("(", $" is var {bound} ? {entering} : default)") : null;
    }

    private static string Carried(CompoundAssignmentExpression compound, DiagnosticBag diagnostics)
    {
        if(ReturnsLocation(compound.Target))
        {
            var carrier = IndexerLocations.Carrier(TypeNameEmitter.EmitInferable(compound.Target.Type));
            var boundTarget = TemporaryName();
            var location = $"{carrier}.Reference({boundTarget})";
            var source = Target(compound, diagnostics);
            return $"(new {carrier}(ref {source}) switch {{ var {boundTarget} => {CarriedUpdate(compound, location, diagnostics)} }})";
        }

        var parts = !blockingAwaits && ContainsAwait(compound.Value) && UnitHoisting.WrittenLocation(compound.Target) is null
            ? PartsAcrossAwait(compound.Target)
            : BoundParts(compound.Target);
        return WithBoundParts(compound.Target, [.. parts], diagnostics,
            () => CarriedUpdate(compound, Target(compound, diagnostics), diagnostics));
    }

    private static string WithBoundParts(Expression target, List<Expression> bound, DiagnosticBag diagnostics, Func<string> write)
    {
        // A lone part governs the switch itself, so it binds tighter than one; a tuple element only needs to sit
        // in its parentheses.
        var receiver = ReceiverOf(target);
        var hasLocationCarrier = receiver is not null && CarriesReceiver(receiver) && bound.Contains(receiver);
        var precedence = bound.Count > 1 && !hasLocationCarrier ? AssignmentPrecedence : SwitchPrecedence + 1;
        var parts = new List<(Expression Part, string Rendered, string Name, string Replacement)>();
        foreach(var part in bound)
        {
            var carrier = ReferenceEquals(part, receiver) && CarriesReceiver(part)
                ? IndexerLocations.Carrier(TypeNameEmitter.EmitInferable(part.Type))
                : null;
            var rendered = carrier is null
                ? HeldReceiver(target, part, diagnostics) ?? RenderAt(part, precedence, diagnostics)
                : $"new {carrier}(ref {RenderLocation(part, diagnostics)})";

            var name = TemporaryName();
            parts.Add((part, rendered, name, carrier is null ? name : $"{carrier}.Reference({name})"));
        }

        var enclosing = boundParts;
        boundParts = new Dictionary<Expression, string>(enclosing ?? [], ReferenceEqualityComparer.Instance);

        string written;
        try
        {
            foreach(var (part, _, _, replacement) in parts)
            {
                boundParts[part] = replacement;
            }

            written = write();
        }
        finally
        {
            boundParts = enclosing;
        }

        if(hasLocationCarrier)
        {
            // Each location carrier is a ref struct, so it needs its own binding outside any tuple.
            for(var i = parts.Count - 1; i >= 0; i--)
            {
                written = $"({parts[i].Rendered} switch {{ var {parts[i].Name} => {written} }})";
            }

            return written;
        }

        return parts.Count switch
        {
            0 => written,
            1 => $"({parts[0].Rendered} switch {{ var {parts[0].Name} => {written} }})",
            _ => $"(({string.Join(", ", parts.Select(part => part.Rendered))}) switch {{ ({string.Join(", ", parts.Select(part => "var " + part.Name))}) => {written} }})",
        };
    }

    private static string CarriedUpdate(CompoundAssignmentExpression compound, string target, DiagnosticBag diagnostics)
    {
        if(compound.IncrementForm != IncrementForm.Postfix)
        {
            return $"{target} = {Operation(compound, target, diagnostics)}";
        }

        var old = TemporaryName();
        var parameter = AsyncPromotion.Declaration(compound.Operator!).ParametersList[0];
        var operand = ArgumentKeywords.BorrowsByRef(parameter, compound.Operator) && !SpillsAsTemporary(compound.Target) ? target : old;
        return $"({target} switch {{ var {old} => ({target} = {Operation(compound, operand, diagnostics)}, {old}).Item2 }})";
    }

    internal static bool ReturnsLocation(Expression target)
    {
        return LocationResult(target) is not null;
    }

    internal static MemberModifiers? LocationResult(Expression target)
    {
        return target switch
        {
            InvocationExpression { Signature.Modifiers: { IsRef: true } modifiers } => modifiers,
            PropertyReferenceExpression { Property.Modifiers: { IsRef: true } modifiers } => modifiers,
            MemberAccessExpression { Member: PropertyResult { Property.Modifiers: { IsRef: true } modifiers } } => modifiers,
            IndexExpression { Indexer.Modifiers: { IsRef: true } modifiers } => modifiers,
            MemberAccessExpression { Member: FieldResult { Field.Modifiers: var modifiers } } when UnknownPlaceRelays.IsRelayed(target) => modifiers with { IsRef = true },
            _ => null,
        };
    }

    private static Expression? ReceiverOf(Expression target)
    {
        return target switch
        {
            IndexExpression indexed => indexed.Receiver,
            MemberAccessExpression { IsConditional: false } access => access.Receiver,
            _ => null,
        };
    }

    private static IEnumerable<Expression> BoundParts(Expression target)
    {
        var receiver = ReceiverOf(target);
        if(receiver is not (null or ThisExpression or TypeReferenceExpression)
            && (TypeNameEmitter.IsValueKind(receiver.Type) ? IsReceiverLocation(receiver) : receiver is not LocalReferenceExpression || receiver.Type is not TypeParameter))
        {
            yield return receiver;
        }

        if(receiver is TypeReferenceExpression && target is MemberAccessExpression held
            && HeldTarget(held) is { Owner: var owner } && !StaticHolders.IsBuilding(owner))
        {
            yield return receiver;
        }

        if(target is IndexExpression { Index: not LiteralExpression and var index })
        {
            yield return index;
        }
    }

    // A location carrier is a ref struct, which no await preserves, so what selects the location is bound in its place.
    private static IEnumerable<Expression> PartsAcrossAwait(Expression target)
    {
        var receiver = ReceiverOf(target);
        return BoundParts(target).SelectMany(part => ReferenceEquals(part, receiver) && CarriesReceiver(part)
            ? PartsAcrossAwait(part).Where(selector => selector is not TypeReferenceExpression)
            : [part]);
    }

    private static bool CarriesReceiver(Expression receiver)
    {
        return TypeNameEmitter.IsValueKind(receiver.Type) || (receiver.Type is TypeParameter && IsReceiverLocation(receiver));
    }

    private static bool IsReceiverLocation(Expression receiver)
    {
        return receiver is not LocalReferenceExpression && NotALocation(receiver) is null;
    }

    private static string Target(CompoundAssignmentExpression compound, DiagnosticBag diagnostics)
    {
        using var storing = UnsafeReach.Storing(compound.Target);
        if(LifetimeLowering.LentAt(compound.Target) is not null)
        {
            var writer = new CSharpWriter();
            EmitMarked(compound.Target, writer, diagnostics);
            return writer.ToString();
        }

        if(compound.Target is not LocalReferenceExpression local)
        {
            return RenderAt(compound.Target, PostfixPrecedence, diagnostics);
        }

        var slot = LocalSlot(local.Local);
        return local.Local.Type is TuplePositionType position && TypeNameEmitter.Emit(position) is var held
            && TypeNameEmitter.Emit(local.Type) is var element && held != element
                ? $"{TypeNames.Of("System.Runtime.CompilerServices.Unsafe")}.As<{held}, {element}>(ref {slot})"
                : slot;
    }

    private static string Operation(CompoundAssignmentExpression compound, string old, DiagnosticBag diagnostics)
    {
        if(CarriedOperator.Applies(compound))
        {
            return CarriedOperator.Call(compound, old, diagnostics);
        }

        var (opening, closing) = EnteringTarget(compound) ?? ("", "");
        return $"{opening}{old}{closing} {MapBinaryOperator(compound.OperatorKind)} ({CompoundValue(compound, diagnostics)})";
    }

    private static string CompoundValue(CompoundAssignmentExpression compound, DiagnosticBag diagnostics)
    {
        if(BitwiseOperators.IsShift(compound.OperatorKind))
        {
            return $"((int)({Render(compound.Value, diagnostics)}))";
        }

        var divisor = compound.GuardsRemainder ? TemporaryName() : null;

        return divisor is not null
            ? $"({RenderAt(compound.Value, SwitchPrecedence + 1, diagnostics)} switch {{ -1 => 1, var {divisor} => {divisor} }})"
            : InvariantCulture.Appends(compound)
                ? Concatenated(compound.Value, AssignmentPrecedence, diagnostics)
                : RenderOperand([compound.Target, compound.Value], 1, compound.Operator, compound.ParameterTypes, AssignmentPrecedence, diagnostics);
    }

    private static bool IsDiscarded(Expression change)
    {
        return ReferenceEquals(discardedChange, change) && StatementLead(change).Length == 0;
    }

    private static string StatementLead(Expression expression)
    {
        return expression is ResultIdentityExpression || RuntimeStaticOperation(expression) is not null || RestoresAssociatedResult(expression)
            || (expression is InvocationExpression query && ConstructionLowering.IsWrittenTwice(query))
            || (DiscardedResult.NeedsDiscard(expression) && !LifetimeLowering.Active.EndsAtStatement(expression))
            || (expression is NewExpression && UnitHoisting.Substitution(expression) is not null)
            || (expression is AssignmentExpression { IsCoalescing: false } assignment
                && (MayWriteConstructedContents(assignment.Target)
                    || (assignment.Target is BackingFieldReferenceExpression backing && ConstructionLowering.TracksPropertyStorage(backing.Property))
                    || ConstructionLowering.TracksSetterCall(AsyncAccessors.Member(assignment.Target))
                    || (AsyncAccessors.Member(assignment.Target) is Property property && ConstructionLowering.TracksPropertyStorage(property))))
            || (expression is ReplaceExpression replace
                && (MayWriteConstructedContents(replace.Slot) || (AsyncAccessors.Member(replace.Slot) is Property slot && ConstructionLowering.TracksPropertyStorage(slot)))
                && !LifetimeLowering.Active.EndsAtStatement(replace))
            || (expression is AssignmentExpression or ReplaceExpression && ConstructionLowering.Carries(TypeNameEmitter.Closed(expression.Type))
                && !LifetimeLowering.Active.EndsAtStatement(expression))
            || (expression is CompoundAssignmentExpression compound
                && (MayWriteConstructedContents(compound.Target)
                    || (PackedPath(compound.Target) is { } packed && !UpdatesPackedNatively(compound, packed))
                    || (IsFlagChange(compound) && NotALocation(compound.Target) is not null && !WritesNatively(compound))
                    || ((CarriedOperator.Applies(compound) || EnteringTarget(compound) is not null)
                        && (compound.IncrementForm == IncrementForm.Postfix || ReturnsLocation(compound.Target) || BoundParts(compound.Target).Any()))))
            ? "_ = " : "";
    }

    internal static void EmitPreparedArgument(IReadOnlyList<Expression> arguments, Parameter parameter, IMistType? target,
        string prepared, CSharpWriter writer, DiagnosticBag diagnostics, Method callee)
    {
        var enclosing = boundParts;
        boundParts = new Dictionary<Expression, string>(enclosing ?? [], ReferenceEqualityComparer.Instance)
        {
            [arguments[0]] = prepared,
        };
        try
        {
            EmitFilledArgument(arguments, 0, parameter, target, writer, diagnostics, callee);
        }
        finally
        {
            boundParts = enclosing;
        }
    }

    private static bool BoundPart(Expression expression, CSharpWriter writer)
    {
        if(boundParts is null || !boundParts.TryGetValue(expression, out var name))
        {
            return false;
        }

        writer.Append(name);
        return true;
    }
}