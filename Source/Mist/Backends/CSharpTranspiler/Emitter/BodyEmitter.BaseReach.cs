using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// A member reached through a closing <see cref="SlotBases"/> answers is reached statically: on the base, by the
/// forwarder <see cref="BaseMembers"/> gives it, or on the type the declaration inherits it from. The receiver is
/// cast there through object, so a struct the receiver holds boxed is reached in its own box rather than a copy. A
/// value entering a place of another type, such as an abstract its class implements, is cast there through object
/// too, since C# converts the base to nothing else. A struct binding is read as a copy everywhere but as the
/// receiver of its own members and where it is lent by location, which is how a struct local behaves.
/// </summary>
internal static partial class BodyEmitter
{
    [ThreadStatic]
    private static HashSet<Expression>? located;

    [ThreadStatic]
    private static Expression? copiedView;

    [ThreadStatic]
    private static object? emitted;

    private static Reach? Based(object node)
    {
        return BaseMembers.Of(node) is { } reach && SlotBases.Has((MemberType)reach.Closing.Definition) ? reach : null;
    }

    private static void EmitReachedCallee(InvocationExpression invocation, MemberAccessExpression callee, Reach reach, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var (arguments, parameters) = ExtensionBlockEmitter.CallTypeArguments(invocation.Method, callee.TypeArguments);
        EmitReachReceiver(callee.Receiver, reach, writer, diagnostics);
        writer.Append(callee.IsConditional ? "?." : ".");
        writer.Append(BaseMembers.Owner(reach) is null
            ? SlotBases.Forwarder((MemberType)reach.Closing.Definition, reach.Member)
            : CalleeName(invocation.Method!.Name, arguments, parameters));
        writer.Append(EmitTypeArguments(arguments, parameters));
    }

    private static void EmitReachedMember(
        MemberAccessExpression access, Reach reach, (IReadOnlyList<IMistType> Arguments, IReadOnlyList<TypeParameter>? Parameters) typeArguments,
        string? memberName, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        EmitReachReceiver(access.Receiver, reach, writer, diagnostics);
        if(BaseMembers.MarkerArgument(reach) is { } marker)
        {
            writer.Append(access.IsConditional ? $"?[{marker}]" : $"[{marker}]");
            return;
        }

        writer.Append(access.IsConditional ? "?." : ".");
        if(BaseMembers.Owner(reach) is not null)
        {
            writer.Append(CalleeName(memberName ?? access.MemberName, typeArguments.Arguments, typeArguments.Parameters));
            writer.Append(EmitTypeArguments(typeArguments.Arguments, typeArguments.Parameters));
            return;
        }

        writer.Append(SlotBases.Forwarder((MemberType)reach.Closing.Definition, reach.Member));
    }

    private static bool CountsByClosing(IndexExpression index)
    {
        return BaseMembers.CountRead(index, index.Receiver) is { Member: PropertyResult count }
            && (ClosingProperties.IsKeyed(count, index.Receiver.Type) || UnsafeReach.Refuses(count.Property, index.Receiver)
                || QualifiedCall.IsConstrainedInCopy(index.Receiver.Type, count.Property) || HiddenSlot.AmongClosings(index) is not null);
    }

    private static void EmitReachedIndex(IndexExpression index, Reach? reach, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var (receiver, _, position) = RenderIndexParts(index, reach, diagnostics);
        if(reach is null && HiddenSlot.AmongClosings(index) is { } closing)
        {
            receiver = $"(({TypeNameEmitter.EmitUnannotated(closing)}){receiver})";
        }

        var marker = reach is null ? OverloadNames.Marker(index.Indexer) is { } own ? OverloadNames.MarkerArgument(own) : null : BaseMembers.MarkerArgument(reach);
        writer.Append($"{receiver}[{(marker is null ? "" : $"{marker}, ")}{position}]");
    }

