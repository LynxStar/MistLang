using Mist.Generated;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;

namespace Mist.ProgramModel.Construction.Binding;

internal interface IChainSteps
{
    IConstructor? Selected { get; }
    bool HasFailure { get; }
    void BindUntyped(ArgumentListNode? arguments);
    void Select(IMistType target, ArgumentListNode? arguments);
    IMistType Close(IMistType subject);
    void KeepFailure();
    void Convert();
    void SettleOwnership();
}

internal readonly struct ChainResult
{
    public IConstructor? Selected { get; }
    public IReadOnlyList<IMistType>? ParameterTypes { get; }
    public IReadOnlyList<IMistType>? ContextTypes { get; }

    public ChainResult(IConstructor? selected, IReadOnlyList<IMistType>? parameterTypes, IReadOnlyList<IMistType>? contextTypes)
    {
        Selected = selected;
        ParameterTypes = parameterTypes;
        ContextTypes = contextTypes;
    }
}

internal static class ConstructorChainBinding
{
    public static IMistType? Target(WrittenChain chain, IMistType? declaring)
    {
        return chain.Kind == ConstructorChainKind.Base ? (declaring as IConcreteType)?.BaseType : declaring;
    }

    public static ChainResult Bind(WrittenChain chain, IMistType? declaring, IChainSteps steps)
    {
        if(Target(chain, declaring) is not { } target)
        {
            steps.BindUntyped(chain.Arguments);
            return new ChainResult(null, null, null);
        }

        steps.Select(target, chain.Arguments);
        var selected = steps.Selected;
        var parameterTypes = ParameterTypes(selected, steps);
        if(steps.HasFailure)
        {
            steps.KeepFailure();
        }
        else
        {
            steps.Convert();
            steps.SettleOwnership();
        }

        return new ChainResult(selected, parameterTypes, ContextTypes(selected, steps));
    }

    private static IReadOnlyList<IMistType>? ParameterTypes(IConstructor? selected, IChainSteps steps)
    {
        if(selected is null)
        {
            return null;
        }

        var types = new List<IMistType>(selected.Parameters.Count);
        foreach(var parameter in selected.Parameters)
        {
            types.Add(steps.Close(parameter.Type));
        }

        return types;
    }

    private static IReadOnlyList<IMistType> ContextTypes(IConstructor? selected, IChainSteps steps)
    {
        var types = new List<IMistType>();
        if(selected is not null)
        {
            foreach(var binding in selected.ContextBindings)
            {
                types.Add(steps.Close(binding.ContextType));
            }
        }

        return types;
    }
}