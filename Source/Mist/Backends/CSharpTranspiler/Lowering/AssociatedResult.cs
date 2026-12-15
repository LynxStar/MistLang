using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal sealed record AssociatedResult(IMistType Target, AssociatedResult? Element = null)
{
    public static AssociatedResult? For(IMistType declared, IMistType result)
    {
        var sourceInner = OptionalUnion.InnerType(declared);
        var targetInner = OptionalUnion.InnerType(result);
        var source = sourceInner ?? declared;
        var target = targetInner ?? result;
        if(AppliedSlotLifts.Erased(source, optional: sourceInner is not null) is not null
            && AppliedSlotLifts.Erased(target, optional: targetInner is not null) is null)
        {
            return new AssociatedResult(result);
        }

        if(ArrayElement(source) is { } sourceElement && ArrayElement(target) is { } targetElement
            && For(sourceElement, targetElement) is { } element)
        {
            return new AssociatedResult(result, element);
        }

        return null;
    }

    private static IMistType? ArrayElement(IMistType type)
    {
        return type is ConstructedType { TypeArguments: [var element, ..] } array
            && array.Definition.FullyQualifiedName == WellKnownTypes.Array.FullyQualifiedName ? element : null;
    }
}