    private static Func<Expression, string> RenderReached(Expression target, DiagnosticBag diagnostics)
    {
        UnsafeReach.Replay? parts = null;
        return operand =>
        {
            if(target is not IndexExpression { FromEnd: not null } index || (!ReferenceEquals(operand, index.Receiver) && !ReferenceEquals(operand, index.Index)))
            {
                return RenderAt(operand, PostfixPrecedence, diagnostics);
            }

            parts ??= RenderIndexParts(index, reach: null, diagnostics);
            return ReferenceEquals(operand, index.Receiver) ? parts.Receiver : parts.Position!;
        };
    }

    internal static string? ReachedAssignment(AssignmentExpression assignment, DiagnosticBag diagnostics)
    {
        var render = RenderReached(assignment.Target, diagnostics);
        return UnsafeReach.Assignment(assignment, operand => UnsafeReach.IsAbsorbed && ReferenceEquals(operand, assignment.Value) ? entered() : render(operand),
            () => ReplayTarget(assignment.Target, diagnostics), discarded: IsDiscarded(assignment));

        string entered()
        {
            var slot = assignment.Target.Type;
            var value = new CSharpWriter();
            EmitEntering(assignment.Value, assignment.IsCoalescing ? OptionalUnion.InnerType(slot) ?? slot : slot, value, diagnostics);
            return value.ToString();
        }
    }

    private static UnsafeReach.Replay ReplayTarget(Expression target, DiagnosticBag diagnostics)
    {
        if(target is IndexExpression index)
        {
            var parts = RenderIndexParts(index, reach: null, diagnostics, captures: true);
            return index.ParameterType is { } slot ? parts with { Position = UnsafeReach.Entered(slot, parts.Position!) } : parts;
        }

        if(target is not MemberAccessExpression { Receiver: var receiver } || ReplaysWhole(receiver))
        {
            var whole = target is MemberAccessExpression access ? RenderAt(access.Receiver, PostfixPrecedence, diagnostics) : ReceiverSpelling.This;
            return new UnsafeReach.Replay(whole, whole, null);
        }

        var writer = new CSharpWriter();
        var (held, location) = CaptureReceiver(receiver, reach: null, !TypeNameEmitter.IsReferenceKind(receiver.Type), writer, diagnostics);
        using var bound = location;
        return new UnsafeReach.Replay(writer.ToString(), RenderAt(held, PostfixPrecedence, diagnostics), null);
    }

    private static bool ReplaysWhole(Expression receiver)
    {
        return receiver is ThisExpression || IsBoundCallOperand(receiver) || (receiver is LocalReferenceExpression && !TypeNameEmitter.IsReferenceKind(receiver.Type));
    }

    private static UnsafeReach.Replay RenderIndexParts(IndexExpression index, Reach? reach, DiagnosticBag diagnostics, bool captures = false)
    {
        var writer = new CSharpWriter();
        var receiver = index.Receiver;
        var constrained = reach is null ? !TypeNameEmitter.IsReferenceKind(receiver.Type) : BaseMembers.UsesConstraint(receiver.Type, reach);
        var replayed = captures ? ReplaysWhole(receiver) : index.FromEnd is null || UnitHoisting.HoldsPosition(index) || IsBoundCallOperand(receiver)
            || (IsPlainRead(receiver) && (CountedIndexDistance(index) is LiteralExpression || constrained));
        IDisposable? location = null;

        if(replayed)
        {
            EmitReachReceiver(receiver, reach, writer, diagnostics);
        }
        else
        {
            (receiver, location) = CaptureReceiver(receiver, reach, constrained, writer, diagnostics);
        }

        using var bound = location;
        if(!UnitHoisting.HoldsPosition(index) && BaseMembers.CountRead(index, receiver) is { } counted)
        {
            return new UnsafeReach.Replay(writer.ToString(), again(), CountedOffset(index, CountedIndexDistance(index), RenderAt(counted, PostfixPrecedence, diagnostics), diagnostics));
        }

        var position = new CSharpWriter();
        EmitEntering(index.Index, index.ParameterType, position, diagnostics);
        return new UnsafeReach.Replay(writer.ToString(), again(), position.ToString());

        string again()
        {
            return captures ? RenderAt(receiver, PostfixPrecedence, diagnostics) : "";
        }
    }

