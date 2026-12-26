using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal sealed class MemberConditions
{
    private readonly Dictionary<IMistType, IReadOnlyList<TypeParameter>> known = new(ReferenceEqualityComparer.Instance);
    private readonly TypeInterner interner = new();

    public bool Admit(IMistType type, TypeSubstitution closing)
    {
        if(!known.TryGetValue(type, out var conditions))
        {
            conditions = [.. TypeParameterReach.Collect(type).Union(TypeParameterReach.Spelled(type))
                .Select(parameter => parameter is AssociatedType slot ? slot.Receiver : TypeParameterReach.Declared(parameter))
                .Where(parameter => parameter.EnclosingParameter is not null)];
            known.Add(type, conditions);
        }

        return conditions.All(condition => OverloadResolution.AdmitsCondition(condition, closing, interner));
    }

    public IReadOnlySet<Method> Excluded(MemberType? type, TypeSubstitution closing)
    {
        return (type?.MethodsList ?? []).Where(method => method.EnclosingConditions.Exists(condition => !OverloadResolution.AdmitsCondition(condition, closing, interner)))
            .ToHashSet<Method>(ReferenceEqualityComparer.Instance);
    }
}