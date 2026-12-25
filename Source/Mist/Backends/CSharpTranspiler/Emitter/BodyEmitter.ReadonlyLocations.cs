using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// C# refuses <c>in</c> on a call it binds at run time. Through a receiver spelled <c>dynamic</c>, and to a relay whose type
/// arguments the runtime binder reads from an argument, the location is passed as <c>ref</c>, which the runtime binder
/// matches with a readonly reference of the same type; where only an argument is <c>dynamic</c>, that argument is cast to its
/// parameter's type, so C# binds the call itself. An async method takes the location as a cell, which the runtime binder
/// passes as it does any object.
/// </summary>
internal static partial class BodyEmitter
{
    private static bool LendsReadonly(IReadOnlyList<Parameter>? parameters)
    {
        return parameters?.Any(BorrowedCarrier.IsReadonly) == true;
    }

    internal static bool BindsAtCompileTime(IReadOnlyList<Parameter>? parameters, Method? callee)
    {
        return parameters?.Any(parameter => BorrowedCarrier.IsReadonly(parameter) && !AsyncLentLocations.TakesCell(callee, parameter)) == true;
    }

    private static string? LateLocation(Parameter parameter, Method? callee, IMistType? target, UnknownLocationRelay? relay)
    {
        var lent = relay?.Lends(parameter) == true;
        if(!BorrowedCarrier.IsReadonly(parameter) || AsyncLentLocations.TakesCell(callee, parameter) || (!lent && ArgumentKeywords.Passing(parameter, callee, target) != "in "))
        {
            return null;
        }

        return $"ref {TypeNames.Of("System.Runtime.CompilerServices.Unsafe")}.AsRef<{TypeNameEmitter.Emit(target ?? parameter.Type)}>(in ";
    }

    private static string RenderReadonlyLocation(Expression argument, IMistType target, DiagnosticBag diagnostics)
    {
        var writer = new CSharpWriter();
        if(!SameLocationType(argument.Type, target))
        {
            EmitTemporaryLocation(argument, writer, diagnostics, target: target);
        }
        else if(ForwardedBorrow(argument) is { } loan)
        {
            writer.Append($"{loan}.ReadonlyNative");
        }
        else if(ReturnedLoanCall(argument) is { } returned)
        {
            EmitReturnedLoan(returned, writer, diagnostics, argument);
            writer.Append(".ReadonlyNative");
        }
        else
        {
            EmitLocation(argument, writer, diagnostics, readOnly: true);
        }

        return writer.ToString();
    }
}