    private static (Expression Held, IDisposable? Location) CaptureReceiver(
        Expression receiver, Reach? reach, bool constrained, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var captured = TemporaryName();
        var held = new LocalReferenceExpression(receiver.Node, new LocalVariable(captured, receiver.Type));

        // A value type's setter has to reach the receiver's own storage, which a captured copy is not.
        if(constrained && IsReceiverLocation(receiver)
            && ReadonlyStorage.Of(receiver, member: null, FlowGraphs.Shared.Clones) is null)
        {
            var carrier = IndexerLocations.Carrier(TypeNameEmitter.EmitInferable(receiver.Type));
            writer.Append($"{carrier}.Reference(new {carrier}(ref {RenderLocation(receiver, diagnostics)}) is var {captured} ? {captured} : default)");
            return (held, new BoundCallScope(new() { [held] = $"{carrier}.Reference({captured})" }));
        }

        writer.Append("(");
        EmitReachReceiver(receiver, reach, writer, diagnostics);
        writer.Append($" is var {captured} ? {captured} : default)");
        return (held, null);
    }

    private static string CountedPosition(IndexExpression index, DiagnosticBag diagnostics)
    {
        return CountedOffset(index, WrittenDistance(index), RenderCount(index, CountOf(index)!, diagnostics), diagnostics);
    }

    internal static Property? CountOf(IndexExpression index)
    {
        return index.FromEnd is { } counted ? counted.Count
            : index is { Indexer: null, Slice: null } && Indexability.IsIndex(index.Index.Type) && !StorageLocations.HoldsElements(index.Receiver.Type)
                ? Indexability.Count(index.Receiver.Type, scope: null)?.Property
                : null;
    }

    private static string RenderCount(IndexExpression index, Property count, DiagnosticBag diagnostics)
    {
        return (Based(index) is not null || CountsByClosing(index)) && BaseMembers.CountRead(index, index.Receiver) is { } read
            ? RenderAt(read, PostfixPrecedence, diagnostics)
            : $"{RenderElementReceiver(index, diagnostics)}.{IdentifierSpelling.Of(count.Name)}";
    }

    private static string CountedOffset(IndexExpression index, Expression? distance, string count, DiagnosticBag diagnostics)
    {
        if(distance is null || IsBoundCallOperand(index.Index))
        {
            return $"(({TypeNameEmitter.Emit(index.Index.Type)})({RenderAt(index.Index, AssignmentPrecedence, diagnostics)})).GetOffset({count})";
        }

        var subtracted = RenderAt(distance, PostfixPrecedence, diagnostics);
        if(distance is LiteralExpression)
        {
            return $"{count} - {subtracted}";
        }

        var held = TemporaryName();
        return $"({subtracted} is var {held} ? {count} - {held} : default)";
    }

    private static void EmitReachReceiver(Expression receiver, Reach? reach, CSharpWriter writer, DiagnosticBag diagnostics, bool methodGroup = false)
    {
        if(reach is null)
        {
            EmitSubExpression(receiver, PostfixPrecedence, writer, diagnostics);
            return;
        }

        var owner = BaseMembers.Owner(reach);

        if(!methodGroup && BaseMembers.UsesConstraint(receiver.Type, reach))
        {
            EmitSubExpression(receiver, PostfixPrecedence, writer, diagnostics);
            return;
        }

        if(owner is null && receiver is LocalReferenceExpression { Local: var local } && SlotBases.Binds(local) && !SlotBases.Holds(local))
        {
            writer.Append(LocalNames.Of(local));
            return;
        }

        writer.Append($"(({(owner is null ? SlotBases.Spelled(reach.Closing) : TypeNameEmitter.Emit(owner))})(object)");
        EmitBaseReceiver(receiver, writer, diagnostics);
        writer.Append(")");
    }

