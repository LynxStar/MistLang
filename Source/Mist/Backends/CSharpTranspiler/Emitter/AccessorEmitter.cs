using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class AccessorEmitter
{
    /// <param name="isSetter">
    /// Which half of the member this is. Not derivable from the accessor, whose shape is identical
    /// for a getter and a setter -- only the member knows which slot it filled.
    /// </param>
    public static void Emit(
        PropertyAccessor accessor,
        bool isSetter,
        bool isReadonly,
        CSharpWriter writer,
        DiagnosticBag diagnostics,
        IMistType? result = null,
        IReadOnlyList<string>? prologue = null,
        IEnumerable<string>? parameterNames = null)
    {
        var header = Header(accessor, isSetter, isReadonly);

        if(accessor.Body is { } body)
        {
            writer.WriteLine(header);
            using(writer.Block())
            {
                EmitPrologue(prologue, writer);
                var names = parameterNames ?? [];
                BodyEmitter.EmitBlock(body, isSetter ? names.Append("value") : names, writer, diagnostics);
            }

            return;
        }

        if(accessor.ExpressionBody is { } expression && (prologue is { Count: > 0 } || BodyEmitter.NeedsStatements(expression, discarded: isSetter)))
        {
            writer.WriteLine(header);

            using(writer.Block())
            {
                EmitPrologue(prologue, writer);
                BodyEmitter.EmitSequenced(expression, isSetter ? null : "return ", writer, diagnostics, slot: result);
            }

            return;
        }

        if(accessor.ExpressionBody is { } expressionBody)
        {
            writer.Write($"{header} => ");
            BodyEmitter.EmitEntering(expressionBody, result, writer, diagnostics);
            writer.Append(";");
            writer.AppendLine();
            return;
        }

        writer.WriteLine($"{header};");
    }

    private static void EmitPrologue(IReadOnlyList<string>? prologue, CSharpWriter writer)
    {
        foreach(var line in prologue ?? [])
        {
            writer.WriteLine(line);
        }
    }

    public static string EmitBodiless(PropertyAccessor accessor, bool isSetter)
    {
        return $"{Header(accessor, isSetter, isReadonly: false)};";
    }

    public static void EmitOverStorage(PropertyAccessor accessor, bool isSetter, bool isReadonly, string storage, CSharpWriter writer)
    {
        writer.WriteLine($"{Header(accessor, isSetter, isReadonly)} => {(isSetter ? $"{storage} = value" : storage)};");
    }

    public static bool IsBodiless(PropertyAccessor? accessor)
    {
        return accessor is null or { Body: null, ExpressionBody: null };
    }

    private static string Header(PropertyAccessor accessor, bool isSetter, bool isReadonly)
    {
        var keyword = isSetter
            ? accessor.IsInit ? "init" : "set"
            : "get";

        // Public on an accessor means "whatever the member said", so only a narrowing is spelled.
        var accessibility = accessor.Accessibility == Accessibility.Private ? "private " : "";

        return $"{accessibility}{(isReadonly ? "readonly " : "")}{keyword}";
    }
}