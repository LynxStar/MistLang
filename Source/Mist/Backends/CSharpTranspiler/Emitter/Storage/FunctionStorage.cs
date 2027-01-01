using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter.Storage;

/// <summary>
/// A function type whose values may wait yields a task from every call, so each value of the type has one shape and a
/// call through it is spelled without knowing which function is behind it.
/// </summary>
internal sealed record FunctionStorage(CsType Type, bool Waits)
{
    public static FunctionStorage Choose(ImmutableArray<CsType> parameters, CsType result, bool waits,
        FunctionType? source = null, ClosedProgram? program = null)
    {
        const int limit = 16;
        if(parameters.Length > limit)
        {
            var type = source is null ? null : DiagnosticSnapshot.Type(source);
            var subject = type is null ? new SymbolValue("delegate", "A function") : new SymbolValue(type.Identity, $"'{type.Spelling}'");
            throw new StorageDiagnosticException(BackendDiagnostics.DelegateCeilingExceeded,
                source is not null && program is not null ? FunctionSource.Find(program, source) : null,
                [subject, new QuantityValue(parameters.Length), new QuantityValue(limit)]);
        }

        var yielded = waits ? TaskStorage.Of(result).Type : result;
        var definition = new CsNamed("System", yielded is CsVoid ? "Action" : "Func");
        var arguments = yielded is CsVoid ? parameters : [.. parameters, yielded];
        return new FunctionStorage(arguments.IsEmpty ? definition : new CsConstructed(definition, arguments), waits);
    }

    public static CsCall Run(CsLambda work, CsType result, bool waits)
    {
        return new CsCall(new CsNew(Choose([], result, waits).Type, [work]), []);
    }

    public static CsExpression Call(CsExpression function, ImmutableArray<CsExpression> arguments)
    {
        return new CsCall(function, arguments);
    }
}