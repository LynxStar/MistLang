using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// A dependent parameter read through a value of a carrier-routed type, <c>ring.Capacity</c>. The carrier
/// keeps the value in the closing rather than in the object, so the read is the closing's static
/// projection, which is what the same name reads through the type; the receiver is evaluated for its
/// effects and nothing more. Array and the spans are not this: the CLR object holds their length.
/// </summary>
internal static class InstanceSlotReads
{
    public static (ConstructedType Closing, TypeParameter Slot)? Through(MemberAccessExpression access)
    {
        return access.Receiver is TypeReferenceExpression ? null : Through(access.Member, access.Receiver.Type, access.IsConditional);
    }

    public static (ConstructedType Closing, TypeParameter Slot)? Through(PropertyPattern pattern, PropertySubpattern subpattern)
    {
        return subpattern.IsMemberFailed ? null : Through(subpattern.Member, pattern.NarrowedType, isConditional: false);
    }

    public static IEnumerable<(ConstructedType Closing, TypeParameter Slot)> Of(object node)
    {
        return node switch
        {
            MemberAccessExpression access when Through(access) is { } read => [read],
            PropertyPattern pattern => pattern.Subpatterns.Select(subpattern => Through(pattern, subpattern)).OfType<(ConstructedType, TypeParameter)>(),
            _ => [],
        };
    }

    private static (ConstructedType Closing, TypeParameter Slot)? Through(LookupResult? member, IMistType held, bool isConditional)
    {
        if(member is not TypeResult found || InstanceSlotRead.Parameter(found) is not { } slot)
        {
            return null;
        }

        var unaliased = held is TypeAlias { AliasedType: { } aliased } ? aliased : held;
        var present = isConditional && OptionalUnion.InnerType(unaliased) is { } inner ? inner : unaliased;
        var receiver = (present is RefinedType refined ? refined.BaseType : present) as ConstructedType;

        return InstanceSlotRead.Closing(found, receiver, interner: null) is { Definition: MemberType { Modifiers.IsIntrinsic: false } } closing
            && !LengthErasure.IsLengthIndexed(closing)
                ? (closing, slot)
                : null;
    }

    public static bool IsPlainRead(Expression receiver)
    {
        return receiver is LocalReferenceExpression or FieldReferenceExpression or ThisExpression;
    }
}