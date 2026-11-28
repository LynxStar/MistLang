using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// Only <c>static</c> and <c>async</c> survive of its modifiers: an accessibility modifier is admitted
/// by Mist and means nothing, since the function is visible exactly where a C# local function is. In a
/// struct member, C# lets no local function name <c>this</c>, so one that reaches it takes the receiver
/// as its first parameter, by <c>ref</c> unless it only reads it (ownership-v3 Requirement 7.2), and is
/// called with the receiver its caller spells.
/// </summary>
internal static class LocalFunctionEmitter
{
    public static void Emit(LocalFunctionStatement statement, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var function = statement.Function;

        string spell(Parameter parameter)
        {
            return LocalNames.Of(statement.Parameters[function.ParametersList.IndexOf(parameter)]);
        }

        var modifiers = (function.Modifiers.IsStatic ? "static " : "")
            + (AsyncPromotion.EmitsAsync(function) ? "async " : "");

        var self = BodyEmitter.Enclosing() is { } enclosing ? Receiver(function, enclosing) : null;
        var parameters = ParameterEmitter.Emit(function.ParametersList, diagnostics, spell);
        var receiver = self is null ? "" : $"{self} {TypeNameEmitter.Emit(BodyEmitter.Enclosing()!)} {ReceiverSpelling.Carrier}{(parameters.Length > 0 ? ", " : "")}";

        writer.WriteLine(
            $"{modifiers}{MethodEmitter.EmitReturnType(function)} {LocalNames.Of(function)}"
            + $"({receiver}{parameters})");

        using(writer.Block())
        {
            using var carried = self is null ? null : ReceiverSpelling.Enter(BodyEmitter.Enclosing()!, qualifiesEveryMember: true);
            BodyEmitter.EmitLocalFunctionBody(statement, spell, writer, diagnostics);
        }
    }

    public static string? Receiver(Method function, IMistType enclosing)
    {
        if(function is not { DeclaringType: null, DeclaringBlock: null, Modifiers.IsStatic: false, Body: { } body } || enclosing is not StructType owner
            || !ThisReach.Reaches(body))
        {
            return null;
        }

        return owner.IsReadonly || new ReadonlyInference().IsReadonly(function) ? "in" : "ref";
    }
}