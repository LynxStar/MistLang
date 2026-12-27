using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    /// <summary>
    /// A selection between structs is a C# value unless it is written as a location. Only a member that may write its receiver
    /// needs the location, so any other read keeps the value, which C# can hold in more places.
    /// </summary>
    internal static bool LendsSelectedReceiver(Expression receiver, IEnumerable<object> members)
    {
        var type = TypeNameEmitter.Closed(receiver.Type);
        var source = LocationOperand(receiver);
        return TypeNameEmitter.IsValueKind(type) && LendingConvention.LocatedStruct(type) && SelectsLocation(source) && PlanLocation(source).MayHoldSource
            && (!RefStructs.Is(type) || !PrivateLocations(source, acrossAwait: false).Any()) && members.Any(StructWrites.ByMember);
    }

    internal static bool LendsCalledReceiver(InvocationExpression call)
    {
        return call is { Method: { DeclaringBlock: null } method, Receiver: MemberAccessExpression { IsConditional: false, Receiver: var receiver } }
            && LendsInPlace(call) && !call.Arguments.Any(ContainsAwait) && LendsSelectedReceiver(receiver, [method]);
    }

    internal static bool ResumesCalledSelection(InvocationExpression call)
    {
        return !blockingAwaits && call.Receiver is MemberAccessExpression { IsConditional: false, Receiver: var receiver }
            && LendsInPlace(call) && call.Arguments.Any(ContainsAwait) && LendsCopiedSelection(receiver);
    }

    private static bool LendsCopiedSelection(Expression receiver)
    {
        var type = TypeNameEmitter.Closed(receiver.Type);
        var source = LocationOperand(receiver);
        return TypeNameEmitter.IsValueKind(type) && !LendingConvention.LocatedStruct(type) && !RefStructs.Is(type)
            && source is SwitchExpression or CoalesceExpression && PlanLocation(source).MayHoldSource && !ContainsAwait(source);
    }

    internal static Expression? ReturnedLeaf(Expression selection)
    {
        return Operands.Selected(LocationOperand(selection)).Select(ReturnedRoot).FirstOrDefault(returned => returned is not null);
    }

    private static Expression? ReturnedRoot(Expression location)
    {
        var source = LocationOperand(location);
        return ReturnsLocation(source) ? source
            : source is MemberAccessExpression { IsConditional: false, Member: FieldResult { Field.Modifiers.IsStatic: false }, Receiver: var owner }
                && TypeNameEmitter.IsValueKind(TypeNameEmitter.Closed(owner.Type)) ? ReturnedRoot(owner) : null;
    }

    private static bool LendsInPlace(InvocationExpression call)
    {
        return call.Method is { } method && !AsyncPromotion.EmitsAsync(method) && !OwnedReceivers.Takes(EmissionFlow.Graphs, call);
    }

    private static bool SelectsLocation(Expression source)
    {
        return HasLenderSelection(source) || SelectedStruct(source) is not null;
    }

    private static Expression? SelectedStruct(Expression source)
    {
        return LocationOperand(source) is MemberAccessExpression { IsConditional: false, Member: FieldResult { Field: { Modifiers.IsStatic: false } field }, Receiver: var receiver } access
            && TypeNameEmitter.Closed(receiver.Type) is var owner && TypeNameEmitter.IsValueKind(owner)
            && TypeNameEmitter.Closed(access.Type) is var type && TypeNameEmitter.IsValueKind(type) && LendingConvention.LocatedStruct(type)
            && !(LendingConvention.AllowsPrivateCopy(type) && LendingConvention.AllowsPrivateCopy(owner)) && WritableField(field, access, receiver)
                ? SelectedStruct(receiver) ?? (HasLenderSelection(receiver) ? receiver : null)
                : null;
    }

    internal static bool LendsPropertyReceiver(MemberAccessExpression access)
    {
        return access is { IsConditional: false, Member: PropertyResult { Property: { Modifiers.IsStatic: false } property } }
            && LendsSelectedReceiver(access.Receiver, [property]);
    }

    internal static bool ResumesElementSelection(IndexExpression index)
    {
        var source = LocationOperand(index.Receiver);
        return !blockingAwaits && ContainsAwait(index.Index) && source is SwitchExpression or CoalesceExpression
            && LendingConvention.AllowsPrivateCopy(source.Type) && (!SelectionOwnsScrutinee(source) || YieldsHeldBinding(source))
            && !ReplaysElementReceiver(source, index) && LendsSelectedReceiver(source, StructWrites.Members(index));
    }

    private static bool ReplaysElementReceiver(Expression source, IndexExpression index)
    {
        return !blockingAwaits && !ContainsAwait(source) && !OwnsPatterns(source)
            && PlanResumablePayload(source, TypeNameEmitter.Closed(source.Type), [index.Index]) is not null;
    }

    private static bool ResumesSelection(IndexExpression index)
    {
        var source = LocationOperand(index.Receiver);
        return NeedsResumableSelection(SelectedStruct(source) ?? source) || ReplaysElementReceiver(source, index) || ReplaysSelectedField(index);
    }

    internal static bool ReplaysSelectedField(IndexExpression index)
    {
        var source = LocationOperand(index.Receiver);
        return !blockingAwaits && ContainsAwait(index.Index) && source is MemberAccessExpression { Receiver: var owner } && TypeNameEmitter.IsValueKind(TypeNameEmitter.Closed(owner.Type))
            && !ContainsAwait(source) && !OwnsPatterns(source) && IsSuspendingPlainSelection(source) && LendsSelectedReceiver(source, StructWrites.Members(index));
    }

    private static string RenderSelectedField(Expression field, Expression selected, string location, DiagnosticBag diagnostics)
    {
        using var bound = new BoundCallScope(new Dictionary<Expression, string>(ReferenceEqualityComparer.Instance) { [selected] = location });
        return RenderDirectLocation(field, diagnostics, replayStable: true);
    }
}