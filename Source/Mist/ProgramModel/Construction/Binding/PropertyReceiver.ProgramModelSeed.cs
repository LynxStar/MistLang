using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal interface IPropertyReceiverSteps
{
    IMistType Present(IMistType subject);
    TypeResolution? NamedType();
    IMistType? SingleType(IMistType named);
    IMistType Expand(ITypeAlias alias);
    bool IsFailed(ITypeAlias alias);
    IMistType Tested(IMistType named);
    TypeResolution Test(IMistType tested, bool isFailed);
}

internal static class PropertyReceiver
{
    // The scrutinee is un-lifted even where a type is written: that interns a union, and later plans follow intern order.
    public static TypeResolution Of(IMistType scrutinee, bool isFailed, IMistType error, IPropertyReceiverSteps steps)
    {
        var present = steps.Present(scrutinee);
        if(steps.NamedType() is TypeResolution named)
        {
            var failed = isFailed || named.IsFailed;
            var tested = error;
            if(steps.SingleType(named.Type) is IMistType single)
            {
                tested = single;
            }
            else
            {
                failed = true;
            }

            if(tested is ITypeAlias alias)
            {
                tested = steps.Expand(alias);
                failed = failed || steps.IsFailed(alias);
            }

            var test = steps.Test(steps.Present(steps.Tested(tested)), failed);
            return new TypeResolution(test.Type, failed || test.IsFailed);
        }

        return new TypeResolution(present, isFailed);
    }
}