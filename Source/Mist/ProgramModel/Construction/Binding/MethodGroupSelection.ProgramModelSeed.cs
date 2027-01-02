using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Binding;

public interface IMethodGroupClosing
{
    IMethod Method { get; }
    IReadOnlyList<IParameter> Parameters { get; }
    IMistType ReturnType { get; }
}

public interface IMethodGroupSelectionFacts
{
    int? StatedTypeArity { get; }
    IReadOnlyList<IMethod> Candidates(bool lessSpecific);
    IReadOnlyList<IMistType>? StatedArguments(IMethod candidate);
    IReadOnlyList<IMistType>? Infer(IMethod candidate, IReadOnlyList<IMistType> parameters, IMistType? result);
    IMethodGroupClosing Close(IMethod candidate, IReadOnlyList<IMistType>? arguments);
    bool Same(IMistType declared, IMistType expected);
    bool Proven(IMistType origin, IMistType destination);
    bool Breaks(IMethodGroupClosing candidate, IReadOnlyList<IMethodGroupClosing> rivals);
    bool Defers(IMethodGroupClosing candidate, IReadOnlyList<IMethodGroupClosing> rivals);
    IReadOnlyList<IMethodGroupClosing> WithoutHidden(IReadOnlyList<IMethodGroupClosing> candidates);
    IReadOnlyList<IMethodGroupClosing> WithoutRefusedRivals(IReadOnlyList<IMethodGroupClosing> candidates);
    IReadOnlyList<IMethodGroupClosing> MostSpecific(IReadOnlyList<IMethodGroupClosing> candidates);
    bool MoreSpecific(IMethodGroupClosing left, IMethodGroupClosing right);
    bool PrefersFixed(IMethodGroupClosing left, IMethodGroupClosing right, int? statedTypeArity);
    bool RefusedEnum(IMethodGroupClosing candidate);
}

public sealed class MethodGroupChoice
{
    public IMethodGroupClosing? Winner { get; }
    public bool Ambiguous { get; }
    public IReadOnlyList<IMethodGroupClosing> Matches { get; }

    public MethodGroupChoice(IReadOnlyList<IMethodGroupClosing> matches)
    {
        Matches = matches;
        Ambiguous = matches.Count > 1;
        if(matches.Count == 1)
        {
            Winner = matches[0];
        }
    }
}

public static class MethodGroupSelection
{
    public static MethodGroupChoice Select(IMistType? target, IMethodGroupSelectionFacts facts)
    {
        if(target is IFunctionType function)
        {
            return new MethodGroupChoice(Preferred(function.ParameterTypes, function.ReturnType, facts));
        }

        return new MethodGroupChoice(new List<IMethodGroupClosing>());
    }

    public static IMistType? ResultType(IReadOnlyList<IMistType> parameters, IMethodGroupSelectionFacts facts, bool admitsRefusedEnum)
    {
        var matches = Preferred(parameters, null, facts);
        if(matches.Count == 1)
        {
            return matches[0].ReturnType;
        }

        if(admitsRefusedEnum)
        {
            var refused = RefusedByEnum(parameters, null, facts);
            if(refused.Count > 0)
            {
                return refused[0].ReturnType;
            }
        }

        return null;
    }

    public static IMethodGroupClosing? Refused(IMistType? target, IMethodGroupSelectionFacts facts)
    {
        if(target is IFunctionType function && Select(target, facts).Matches.Count == 0)
        {
            var refused = RefusedByEnum(function.ParameterTypes, function.ReturnType, facts);
            if(refused.Count > 0)
            {
                return refused[0];
            }
        }

        return null;
    }

    public static bool Accepts(IMistType target, IMethodGroupSelectionFacts facts, Action<IMethodGroupClosing>? admitRefusal)
    {
        if(Select(target, facts).Winner is not null)
        {
            return true;
        }

        if(admitRefusal is Action<IMethodGroupClosing> admit && Refused(target, facts) is IMethodGroupClosing refused)
        {
            admit(refused);
            return true;
        }

        return false;
    }

