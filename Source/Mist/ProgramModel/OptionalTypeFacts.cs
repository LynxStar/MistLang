using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel;

internal sealed class OptionalTypeFacts : IOptionalTypeFacts
{
    public static readonly OptionalTypeFacts Instance = new();

    public IUnionType? Union(IMistType type)
    {
        return type as UnionType;
    }

    public IMistType Definition(IMistType type)
    {
        return type is ConstructedType constructed ? constructed.Definition : type;
    }

    public bool IsNonSourceDeclared(IMistType definition)
    {
        return definition is DeclaredType { Assembly.HasMistSource: false };
    }

    public OptionalReceiverForm Form(IMistType type)
    {
        return type switch
        {
            UnknownType => OptionalReceiverForm.Unknown,
            UnknownValueType => OptionalReceiverForm.UnknownValue,
            CapturedValue => OptionalReceiverForm.Captured,
            TypeParameter => OptionalReceiverForm.Parameter,
            ErrorType => OptionalReceiverForm.Error,
            NotProjectedType => OptionalReceiverForm.NotProjected,
            _ => OptionalReceiverForm.Ordinary,
        };
    }

    public IMistType MissingPresent()
    {
        throw new InvalidOperationException("Sequence contains no matching element");
    }
}