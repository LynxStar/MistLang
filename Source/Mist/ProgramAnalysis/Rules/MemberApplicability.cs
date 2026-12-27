using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramAnalysis.Rules;

internal sealed class MemberApplicability(CloneDerivation clones, ClosingDependencies dependencies)
{
    private readonly TypeInterner interner = new();

    public Func<ClosingUse, bool> At(TypeSubstitution closing)
    {
        var known = new Dictionary<Scope, bool>(ReferenceEqualityComparer.Instance);
        return use =>
        {
            var conditions = dependencies.ConditionsAround(use.BoundIn);
            if(conditions.Count == 0)
            {
                return true;
            }

            if(!known.TryGetValue(use.BoundIn!, out var admitted))
            {
                admitted = conditions.All(condition => !closing.Bindings.ContainsKey(condition.EnclosingParameter ?? condition)
                    || OverloadResolution.AdmitsCondition(condition, closing, interner, clones: clones));
                known.Add(use.BoundIn!, admitted);
            }

            return admitted;
        };
    }
}