    private static void EmitBaseReceiver(Expression receiver, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(receiver is LocalReferenceExpression local && SlotBases.Copies(local))
        {
            writer.Append(LocalNames.Of(local.Local));
            return;
        }

        using var element = LocatingElement(receiver);
        EmitSubExpression(receiver, PrefixPrecedence, writer, diagnostics);
    }

    private static bool CopiesElement(IndexExpression element)
    {
        return SlotBases.Answered(element.Type) is { } based && SlotBases.IsCopied(based) && Based(element) is null;
    }

    private static IDisposable? LocatingElement(Expression target)
    {
        if((target is not IndexExpression element || !CopiesElement(element)) && !ViewedStructs.Shares(target) && BoxedTuples.Copied(target) is null)
        {
            return null;
        }

        return Locating(target);
    }

    private static IDisposable? LocatingTupleReceiver(MemberAccessExpression access)
    {
        return BoxedTuples.IsElement(access) && BoxedTuples.Copied(access.Receiver) is not null ? Locating(access.Receiver) : null;
    }

    private static IDisposable? Locating(Expression place)
    {
        located ??= new HashSet<Expression>(ReferenceEqualityComparer.Instance);
        return located.Add(place) ? new LocatedScope(place) : null;
    }

    private static bool EmitTupleCopy(Expression expression, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(IsLocated(expression) || BoxedTuples.Copied(expression) is not { } type)
        {
            return false;
        }

        var read = new CSharpWriter();

        using(Locating(expression))
        {
            EmitDirect(expression, read, diagnostics);
        }

        writer.Append(BoxedTuples.Copy(type, read.ToString(), expression is LocalReferenceExpression ? null : $"ǀt{expression.Node.Span.Start}"));
        return true;
    }

    private static CopiedViewScope? CopyingView(Expression value)
    {
        var place = Unlocated(value);
        return ViewedStructs.Shares(place) && !IsLocated(place) ? new CopiedViewScope(place) : null;
    }

    private static bool EmitViewCopy(Expression expression, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(!ReferenceEquals(copiedView, expression) || IsLocated(expression))
        {
            return false;
        }

        var read = new CSharpWriter();

        using(new CopiedViewScope(null))
        {
            EmitDirect(expression, read, diagnostics);
        }

        writer.Append(ViewedStructs.Copy(read.ToString()));
        return true;
    }

    internal static string LocalRead(LocalReferenceExpression reference)
    {
        if((AsyncOptionalLoanRead(reference) ?? BorrowedCarrierRead(reference)) is { } borrowed)
        {
            return borrowed;
        }

        if(SlotBases.Copies(reference))
        {
            return Copied(reference);
        }

        var name = OptionalStorageName(reference.Local) ?? LocalNames.Of(reference.Local);
        return OptionalLoan(reference) ?? (TaggedOptional.Narrows(reference) ? $"{name}.WithoutVoid()"
            : HoldsValue(reference) ? $"{name}.Value" : LocalSlot(reference.Local));
    }

    /// <summary>
    /// The place a local read names where it is a location, a member's receiver or an indexer's: the local, or for a
    /// narrowed optional of a struct a write can change the value its Nullable holds, in place, since Nullable's Value
    /// is a copy the write would be lost in.
    /// </summary>
    internal static string LocalPlace(LocalReferenceExpression reference)
    {
        if((AsyncOptionalLoanRead(reference) ?? BorrowedCarrierRead(reference)) is { } borrowed)
        {
            return borrowed;
        }

        var name = LocalNames.Of(reference.Local);

        if(SlotBases.Copies(reference) || BoxedTuples.Copied(reference) is not null)
        {
            return name;
        }

        if(!HoldsValue(reference) || !IsWritten(TypeNameEmitter.Closed(reference.Type)) || suspendedOptionals?.IsLoan(reference) == true)
        {
            return LocalRead(reference);
        }

        if(OptionalStorageName(reference.Local) is not { } storage)
        {
            return NullableLocations.Value(name);
        }

        return NullableLocations.StoredValue(storage, LocationCanSuspend(emitted, blockingAwaits),
            suspendedOptionals!.HasLoans(reference.Local), suspendedOptionals.UsesNativeLocation(reference),
            suspendedOptionals.UsesSharedStorage(reference.Local));
    }

