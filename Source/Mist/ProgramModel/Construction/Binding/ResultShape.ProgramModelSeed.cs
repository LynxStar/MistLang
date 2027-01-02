using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal enum ResultCase
{
    Success,
    Failure,
}

internal readonly struct ResultShape
{
    public IConstructedType Type { get; }
    public IMistType Success { get; }
    public IMistType Error { get; }

    public ResultShape(IConstructedType constructed, IMistType success, IMistType error)
    {
        Type = constructed;
        Success = success;
        Error = error;
    }

    public IMistType PayloadType(ResultCase selected)
    {
        if((byte)selected == (byte)ResultCase.Success)
        {
            return Success;
        }

        return Error;
    }
}

internal readonly struct ResultProjection
{
    public ResultCase Case { get; }
    public IMistType Payload { get; }

    public ResultProjection(ResultCase selected, IMistType payload)
    {
        Case = selected;
        Payload = payload;
    }
}

internal static class ResultRecognition
{
    public static ResultShape? ShapeOf(IMistType? subject, ITypeReading reading)
    {
        if(subject is IConstructedType constructed && constructed.TypeArguments.Count == 2 && IsResult(constructed.Definition, reading))
        {
            return new ResultShape(constructed, constructed.TypeArguments[0], constructed.TypeArguments[1]);
        }

        return null;
    }

    public static bool IsResult(IMistType definition, ITypeReading reading)
    {
        return DeclaredName(definition, reading) == "Standard.Result<,>";
    }

    public static bool IsTag(LookupResult? member, IMistType? declaring, ITypeReading reading)
    {
        return IsProperty(member, "IsSuccess", declaring, reading);
    }

    public static bool IsPayload(LookupResult? member, IMistType? declaring, ITypeReading reading)
    {
        return IsProperty(member, "Value", declaring, reading);
    }

    private static bool IsProperty(LookupResult? member, string name, IMistType? declaring, ITypeReading reading)
    {
        return member is PropertyResult property && property.Declared.Name == name
            && declaring is IMistType definition && IsResult(definition, reading);
    }

    private static string DeclaredName(IMistType definition, ITypeReading reading)
    {
        var declared = reading.ProjectionSourceOf(definition) ?? definition;
        return declared.FullyQualifiedName;
    }

    public static ResultProjection? ProjectionOf(IMistType subject, ITypeReading reading)
    {
        if(subject is IConstructedType constructed && constructed.TypeArguments.Count == 1
            && CaseOf(constructed.Definition, reading) is ResultCase selected)
        {
            return new ResultProjection(selected, constructed.TypeArguments[0]);
        }

        return null;
    }

    public static ResultCase? CaseOf(IMistType definition, ITypeReading reading)
    {
        var name = DeclaredName(definition, reading);
        if(name == "Standard.ResultSuccess<>")
        {
            return ResultCase.Success;
        }

        if(name == "Standard.ResultFailure<>")
        {
            return ResultCase.Failure;
        }

        return null;
    }
}