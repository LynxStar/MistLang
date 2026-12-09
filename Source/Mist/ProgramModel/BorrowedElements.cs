using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramModel;

internal static class BorrowedElements
{
    public static IMistType? Referent(IMistType element)
    {
        return (OptionalUnion.InnerType(element) ?? element) is IQualifiedType { Ownership: OwnershipKind.Borrowed } qualified
            ? qualified.ReferentType : null;
    }

    public static bool In(IMistType array)
    {
        return Indexability.ArrayElement(array) is { } element && Referent(element) is not null;
    }

    public static IMistType? CaptureTarget(Expression target)
    {
        return target is IndexExpression { Indexer: null } index && In(index.Receiver.Type) ? Referent(index.Type) : null;
    }
}