using Mist.Generated;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding;

internal interface IConstructorInputs
{
    IMistType Close(IMistType declared);
    bool IsIdentity(IMistType left, IMistType right);
    bool IsSameParameter(IMistType left, IMistType right);
}

internal interface IConstructorFit
{
    bool IsMethodGroup(IFailureValue value);
    bool IsFailed(IFailureValue value);
    bool AcceptsGroup(IFailureValue group, IMistType target);
    bool IsAssignable(IFailureValue value, IMistType target);
}

internal static class ConstructorConstraintRules
{
    public static List<IReadOnlyList<IMistType>> Signatures(IReadOnlyList<ITypeParameterConstraint> constraints, bool impliesEmpty)
    {
        var signatures = new List<IReadOnlyList<IMistType>>();
        var hasEmpty = false;
        foreach(var constraint in constraints)
        {
            if(constraint is IConstructorConstraint constructor)
            {
                signatures.Add(constructor.ParameterTypes);
                hasEmpty = hasEmpty || constructor.ParameterTypes.Count == 0;
            }
        }

        if(impliesEmpty && !hasEmpty)
        {
            signatures.Insert(0, []);
        }

        return signatures;
    }

    public static List<IConstructor> OfArity(IReadOnlyList<IConstructor> offers, int count)
    {
        var matching = new List<IConstructor>();
        foreach(var offer in offers)
        {
            if(offer.Parameters.Count == count)
            {
                matching.Add(offer);
            }
        }

        return matching;
    }

    public static IConstructor? Find(
        IReadOnlyList<IConstructor> constructors, IReadOnlyList<IMistType> signature, IConstructorInputs inputs)
    {
        foreach(var constructor in constructors)
        {
            if(IsOffered(constructor, signature.Count) && Answers(constructor, signature, inputs))
            {
                return constructor;
            }
        }

        return null;
    }

    private static bool Answers(IConstructor constructor, IReadOnlyList<IMistType> signature, IConstructorInputs inputs)
    {
        var parameters = constructor.Parameters;
        for(var i = 0; i < parameters.Count; i++)
        {
            if(!IsSameInput(inputs.Close(parameters[i].Type), signature[i], inputs))
            {
                return false;
            }
        }

        return true;
    }
    public static bool IsOffered(IConstructor constructor, int inputs)
    {
        var modifiers = constructor.Modifiers;
        if(modifiers.IsStatic || modifiers.Accessibility != Accessibility.Public || constructor.Parameters.Count != inputs)
        {
            return false;
        }

        foreach(var parameter in constructor.Parameters)
        {
            if(parameter.Modifier.IsRef && !parameter.Modifier.IsReadonly)
            {
                return false;
            }
        }

        return true;
    }

    public static bool IsSameInput(IMistType left, IMistType right, IConstructorInputs inputs)
    {
        return inputs.IsIdentity(left, right) || inputs.IsSameParameter(left, right);
    }

    public static bool Fits(IFailureValue argument, IMistType target, IConstructorFit fit)
    {
        if(fit.IsMethodGroup(argument) && !fit.IsFailed(argument))
        {
            return fit.AcceptsGroup(argument, target);
        }

        return fit.IsAssignable(argument, target);
    }

    public static bool NamesTarget(SyntaxNode node)
    {
        return node is TargetTypedNewExpressionPrimaryNode or TargetTypedNewExpressionNoArgsPrimaryNode;
    }

    public static List<string> Available(IReadOnlyList<IReadOnlyList<IMistType>> signatures, Func<IMistType, string> spell)
    {
        var available = new List<string>();
        foreach(var signature in signatures)
        {
            var inputs = new List<string>();
            foreach(var input in signature)
            {
                inputs.Add(spell(input));
            }

            available.Add($"new({string.Join(", ", inputs)})");
        }

        if(available.Count == 0)
        {
            available.Add("none");
        }

        return available;
    }
}