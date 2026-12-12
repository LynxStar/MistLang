using Mist.ProgramAnalysis.Facts;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// The part of a dependent parameter's <c>where</c> that relates it to a sibling slot, <c>B >= A</c>, judged
/// at every closing with each sibling read as the argument the closing gives it (adhoc-refinement-constraints
/// Requirements 5.2 to 5.6), so a body may rely on it as the facts of its declared refinement
/// (flow-sensitive-refinement-inference Requirement 1.1). A closing is judged where all it names can be read:
/// a bound naming a capture at the step the flow declares the last of them, whatever order the slots are written in,
/// any other bound with the enclosing declarations' refinements and the facts at the written closing.
/// <c>judges</c> sees the slot's own argument first,
/// then each slot the bound names.
/// A sibling closed with <c>unknown</c> or a refinement is some object's own value, which its creation proved.
/// A sibling is any slot the bound names: the method's own, or its owner's -- the receiver's type, an enclosing
/// type or an extension block -- read from the call's closing (runtime-dependent-values Requirement 8.1). A bound
/// naming a slot the closing does not fill is unproven, never skipped.
/// </summary>
internal static class ClosingRelations
{
    public delegate Term? SlotTerm(ref FactState state, TypeParameter sibling, IMistType argument);

    public static Requirement? Of(TypeParameter parameter)
    {
        return parameter is { IsDependent: true, IsPack: false, Refinement: { } predicate }
            && Requirement.Of(predicate, parameter.Domain is { } domain ? RealRequirement.KindOf(domain) : null) is { Bounds.IsEmpty: false } required
                ? new Requirement(Admitted.Everything, required.Bounds)
                : null;
    }

    public static Dictionary<TypeParameter, IMistType> Site(TypeSubstitution substitution, Scope? boundIn)
    {
        var site = new Dictionary<TypeParameter, IMistType>(substitution.Bindings, ReferenceEqualityComparer.Instance);

        foreach(var parameter in EnclosingParameters(boundIn))
        {
            _ = site.TryAdd(parameter, parameter);
        }

        return site;
    }

    public static IEnumerable<TypeParameter> EnclosingParameters(Scope? boundIn)
    {
        for(var scope = boundIn; scope is not null; scope = scope.Parent)
        {
            var own = scope switch
            {
                TypeScope { Type: IHasTypeParameters type } => type.TypeParametersList,
                ExtensionScope { Block: { } block } => block.TypeParametersList,
                MemberScope member => member.TypeParameters,
                _ => [],
            };

            foreach(var parameter in own)
            {
                yield return parameter;
            }
        }
    }

    public static Proof? Judge(
        FactState state, FactReading reading, TypeParameter parameter, IMistType argument, IReadOnlyDictionary<TypeParameter, IMistType> closing,
        Func<IReadOnlyList<IMistType>, bool> judges, SlotTerm sibling, Budget? budget = null)
    {
        if(Of(parameter) is not { } relation || SlotReads.Value(ref state, reading, argument, null, parameter) is not { } value)
        {
            return null;
        }

        Proof? judged = null;

        foreach(var bound in relation.Bounds)
        {
            var named = Named(bound);

            if(named.Exists(name => !closing.ContainsKey(name)))
            {
                return new Refuted(new Alternative([]), AfterMerge: false);
            }

            if(!judges([argument, .. named.Select(name => closing[name])]))
            {
                continue;
            }

            var current = state;
            var denial = ContractReader.Denial(
                new Requirement(Admitted.Everything, [bound]), value,
                symbol => symbol.Named is TypeParameter name && closing.TryGetValue(name, out var filled) ? sibling(ref current, name, filled) : null);

            if(denial is null)
            {
                continue;
            }

            judged = Chain.Prove(current.Bag, denial, value.Variables.Concat(denial.SelectMany(alternative => alternative.Facts).SelectMany(fact => fact.Term.Variables)).ToHashSet(), budget);

            if(judged is not Proven)
            {
                return judged;
            }
        }

        return judged;
    }

    public static List<TypeParameter> Named(SymbolicBound bound)
    {
        var named = new List<TypeParameter>();
        _ = ContractReader.Limit(bound, symbol =>
        {
            if(symbol.Named is TypeParameter name)
            {
                named.Add(name);
            }

            return new Term(0);
        });

        return named;
    }
}