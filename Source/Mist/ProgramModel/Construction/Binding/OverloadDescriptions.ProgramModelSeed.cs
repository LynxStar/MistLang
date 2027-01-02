using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;

namespace Mist.ProgramModel.Construction.Binding;

public interface IOverloadDescriptionFamily
{
    int Count { get; }
    IReadOnlyList<IParameter> Parameters(int index);
    IReadOnlyList<ITypeParameter> TypeParameters(int index);
    IReadOnlyList<ITypeParameter> EnclosingConditions(int index);
    bool IsMethod(int index);
    bool HasConditionName(int index);
    bool HasFailedParameter(int index);
    bool ConditionsSetApart();
    bool InDifferentNamespaces(int left, int right);
    string ExtensionName(int index);
    string Identity(int index);
    string SourceType(IMistType subject);
    string QualifiedType(IMistType subject);
    string StructuralType(IMistType subject);
}

public sealed class OverloadDescription
{
    public int Index { get; }
    public string Spelling { get; }

    public OverloadDescription(int index, string spelling)
    {
        Index = index;
        Spelling = spelling;
    }
}

public static class OverloadDescriptions
{
    private static string Spell(IOverloadDescriptionFamily family, IMistType subject, bool qualified, bool structural)
    {
        if(structural)
        {
            return family.StructuralType(subject);
        }

        if(qualified)
        {
            return family.QualifiedType(subject);
        }

        return family.SourceType(subject);
    }

    public static bool SpellsConditions(IOverloadDescriptionFamily family, int index)
    {
        return family.IsMethod(index) && (family.HasConditionName(index) || family.EnclosingConditions(index).Count > 0);
    }

    public static string Describe(IOverloadDescriptionFamily family, int index, bool qualified, bool conditioned, bool structural)
    {
        var parameters = new List<string>();
        foreach(var parameter in family.Parameters(index))
        {
            parameters.Add(Spell(family, parameter.Type, qualified, structural));
        }

        var signature = "(" + string.Join(", ", parameters) + ")";
        if(!family.IsMethod(index) || (!conditioned && !SpellsConditions(family, index)))
        {
            return signature;
        }

        return signature + Conditions(family, family.TypeParameters(index), qualified, structural)
            + Conditions(family, family.EnclosingConditions(index), qualified, structural);
    }

    private static string Conditions(IOverloadDescriptionFamily family, IReadOnlyList<ITypeParameter> parameters, bool qualified, bool structural)
    {
        var clauses = new List<string>();
        foreach(var parameter in parameters)
        {
            if(parameter.Constraints.Count > 0)
            {
                if(IsCopied(parameter))
                {
                    clauses.Add(" where a stored " + parameter.Name + " can be copied");
                }
                else
                {
                    var bounds = new List<string>();
                    foreach(var constraint in parameter.Constraints)
                    {
                        bounds.Add(Constraint(family, constraint, qualified, structural));
                    }

                    clauses.Add(" where " + parameter.Name + " : " + string.Join(", ", bounds));
                }
            }
        }

        return string.Concat(clauses);
    }

    private static bool IsCopied(ITypeParameter parameter)
    {
        foreach(var constraint in parameter.Constraints)
        {
            if((int)constraint.Kind == (int)TypeParameterConstraintKind.Copied)
            {
                return true;
            }
        }

        return false;
    }

    private static string Constraint(IOverloadDescriptionFamily family, ITypeParameterConstraint constraint, bool qualified, bool structural)
    {
        if(constraint is ITypeConstraint bound)
        {
            return Spell(family, bound.ConstraintType, qualified, structural);
        }

        if(constraint is IConstructorConstraint constructor)
        {
            var parameters = new List<string>();
            foreach(var parameter in constructor.ParameterTypes)
            {
                parameters.Add(Spell(family, parameter, qualified, structural));
            }

            return "new(" + string.Join(", ", parameters) + ")";
        }

        return constraint.Kind.ToString().ToLowerInvariant();
    }

    public static IReadOnlyList<IReadOnlyList<int>> Group(IOverloadDescriptionFamily family, bool structural)
    {
        var keys = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        var ordered = new List<List<int>>();
        for(var i = 0; i < family.Count; i++)
        {
            var key = Describe(family, i, false, false, structural);
            if(!keys.ContainsKey(key))
            {
                var group = new List<int>();
                keys.Add(key, group);
                ordered.Add(group);
            }

            keys[key].Add(i);
        }

        var alike = new List<IReadOnlyList<int>>();
        foreach(var group in ordered)
        {
            if(group.Count > 1)
            {
                alike.Add(group);
            }
        }

        return alike;
    }

    public static IReadOnlyList<OverloadDescription> Signatures(IOverloadDescriptionFamily family, bool qualified)
    {
        var conditioned = family.ConditionsSetApart();
        var signatures = new List<OverloadDescription>();
        for(var i = 0; i < family.Count; i++)
        {
            signatures.Add(new OverloadDescription(i, Describe(family, i, qualified, conditioned, false)));
        }

        return signatures;
    }

    public static IReadOnlyList<OverloadDescription> Tied(IOverloadDescriptionFamily family)
    {
        var qualified = Group(family, false).Count > 0;
        for(var i = 0; i < family.Count; i++)
        {
            if(family.InDifferentNamespaces(0, i))
            {
                var signatures = new List<OverloadDescription>();
                for(var j = 0; j < family.Count; j++)
                {
                    if(family.IsMethod(j))
                    {
                        signatures.Add(new OverloadDescription(j, family.ExtensionName(j) + Describe(family, j, qualified, false, false)));
                    }
                }

                return signatures;
            }
        }

        return Signatures(family, qualified);
    }

    public static string CalleeIdentity(IOverloadDescriptionFamily family)
    {
        var identities = new List<string>();
        for(var i = 0; i < family.Count; i++)
        {
            identities.Add(family.Identity(i));
        }

        return string.Join("|", identities);
    }
}