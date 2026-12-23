using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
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
        return TypeNameEmitter.IsValueKind(type) && LendingConvention.LocatedStruct(type) && HasLenderSelection(source) && !ContainsAwait(source) && PlanLocation(source).MayHoldSource
            && (!RefStructs.Is(type) || !PrivateLocations(source, acrossAwait: false).Any()) && members.Any(StructWrites.ByMember);
    }

    internal static bool LendsCalledReceiver(InvocationExpression call)
    {
        return call is { Method: { DeclaringBlock: null } method, Receiver: MemberAccessExpression { IsConditional: false, Receiver: var receiver } }
            && LendsInPlace(call) && !call.Arguments.Any(ContainsAwait) && LendsSelectedReceiver(receiver, [method]);
    }

    private static bool LendsInPlace(InvocationExpression call)
    {
        return call.Method is { } method && !AsyncPromotion.EmitsAsync(method) && !OwnedReceivers.Takes(call);
    }

    internal static bool LendsPropertyReceiver(MemberAccessExpression access)
    {
        return access is { IsConditional: false, Member: PropertyResult { Property: { Modifiers.IsStatic: false } property } }
            && LendsSelectedReceiver(access.Receiver, [property]);
    }

    private static bool ResumesSelection(IndexExpression index)
    {
        var source = LocationOperand(index.Receiver);
        return NeedsResumableSelection(source)
            || (!blockingAwaits && !ContainsAwait(source) && !OwnsPatterns(source) && PlanResumablePayload(source, TypeNameEmitter.Closed(source.Type), [index.Index]) is not null);
    }
}