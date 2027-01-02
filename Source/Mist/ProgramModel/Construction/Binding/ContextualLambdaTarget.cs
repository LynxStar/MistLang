using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal static class ContextualLambdaTarget
{
    // Only a lambda's destination may select a union arm; a union value is not callable.
    public static IFunctionType? Of(IMistType? target, TypeInterner interner)
    {
        return LambdaTargets.Of(target ?? ErrorType.Instance, new Facts(interner));
    }

    public static bool HasUnresolvedArm(IMistType? target)
    {
        return LambdaTargets.Unresolved(target, ErrorType.Instance);
    }

    public static IMistType? GeneralUnionArmOf(IMistType? target, TypeInterner interner)
    {
        return LambdaTargets.GeneralArm(target ?? ErrorType.Instance, new Facts(interner));
    }

    public static bool IsGeneralUnion(IMistType? target, TypeInterner interner)
    {
        var facts = new Facts(interner);
        return LambdaTargets.General(facts.Expand(target ?? ErrorType.Instance), facts);
    }

    private sealed class Facts(TypeInterner interner) : ILambdaTargetFacts
    {
        public IMistType Expand(IMistType target)
        {
            return AliasTransparency.Expand(target, interner);
        }

        public IUnionType? Union(IMistType target)
        {
            return target as UnionType;
        }

        public bool Optional(IMistType target)
        {
            return OptionalUnion.IsOptional(target);
        }

        public IFunctionType? Shape(IMistType target)
        {
            return DelegateShape.Of(target);
        }

        public bool Identity(IMistType left, IMistType right)
        {
            return ConversionRelation.IsIdentity(left, right);
        }
    }
}