using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal interface IResultConstructionSteps
{
    IFailureValue? Projected(IFailureValue value);
    bool IsOwned(IMistType subject);
    IFailureValue ReadPayload(IFailureValue projection, IConcreteType definition, IMistType payload, bool moves);
    IFailureValue Convert(IFailureValue value, IMistType target);
    IFailureValue Construct(IFailureValue value, IFailureValue payload, ResultCase selected);
    IFailureValue Own(IFailureValue call, IConstructedType projection, IConstructor constructor, IFailureValue payload);
}

internal static class ResultConstruction
{
    public static IFailureValue Construct(
        IFailureValue value, ResultShape result, ResultCase selected, IResultConstructionSteps steps, ITypeReading reading)
    {
        var payload = steps.Convert(PayloadOf(value, steps, reading), result.PayloadType(selected));
        return steps.Construct(value, payload, selected);
    }

    private static IFailureValue PayloadOf(IFailureValue value, IResultConstructionSteps steps, ITypeReading reading)
    {
        if(steps.Projected(value) is IFailureValue wrapped)
        {
            return wrapped;
        }

        if(ResultRecognition.ProjectionOf(value.Type, reading) is ResultProjection projection
            && value.Type is IConstructedType constructed && constructed.Definition is IConcreteType definition)
        {
            return steps.ReadPayload(value, definition, projection.Payload, steps.IsOwned(value.Type));
        }

        return value;
    }

    public static IFailureValue Formed(IFailureValue call, IResultConstructionSteps steps)
    {
        if(steps.Projected(call) is IFailureValue payload && steps.IsOwned(call.Type)
            && call.Type is IConstructedType projection && projection.Definition is IClassType definition && definition.Constructors.Count == 1)
        {
            return steps.Own(call, projection, definition.Constructors[0], payload);
        }

        return call;
    }
}