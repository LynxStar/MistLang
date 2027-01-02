using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal interface IResultConversions
{
    bool IsIdentity(IMistType from, IMistType to);
    bool Converts(IMistType from, IMistType to);
    bool ConstantFits(IMistType from, IMistType to);
    bool AcceptsElements(IMistType target);
}

internal static class ResultSelection
{
    public static ResultCase? Select(ResultShape result, IMistType from, IResultConversions conversions, ITypeReading reading)
    {
        if(ResultRecognition.ProjectionOf(from, reading) is ResultProjection projection)
        {
            if(Fits(projection.Payload, result.PayloadType(projection.Case), false, conversions, reading))
            {
                return projection.Case;
            }

            return null;
        }

        if(ResultRecognition.ShapeOf(from, reading) is ResultShape)
        {
            return null;
        }

        var success = Fits(from, result.Success, true, conversions, reading);
        var failure = Fits(from, result.Error, true, conversions, reading);
        return Sole(success, failure);
    }

    public static ResultCase? SelectTuple(ResultShape result, IMistType tuple, IResultConversions conversions, ITypeReading reading)
    {
        var success = FitsElements(tuple, result.Success, conversions, reading);
        var failure = FitsElements(tuple, result.Error, conversions, reading);
        return Sole(success, failure);
    }

    public static bool Fits(IMistType from, IMistType to, bool readsConstant, IResultConversions conversions, ITypeReading reading)
    {
        if(ResultRecognition.ShapeOf(to, reading) is ResultShape && !conversions.IsIdentity(from, to))
        {
            return false;
        }

        return conversions.Converts(from, to) || (readsConstant && conversions.ConstantFits(from, to));
    }

    private static bool FitsElements(IMistType tuple, IMistType target, IResultConversions conversions, ITypeReading reading)
    {
        if(Fits(tuple, target, false, conversions, reading))
        {
            return true;
        }

        return ResultRecognition.ShapeOf(target, reading) is not ResultShape && conversions.AcceptsElements(target);
    }

    private static ResultCase? Sole(bool success, bool failure)
    {
        if(success == failure)
        {
            return null;
        }

        if(success)
        {
            return ResultCase.Success;
        }

        return ResultCase.Failure;
    }
}