    private static bool HoldsValue(LocalReferenceExpression reference)
    {
        return reference.IsNarrowed
            && OptionalUnion.IsOptional(TypeNameEmitter.Closed(reference.Local.Type))
            && TypeNameEmitter.IsValueKind(TypeNameEmitter.Closed(reference.Type));
    }

    private static bool IsWritten(IMistType type)
    {
        return type switch
        {
            StructType structure => !structure.IsReadonly,
            RefinedType refined => IsWritten(refined.BaseType),
            TypeAlias { AliasedType: { } aliased } => IsWritten(aliased),
            ConstructedType constructed => IsWritten(constructed.Definition),
            _ => false,
        };
    }

    private static IDisposable? LocatingValue(Expression receiver)
    {
        return receiver is LocalReferenceExpression reference && HoldsValue(reference)
            && (HasSuspendedStorage(reference.Local) || !LocationCanSuspend(emitted, blockingAwaits))
            ? Locating(receiver)
            : null;
    }

    private static EmittedScope Emitting(object? node)
    {
        var scope = new EmittedScope(emitted);
        emitted = node;
        return scope;
    }

    private sealed class EmittedScope(object? outer) : IDisposable
    {
        public void Dispose()
        {
            emitted = outer;
        }
    }

    private static string Copied(LocalReferenceExpression reference)
    {
        return $"{BoxedLocal(reference)}.{SlotBases.Copy}";
    }

    private static string BoxedLocal(LocalReferenceExpression reference)
    {
        var name = LocalNames.Of(reference.Local);

        if(SlotBases.Binds(reference.Local))
        {
            return SlotBases.Holds(reference.Local) && SlotBases.Answered(reference.Local.Type) is { } held
                ? $"(({SlotBases.Spelled(held)}){name})"
                : name;
        }

        // Cast through object, since a cast from a local spelled dynamic would bind at run time.
        var based = SlotBases.Answered(reference.Type)!;
        var present = OptionalUnion.InnerType(TypeNameEmitter.Closed(reference.Local.Type)) ?? reference.Local.Type;
        return TypeNameEmitter.Emit(present) == SlotBases.Spelled(based)
            ? name
            : $"(({SlotBases.Spelled(based)})(object){name})";
    }

    private static string BoundRead(TypeTestPattern typeTest, string bound)
    {
        return typeTest.Binding is { } binding && SlotBases.Holds(binding) && SlotBases.Answered(typeTest.NarrowedType) is { } based
            ? $"(({SlotBases.Spelled(based)}){bound})"
            : bound;
    }

    private static IDisposable? LocatingThroughBase(Expression argument)
    {
        if(Unlocated(argument) is IndexExpression or MemberAccessExpression)
        {
            return LocatingElement(Unlocated(argument));
        }

        if(Unlocated(argument) is not LocalReferenceExpression top || (!SlotBases.Copies(top) && !ViewedStructs.Shares(top) && BoxedTuples.Copied(top) is null))
        {
            return null;
        }

        return Locating(top);
    }

    internal static Expression Unlocated(Expression expression)
    {
        while(true)
        {
            var next = expression switch
            {
                CloneExpression clone when CloneDemand.IsSkipped(clone) => clone.Source,
                _ => SameValueConversion(expression) ?? Operands.Unwrapped(expression),
            };

            if(ReferenceEquals(next, expression))
            {
                return expression;
            }

            expression = next;
        }
    }

    private sealed class CopiedViewScope : IDisposable
    {
        private readonly Expression? enclosing = copiedView;

