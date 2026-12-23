using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// A union read through <c>?.</c>. Mist types the read as the union with <c>void</c>, which has a carrier of its own,
/// and C# types it as the member's carrier made nullable, so the read is converted wherever it enters a slot.
/// </summary>
internal static class NullableCarriers
{
    public static UnionType? Of(Expression value)
    {
        return value switch
        {
            MemberAccessExpression { IsConditional: true } access when TaggedOptional.VoidArm(access.Receiver.Type) is null
                => Selected(access, access.Type, call: null),
            InvocationExpression { Receiver: MemberAccessExpression { IsConditional: true } access } call
                when TaskResult.Dropped(call) is null && !BodyEmitter.NeedsConditionalBranch(call)
                => Selected(access, call.Type, call),
            _ => null,
        };
    }

    private static UnionType? Selected(MemberAccessExpression access, IMistType lifted, InvocationExpression? call)
    {
        if(UnknownUnions.Carrier(lifted) is not { } carrier)
        {
            return null;
        }

        var owner = BodyEmitter.Unaliased(BaseMembers.Present(access)!) as ConstructedType;
        var declared = call?.Method is { } method ? Returned(owner, method, call.ReceiverPath, access.TypeArguments) : access.Member switch
        {
            FieldResult found => TypeSubstitution.ForMember(owner, found, interner: null).Apply(found.Field.Type, interner: null),
            PropertyResult found => TypeSubstitution.ForMember(owner, found, interner: null).Apply(found.Property.Type, interner: null),
            _ => lifted,
        };
        return UnknownUnions.Carrier(declared) ?? carrier;
    }

    private static IMistType Returned(ConstructedType? owner, Method method, IReadOnlyList<ConstructedType> path, IReadOnlyList<IMistType> arguments)
    {
        return TypeSubstitution.ForPath(owner, path, interner: null).Extend(TypeSubstitution.ForMethod(method, arguments)).Apply(method.ReturnType, interner: null);
    }
}