using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Members;

internal sealed class ParamsModifiers : IParamsFacts
{
    internal static IParamsFacts Facts { get; } = new ParamsModifiers();

    public static IReadOnlyList<int> Surplus(IReadOnlyList<Parameter> parameters)
    {
        return ValueParameters.Surplus(parameters, Facts);
    }

    public static string? WhyMalformed(Parameter parameter)
    {
        return ValueParameters.WhyMalformed(parameter, Facts);
    }

    public bool Flattened(IParameter slot)
    {
        return ((Parameter)slot).IsFlattened;
    }

    public bool IsError(IMistType subject)
    {
        return subject is ErrorType;
    }

    public bool HasElement(IMistType subject)
    {
        return ParamsCollection.ElementOf(subject) is not null;
    }

    public bool IsPack(IParameter slot)
    {
        return ValuePack.PackParameterOf((Parameter)slot) is not null;
    }

    public string Display(IMistType subject)
    {
        return TypeDisplay.Mist(subject);
    }
}