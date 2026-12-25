using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// Whether a closing meets the <c>where</c> clauses a member states on its declaring type's parameters. A type that
/// mentions such a condition is written only by members the clause guards, and a copy whose closing breaks it omits them.
/// </summary>
internal sealed class MemberConditions
{
    private readonly Dictionary<IMistType, IReadOnlyList<TypeParameter>> known = new(ReferenceEqualityComparer.Instance);

    public bool Admit(IMistType type, TypeSubstitution closing)
    {
        if(!known.TryGetValue(type, out var conditions))
        {
            conditions = [.. TypeParameterReach.Collect(type).Union(TypeParameterReach.Spelled(type))
                .Select(parameter => parameter is AssociatedType slot ? slot.Receiver : TypeParameterReach.Declared(parameter))
                .Where(parameter => parameter.EnclosingParameter is not null)];
            known.Add(type, conditions);
        }

        return conditions.All(condition => OverloadResolution.AdmitsCondition(condition, closing, new()));
    }
}