    public static IReadOnlyList<IMethodGroupClosing> Preferred(
        IReadOnlyList<IMistType> parameters, IMistType? result, IMethodGroupSelectionFacts facts)
    {
        var closed = new List<IMethodGroupClosing>();
        for(var pass = 0; pass < 8 && closed.Count == 0; pass++)
        {
            var closings = new List<IMethodGroupClosing>();
            foreach(var candidate in facts.Candidates(pass % 4 >= 2))
            {
                if(Close(candidate, parameters, result, pass % 2 == 1, facts) is IMethodGroupClosing match)
                {
                    closings.Add(match);
                }
            }

            foreach(var match in closings)
            {
                if(!facts.Breaks(match, closings) && !(pass < 4 && facts.Defers(match, closings)))
                {
                    closed.Add(match);
                }
            }
        }

        var matches = facts.MostSpecific(facts.WithoutRefusedRivals(facts.WithoutHidden(closed)));
        var preferred = new List<IMethodGroupClosing>();
        foreach(var candidate in matches)
        {
            var beaten = false;
            foreach(var other in matches)
            {
                if(!ReferenceEquals(other, candidate) && BeatsOnSignature(other, candidate, result is not null, facts))
                {
                    beaten = true;
                    break;
                }
            }

            if(!beaten)
            {
                preferred.Add(candidate);
            }
        }

        return preferred;
    }

    public static IMethodGroupClosing? Close(
        IMethod candidate, IReadOnlyList<IMistType> parameters, IMistType? result, bool proof, IMethodGroupSelectionFacts facts)
    {
        var stated = facts.StatedArguments(candidate);
        if(stated is IReadOnlyList<IMistType> written && written.Count != candidate.TypeParameters.Count)
        {
            return null;
        }

        IReadOnlyList<IMistType>? arguments = null;
        if(candidate.TypeParameters.Count > 0)
        {
            arguments = stated ?? facts.Infer(candidate, parameters, result);
            if(arguments is null)
            {
                return null;
            }
        }

        var closing = facts.Close(candidate, arguments);
        if(candidate.Modifiers.IsRef || !ParametersMatch(closing.Parameters, parameters, proof, facts))
        {
            return null;
        }

        var effectiveReturn = closing.ReturnType;
        if(result is IMistType expected && !facts.Same(effectiveReturn, expected) && !(proof && facts.Proven(effectiveReturn, expected)))
        {
            return null;
        }

        return closing;
    }

    public static bool ParametersMatch(
        IReadOnlyList<IParameter> declared, IReadOnlyList<IMistType> expected, bool proof, IMethodGroupSelectionFacts facts)
    {
        if(declared.Count != expected.Count)
        {
            return false;
        }

        foreach(var parameter in declared)
        {
            if(parameter.Modifier.IsRef)
            {
                return false;
            }
        }

        for(var i = 0; i < declared.Count; i++)
        {
            if(!facts.Same(declared[i].Type, expected[i]) && !(proof && facts.Proven(expected[i], declared[i].Type)))
            {
                return false;
            }
        }

        return true;
    }

    public static bool BeatsOnSignature(IMethodGroupClosing left, IMethodGroupClosing right, bool matchReturn, IMethodGroupSelectionFacts facts)
    {
        if(facts.MoreSpecific(left, right))
        {
            return true;
        }

        if(!facts.PrefersFixed(left, right, facts.StatedTypeArity)
            || (matchReturn && !facts.Same(left.ReturnType, right.ReturnType)))
        {
            return false;
        }

        for(var i = 0; i < Math.Min(left.Parameters.Count, right.Parameters.Count); i++)
        {
            if(!facts.Same(left.Parameters[i].Type, right.Parameters[i].Type))
            {
                return false;
            }
        }

        return true;
    }

    public static IReadOnlyList<IMethodGroupClosing> RefusedByEnum(
        IReadOnlyList<IMistType> parameters, IMistType? result, IMethodGroupSelectionFacts facts)
    {
        var refused = new List<IMethodGroupClosing>();
        for(var pass = 0; pass < 4; pass++)
        {
            foreach(var candidate in facts.Candidates(pass % 2 == 1))
            {
                if(Close(candidate, parameters, result, pass >= 2, facts) is IMethodGroupClosing match && facts.RefusedEnum(match))
                {
                    refused.Add(match);
                }
            }
        }

        return refused;
    }
}