        public CopiedViewScope(Expression? place)
        {
            copiedView = place;
        }

        public void Dispose()
        {
            copiedView = enclosing;
        }
    }

    private sealed class LocatedScope(Expression path) : IDisposable
    {
        public void Dispose()
        {
            _ = located?.Remove(path);
        }
    }

    private static bool IsLocated(Expression expression)
    {
        return located?.Contains(expression) == true;
    }

    internal static (string Opening, string Closing)? EnteringBase(IMistType? from, IMistType? slot)
    {
        if(SlotBases.Converting(from, slot) is { } converted)
        {
            return SlotBases.Entering(converted);
        }

        if(slot is not null && Unaliased(TypeNameEmitter.Closed(slot)) is ConstructedType { Definition: StructType definition } view && DynamicOperands.Spells(view)
            && SlotBases.Inherited(from, definition) is { } ancestor)
        {
            return ($"(({TypeNameEmitter.EmitNamed(ancestor)})(", "))");
        }

        if(ClrEnumNumber.Cast(from, slot) is { } number)
        {
            return ($"(({number})", ")");
        }

        if(from is not null && slot is not null && OptionalUnion.InnerType(from) is null && OptionalUnion.InnerType(slot) is { } present)
        {
            return EnteringBase(from, present) is var (opening, closing)
                ? Entered(slot) is { } optional ? ($"(({optional})({opening}", $"{closing}))") : (opening, closing)
                : null;
        }

        if(from is not null && slot is not null && OptionalUnion.InnerType(from) is { } held && OptionalUnion.InnerType(slot) is { } taken
            && EnteringPresent(held, taken) is { } entered)
        {
            return entered;
        }

        if(from is not null && UnionEntry.Arm(from, slot) is { } arm)
        {
            return EnteringBase(from, arm.Constituent) is var (opening, closing) ? ($"{arm.Entry}({opening}", $"{closing})")
                : UnionEntry.CopiesBase(from, arm.Constituent) ? ($"{arm.Entry}(({TypeNameEmitter.Emit(arm.Constituent)})", ")")
                : null;
        }

        return BaseEntering(from, slot) is { } entering ? ($"(({entering})(object)", ")") : UnionCarriers.Entering(from, slot);
    }

    private static (string Opening, string Closing)? EnteringPresent(IMistType held, IMistType taken)
    {
        if(SlotBases.Converting(held, taken) is { Source: { } source } converted)
        {
            var opening = $"(({SlotBases.Spelled(converted.Target)}?)";
            return converted.Slicer is { } slicer ? ($"{opening}(({SlotBases.Spelled(source)}?)(object?)", $")?.{slicer})") : ($"{opening}(object?)", ")");
        }

        return BaseEntering(held, taken) is { } entering ? ($"(({entering}?)(object?)", ")") : null;
    }

    internal static string? BaseEntering(IMistType? from, IMistType? slot)
    {
        return slot is not null && SlotBases.Answered(from) is not null && SlotBases.Answered(slot) is null
            && TypeNameEmitter.Closed(slot) is not TypeParameter
            && (Entered(slot) ?? (SlotBases.Erases(from) ? Viewed(slot) : null)) is { } spelled && spelled != "object"
                ? spelled
                : null;
    }

    private static string? Viewed(IMistType type)
    {
        var spelled = TypeNameEmitter.Emit(type);
        return spelled.Contains(TypeNameEmitter.Dynamic, StringComparison.Ordinal) || OptionalUnion.InnerType(type) is not null ? null : spelled;
    }

    private static string? Entered(IMistType type)
    {
        if(TypeNameEmitter.ContainsUnknown(TypeNameEmitter.Closed(type)))
        {
            return null;
        }

        var spelled = TypeNameEmitter.Emit(type);
        return spelled is "void" or "dynamic" || spelled.Contains("dynamic", StringComparison.Ordinal) || OptionalUnion.IsVoid(type) ? null : spelled;
    }
}