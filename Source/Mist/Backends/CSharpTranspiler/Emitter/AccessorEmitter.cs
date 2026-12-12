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
        IMistType? result = null, bool sole = false, StructType? self = null, bool memberReadonly = false)
    {
        var header = Header(accessor, isSetter, isReadonly, sole);

        var structure = owner switch
        {
            Property { Modifiers.IsStatic: false, DeclaringType: StructType type } => self ?? type,
            Indexer { Modifiers.IsStatic: false, DeclaringType: StructType type } => type,
            _ => null,
        };

        using var mutability = ReceiverSpelling.WithReadonly(isReadonly || memberReadonly || structure?.IsReadonly == true);
        if(accessor.Body is { } body)
        {
            writer.WriteLine(header);
            using(writer.Block())
            {
                BodyEmitter.EmitAccessorBlock(body, structure, isReadonly || memberReadonly, isSetter ? ["value"] : [], writer, diagnostics);
            }

            return;
        }

        if(accessor.ExpressionBody is { } expression)
        {
            using var reach = LocalReceiverReach.Enter(expression, structure);
            if(structure is not null && AccessorLocalReceiverLimits.Refuse(expression, structure, diagnostics))
            {
                return;
            }

            using var lifetimes = LifetimeLowering.Enter(expression, owner);
            if(BodyEmitter.NeedsStatements(expression, discarded: isSetter) || BodyEmitter.OwnsPatterns(expression) || LentValues.Within(expression).Count > 0)
            {
                writer.WriteLine(header);

                using(writer.Block())
                {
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

    public static string EmitBodiless(PropertyAccessor accessor, bool isSetter)
    {
        return $"{Header(accessor, isSetter, isReadonly: false)};";
    }

    public static void EmitOverStorage(PropertyAccessor accessor, bool isSetter, bool isReadonly, string storage, CSharpWriter writer, bool sole = false)
    {
        writer.WriteLine($"{Header(accessor, isSetter, isReadonly, sole)} => {(isSetter ? $"{storage} = value" : storage)};");
    }

    public static bool IsBodiless(PropertyAccessor? accessor)
    {
        return accessor is null or { Body: null, ExpressionBody: null };
    }

    private static string Header(PropertyAccessor accessor, bool isSetter, bool isReadonly, bool sole = false)
    {
        var keyword = isSetter
            ? accessor.IsInit ? "init" : "set"
            : "get";

        // Public on an accessor means "whatever the member said", so only a narrowing is spelled.
        var accessibility = !sole && accessor.Accessibility == Accessibility.Private ? "private " : "";

        return $"{accessibility}{(isReadonly ? "readonly " : "")}{keyword}";
    }
}