using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal sealed class MemberConditions
{
    private readonly Dictionary<IMistType, IReadOnlyList<TypeParameter>> known = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<MemberType, IReadOnlyList<TypeParameter>> declared = new(ReferenceEqualityComparer.Instance);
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

        return conditions.All(condition => OverloadResolution.AdmitsCondition(condition, closing, interner, clones: EmissionFlow.Graphs.Clones));
    }

    public IReadOnlySet<Method> Excluded(MemberType? type, TypeSubstitution closing)
    {
        return (type?.MethodsList ?? []).Where(method => method.EnclosingConditions.Exists(condition => !OverloadResolution.AdmitsCondition(condition, closing, interner, clones: EmissionFlow.Graphs.Clones)))
            .ToHashSet<Method>(ReferenceEqualityComparer.Instance);
    }

    public string State(MemberType type, TypeSubstitution closing)
    {
        if(!declared.TryGetValue(type, out var conditions))
        {
            conditions = [.. type.MethodsList.SelectMany(method => method.EnclosingConditions).Distinct()];
            declared.Add(type, conditions);
        }

        if(conditions.Count == 0)
        {
            return string.Empty;
        }

        var admitted = string.Concat(conditions.Select(condition => OverloadResolution.AdmitsCondition(condition, closing, interner, clones: EmissionFlow.Graphs.Clones) ? '1' : '0'));
        // A forwarded argument can change a later guard without changing the guards on the current closing.
        var shapes = TypeParameterReach.Around(type).Select(parameter => closing.Bindings.TryGetValue(parameter, out var argument) ? ArgumentShape(argument) : string.Empty);
        return $"/{admitted}:{string.Join(";", shapes)}";
    }

    private static string ArgumentShape(IMistType argument)
    {
        return argument switch
        {
            ConstructedType constructed => constructed.Definition.FullyQualifiedName,
            MemberType or EnumType => argument.FullyQualifiedName,
            QualifiedType qualified => $"{qualified.Ownership} {ArgumentShape(qualified.ReferentType)}",
            RefinedType refined => ArgumentShape(refined.BaseType),
            UnionType union => $"({string.Join("|", union.Constituents.Select(ArgumentShape).Distinct().Order(StringComparer.Ordinal))})",
            LiftedType { Value: TypePackValue pack } => $"[{string.Join(",", pack.Elements.Select(ArgumentShape))}]",
            _ => argument.GetType().Name,
        };
    }
}