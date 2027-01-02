using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;

namespace Mist.ProgramModel.Construction.Binding;

public interface IOperatorCandidate
{
    IOperator Declared { get; }
    IMistType Owner { get; }
    IReadOnlyList<IMistType> ParameterTypes { get; }
    bool UsesConstrainedDispatch { get; }
    string? OwnerSignature { get; }
    string? DeclarationSignature { get; }
}

public interface IOperatorSite
{
    IOperatorCandidate? Close(IOperatorCandidate candidate);
    bool IsImplicit(IMistType operand, IMistType target);
    bool Accepts(IMistType target, IMistType operand);
    bool ConstantFits(int index, IMistType target);
    bool MoreSpecific(IOperator left, IOperator right);
}

public sealed class OperatorCandidates
{
    private readonly IReadOnlyList<IMistType> operands;
    private readonly IMistType? declaredBy;
    private readonly IOperatorSite site;
    private readonly IRankingRelations relations;
    private readonly HashSet<(IOperator, string)> seen;
    private readonly List<IOperatorCandidate> applicable;

    public OperatorCandidates(IReadOnlyList<IMistType> operands, IMistType? declaredBy, IOperatorSite site, IRankingRelations relations)
    {
        this.operands = operands;
        this.declaredBy = declaredBy;
        this.site = site;
        this.relations = relations;
        seen = new HashSet<(IOperator, string)>();
        applicable = new List<IOperatorCandidate>();
    }

    public void Add(IOperatorCandidate candidate)
    {
        if(declaredBy is IMistType required)
        {
            var owner = candidate.Owner;
            if(owner is IConstructedType constructed)
            {
                owner = constructed.Definition;
            }

            if(!ReferenceEquals(owner, required))
            {
                return;
            }
        }

        if(seen.Add((candidate.Declared, candidate.Owner.FullyQualifiedName))
            && site.Close(candidate) is IOperatorCandidate closed && Applies(closed))
        {
            applicable.Add(closed);
        }
    }

    private bool Applies(IOperatorCandidate candidate)
    {
        var kind = candidate.Declared.Kind;
        var needsImplicit = candidate.UsesConstrainedDispatch || kind == OperatorKind.EqualEqual || kind == OperatorKind.NotEqual;
        for(var i = 0; i < operands.Count; i++)
        {
            var operand = operands[i];
            var target = candidate.ParameterTypes[i];
            var accepted = needsImplicit || operand is ITypeParameter
                ? site.IsImplicit(operand, target)
                : site.Accepts(target, operand);

            if(!accepted && (candidate.Declared.Modifiers.IsIntrinsic || !site.ConstantFits(i, target)))
            {
                return false;
            }
        }

        return true;
    }

    public OperatorOutcome Decide()
    {
        var unbeaten = new List<IOperatorCandidate>();
        for(var i = 0; i < applicable.Count; i++)
        {
            var beaten = false;
            for(var j = 0; j < applicable.Count && !beaten; j++)
            {
                beaten = i != j && Beats(applicable[j], applicable[i]);
            }

            if(!beaten)
            {
                unbeaten.Add(applicable[i]);
            }
        }

        if(unbeaten.Count == 0)
        {
            return new OperatorOutcome(null, unbeaten);
        }

        var first = unbeaten[0];
        if(unbeaten.Count > 1)
        {
            var owner = first.OwnerSignature;
            var signature = first.DeclarationSignature;
            for(var i = 1; i < unbeaten.Count; i++)
            {
                if(!Equals(owner, unbeaten[i].OwnerSignature) || !Equals(signature, unbeaten[i].DeclarationSignature))
                {
                    return new OperatorOutcome(null, unbeaten);
                }
            }
        }

        unbeaten.Clear();
        return new OperatorOutcome(first, unbeaten);
    }

    private bool Beats(IOperatorCandidate left, IOperatorCandidate right)
    {
        var better = false;
        var identical = true;
        for(var i = 0; i < operands.Count; i++)
        {
            var a = left.ParameterTypes[i];
            var b = right.ParameterTypes[i];
            var comparison = ConversionOrder.Conversions(operands[i], a, b, relations);
            if(comparison > 0)
            {
                return false;
            }

            better = better || comparison < 0;
            identical = identical && relations.IsIdentity(a, b);
        }

        return better || (identical && site.MoreSpecific(left.Declared, right.Declared));
    }
}

public sealed class OperatorOutcome
{
    public IOperatorCandidate? Winner { get; }
    public IReadOnlyList<IOperatorCandidate> Tied { get; }

    public OperatorOutcome(IOperatorCandidate? winner, IReadOnlyList<IOperatorCandidate> tied)
    {
        Winner = winner;
        Tied = tied;
    }
}