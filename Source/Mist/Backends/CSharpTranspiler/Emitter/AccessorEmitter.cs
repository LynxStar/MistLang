using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class AccessorEmitter
{
    /// <param name="isSetter">
    /// Which half of the member this is. Not derivable from the accessor, whose shape is identical
    /// for a getter and a setter -- only the member knows which slot it filled.
    /// </param>
    public static void Emit(
        PropertyAccessor accessor,
        object owner,
        bool isSetter,
        bool isReadonly,
        CSharpWriter writer,
        DiagnosticBag diagnostics,
        IMistType? result = null,
        string? narrowed = null)
    {
        var header = Header(accessor, isSetter, isReadonly, narrowed);
        var declaring = owner switch
        {
            Property { Modifiers.IsStatic: false } property => property.DeclaringType,
            Indexer { Modifiers.IsStatic: false } indexer => indexer.DeclaringType,
            _ => null,
        };
        var receiving = declaring is StructType source ? FieldReceiver.Emitting as StructType ?? source : null;

        if(accessor.Body is { } body)
        {
            writer.WriteLine(header);
            using(writer.Block())
            {
                using var slots = SlotReach.OfStructClosures(SlotReach.StructClosureSlots(declaring, body, receiving), writer);
                using var factories = BodyEmitter.EnterFactoryCaptures(BodyEmitter.StructFactoryCaptures(body, receiving), writer);
                BodyEmitter.EmitBlock(body, isSetter ? ["value"] : [], writer, diagnostics);
            }

            return;
        }

        if(accessor.ExpressionBody is { } expression)
        {
            using var lifetimes = LifetimeLowering.Enter(expression, owner);
            var captured = SlotReach.StructClosureSlots(declaring, expression, receiving);
            var factories = BodyEmitter.StructFactoryCaptures(expression, receiving);
            if(factories.Count > 0 || captured.Count > 0 || BodyEmitter.NeedsStatements(expression, discarded: isSetter) || BodyEmitter.OwnsPatterns(expression) || LentValues.Within(expression).Count > 0)
            {
                writer.WriteLine(header);

                using(writer.Block())
                {
                    using var slots = SlotReach.OfStructClosures(captured, writer);
                    using var factoryScope = BodyEmitter.EnterFactoryCaptures(factories, writer);
                    BodyEmitter.EmitOwnedSequenced(expression, isSetter ? null : "return ", result, writer, diagnostics);
                }

                return;
            }

            writer.Write($"{header} => ");
            BodyEmitter.EmitEntering(expression, result, writer, diagnostics);
            writer.Append(";");
            writer.AppendLine();
            return;
        }

        writer.WriteLine($"{header};");
    }

    public static string EmitBodiless(PropertyAccessor accessor, bool isSetter, string? narrowed = null)
    {
        return $"{Header(accessor, isSetter, isReadonly: false, narrowed)};";
    }

    public static void EmitOverStorage(PropertyAccessor accessor, bool isSetter, bool isReadonly, string storage, CSharpWriter writer, string? narrowed = null)
    {
        writer.WriteLine($"{Header(accessor, isSetter, isReadonly, narrowed)} => {(isSetter ? $"{storage} = value" : storage)};");
    }

    public static bool IsBodiless(PropertyAccessor? accessor)
    {
        return accessor is null or { Body: null, ExpressionBody: null };
    }

    private static string Header(PropertyAccessor accessor, bool isSetter, bool isReadonly, string? narrowed)
    {
        var keyword = isSetter
            ? accessor.IsInit ? "init" : "set"
            : "get";

        // Public on an accessor means "whatever the member said", so only a narrowing is spelled.
        var accessibility = accessor.Accessibility == Accessibility.Private ? narrowed ?? "private " : "";

        return $"{accessibility}{(isReadonly ? "readonly " : "")}{keyword}";
    }
}