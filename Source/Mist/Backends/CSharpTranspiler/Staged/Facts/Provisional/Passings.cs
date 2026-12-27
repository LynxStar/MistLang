using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Staged.Facts.Provisional;

internal static class Passings
{
    public static ArgumentPassing Written(Parameter parameter)
    {
        return parameter.Modifier switch
        {
            { Direction: ByRefDirection.In } or { IsRef: true, IsReadonly: true } => ArgumentPassing.ReadonlyReference,
            { IsRef: true } or { Direction: ByRefDirection.Ref } => ArgumentPassing.Reference,
            _ => ArgumentPassing.Value,
        };
    }

    public static ArgumentPassing Of(Parameter parameter, IMistType closed)
    {
        var written = Written(parameter);
        return written == ArgumentPassing.Value && LendingConvention.ByLocation(parameter) && LendingConvention.Located(closed)
            ? ArgumentPassing.Reference : written;
    }

    public static ArgumentPassing Passed(Parameter parameter, Operand operand)
    {
        var written = Written(parameter);
        return operand is Place && written == ArgumentPassing.Value ? ArgumentPassing.Reference : written;
    }

    public static ArgumentPassing Receiver(TypeClass kind)
    {
        return kind == TypeClass.Reference ? ArgumentPassing.Value : ArgumentPassing.Reference;
    }
}