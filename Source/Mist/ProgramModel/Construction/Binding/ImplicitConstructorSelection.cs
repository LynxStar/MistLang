using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal static class ImplicitConstructorSelection
{
    public static object? Of(ConcreteType? derived)
    {
        if(derived?.BaseType is not { } baseType || Definition(baseType) is not ConcreteType { IsIntrinsic: false } type)
        {
            return null;
        }

        var declared = type.ConstructorsList.FindAll(candidate => !candidate.Modifiers.IsStatic);
        return declared.Count == 0 ? type : CalledWithNothing(declared, derived, baseType);
    }

    public static Constructor? CalledWithNothing(List<Constructor> candidates, MistType from, IMistType? target = null)
    {
        var reachable = candidates.FindAll(candidate => candidate.DeclaringType is not { } declaring
            || MemberAccess.Admits(from, from.Assembly, candidate.Modifiers.Accessibility, declaring));
        var closing = TypeSubstitution.ForReceiver(target as ConstructedType);

        return reachable.Find(candidate => candidate.ParametersList.Count == 0)
            ?? reachable.Find(candidate => candidate.ParametersList is [{ IsFlattened: true } sole] && AbsorbsNothing(closing.Apply(sole.Type, interner: null)));
    }

    private static ConcreteType? Definition(IMistType type)
    {
        return type switch
        {
            ConstructedType constructed => Definition(constructed.Definition),
            TypeAlias { AliasedType: { } aliased } => Definition(aliased),
            RefinedType refined => Definition(refined.BaseType),
            ConcreteType concrete => concrete,
            _ => null,
        };
    }

    /// <summary>
    /// A homogeneous variadic parameter collects an empty array, while a value pack must close to zero elements.
    /// </summary>
    private static bool AbsorbsNothing(IMistType closed)
    {
        return closed switch
        {
            TupleType tuple => tuple.ElementTypes.Count == 0,
            NamedTupleType named => named.ElementTypes.Count == 0,
            _ => true,
        };
    }
}