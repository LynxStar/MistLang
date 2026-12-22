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
        return BaseMembers.CountRead(index, index.Receiver) is { Member: PropertyResult count } && ClosingProperties.IsKeyed(count, index.Receiver.Type);
    }

    private static void EmitReachedIndex(IndexExpression index, Reach? reach, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var receiver = index.Receiver;
        var constrained = reach is null ? !TypeNameEmitter.IsReferenceKind(receiver.Type) : BaseMembers.UsesConstraint(receiver.Type, reach);
        var replayed = index.FromEnd is null || UnitHoisting.HoldsPosition(index) || IsBoundCallOperand(receiver)
            || (IsPlainRead(receiver) && (CountedIndexDistance(index) is LiteralExpression || constrained));
        IDisposable? location = null;

        if(replayed)
        {
            EmitReachReceiver(receiver, reach, writer, diagnostics);
        }
        else
        {
            var captured = TemporaryName();
            var held = new LocalReferenceExpression(receiver.Node, new LocalVariable(captured, receiver.Type));

            // A value type's setter has to reach the receiver's own storage, which a captured copy is not.
            if(constrained && IsReceiverLocation(receiver)
                && ReadonlyStorage.Of(receiver, member: null, FlowGraphs.Shared.Clones) is null)
            {
                var carrier = IndexerLocations.Carrier(TypeNameEmitter.EmitInferable(receiver.Type));
                writer.Append($"{carrier}.Reference(new {carrier}(ref {RenderLocation(receiver, diagnostics)}) is var {captured} ? {captured} : default)");
                location = new BoundCallScope(new() { [held] = $"{carrier}.Reference({captured})" });
            }
            else
            {
                writer.Append("(");
                EmitReachReceiver(receiver, reach, writer, diagnostics);
                writer.Append($" is var {captured} ? {captured} : default)");
            }

            receiver = held;
        }

        using var bound = location;
        writer.Append("[");
        if((reach is null ? OverloadNames.Marker(index.Indexer) is { } own ? OverloadNames.MarkerArgument(own) : null : BaseMembers.MarkerArgument(reach)) is { } marker)
        {
            writer.Append($"{marker}, ");
        }

        if(!UnitHoisting.HoldsPosition(index) && BaseMembers.CountRead(index, receiver) is { } counted)
        {
            writer.Append(CountedOffset(index, CountedIndexDistance(index), RenderAt(counted, PostfixPrecedence, diagnostics), diagnostics));
        }
        else
        {
            EmitEntering(index.Index, index.ParameterType, writer, diagnostics);
        }

        writer.Append("]");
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
            : $"{RenderAt(index.Receiver, PostfixPrecedence, diagnostics)}.{IdentifierSpelling.Of(count.Name)}";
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

    /// <summary>
    /// Whether an element read holds a struct boxed as its base, which is read as a copy wherever it is not a location, as
    /// a local holding one is.
    /// </summary>
    private static bool CopiesElement(IndexExpression element)
    {
        return SlotBases.Answered(element.Type) is { } based && SlotBases.IsCopied(based) && Based(element) is null;
    }

    private static IDisposable? LocatingElement(Expression target)
    {
        if((target is not IndexExpression element || !CopiesElement(element)) && BoxedTuples.Copied(target) is null)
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

    /// <summary>The binding a test bound, as its comparisons read it.</summary>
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

        if(Unlocated(argument) is not LocalReferenceExpression top || (!SlotBases.Copies(top) && BoxedTuples.Copied(top) is null))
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

    /// <summary>
    /// How a value of a based place, or a derived struct's closing, enters a place of its base: by the
    /// conversion <see cref="SlotBases"/> decides, through object to a type the base converts to nothing else,
    /// or, entering an optional or a union, to the type present or the constituent it reaches, which C#
    /// converts into the optional or the carrier.
    /// </summary>
    internal static (string Opening, string Closing)? EnteringBase(IMistType? from, IMistType? slot)
    {
        if(SlotBases.Converting(from, slot) is { } converted)
        {
            return SlotBases.Entering(converted);
        }

        if(from is not null && slot is not null && OptionalUnion.InnerType(from) is null && OptionalUnion.InnerType(slot) is { } present)
        {
            return EnteringBase(from, present) is var (opening, closing)
                ? Entered(slot) is { } optional ? ($"(({optional})({opening}", $"{closing}))") : (opening, closing)
                : null;
        }

        if(from is not null && UnionEntry.Arm(from, slot) is { } arm)
        {
            return EnteringBase(from, arm.Constituent) is var (opening, closing) ? ($"{arm.Entry}({opening}", $"{closing})") : null;
        }

        return BaseEntering(from, slot) is { } entering ? ($"(({entering})(object)", ")") : null;
    }

    internal static string? BaseEntering(IMistType? from, IMistType? slot)
    {
        return slot is not null && SlotBases.Answered(from) is not null && SlotBases.Answered(slot) is null
            && Entered(slot) is { } spelled && spelled != "object"
                ? spelled
                : null;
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