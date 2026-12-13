using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// Only <c>static</c> and <c>async</c> survive of its modifiers: an accessibility modifier is admitted
/// by Mist and means nothing, since the function is visible exactly where a C# local function is. A static one
/// that reads a hidden slot value drops <c>static</c>, as a static lambda does, because the value is a C# local.
/// </summary>
internal static class LocalFunctionEmitter
{
    public static void Emit(LocalFunctionStatement statement, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var function = statement.Function;

        string spell(Parameter parameter)
        {
            return LocalNames.Identifier(statement.Parameters[function.ParametersList.IndexOf(parameter)]);
        }

        var modifiers = (function.Modifiers.IsStatic && !BodyEmitter.ReadsHiddenValues(statement) ? "static " : "")
            + (AsyncPromotion.EmitsAsync(function) ? "async " : "");

        var owner = BodyEmitter.EnclosingType;
        var passing = StructReceivers.LocalPassing(function, owner);
        if(passing is not null && AsyncPromotion.EmitsAsync(function))
        {
            AsyncLentLocations.RefuseReceiver(function, diagnostics);
        }

        var parameters = ParameterEmitter.Emit(function.ParametersList, diagnostics, spell, function);
        var receiverType = owner is StructType structure && BodyEmitter.AccessorReceiverPassing is not null
            ? RespelledGroups.OpenOwner(structure) : owner;
        var receiver = passing is null ? "" : $"{passing} {TypeNameEmitter.Emit(receiverType!)} {ReceiverSpelling.Carrier}{(parameters.Length > 0 ? ", " : "")}";

        writer.WriteLine(
            $"{modifiers}{MethodEmitter.EmitReturnType(function)} {LocalNames.Of(function)}"
            + $"({receiver}{parameters})");

        using(writer.Block())
        {
            using var mutability = ReceiverSpelling.WithReadonly(passing == "in");
            using var carried = passing is null ? null : ReceiverSpelling.Enter(receiverType!, qualifiesEveryMember: true, hasCell: BodyEmitter.AccessorReceiverPassing is null ? null : false);
            BodyEmitter.EmitLocalFunctionBody(statement, spell, writer, diagnostics);
        }
    }
}