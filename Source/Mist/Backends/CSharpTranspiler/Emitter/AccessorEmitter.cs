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
        IMistType? result = null, bool sole = false, StructType? self = null, bool memberReadonly = false, string? narrowed = null, bool init = false)
    {
        var header = Header(accessor, isSetter, isReadonly, sole, narrowed, init);

        var structure = owner switch
        {
            Property { Modifiers.IsStatic: false, DeclaringType: StructType type } => self ?? type,
            Indexer { Modifiers.IsStatic: false, DeclaringType: StructType type } => type,
            _ => null,
        };
        var declaring = owner switch
        {
            Property { Modifiers.IsStatic: false } property => property.DeclaringType,
            Indexer { Modifiers.IsStatic: false } indexer => indexer.DeclaringType,
            _ => null,
        };
        var receiving = structure is null ? null : FieldReceiver.Emitting as StructType ?? structure;

        using var defaults = (receiving ?? declaring) is ConcreteType concrete ? DefaultWitnesses.UsingStored(concrete) : null;
        using var mutability = ReceiverSpelling.WithReadonly(isReadonly || memberReadonly || structure?.IsReadonly == true);
        var constructedGetter = !isSetter && ConstructionLowering.TracksGetter(owner) ? owner : null;
        var constructedSetter = isSetter && ConstructionLowering.ConstructionSetter(owner) is not null ? owner : null;
        var returnsRef = !isSetter && ConstructionLowering.GetterModifiers(owner).IsRef;
        if(accessor.Body is { } body)
        {
            writer.WriteLine(header);
            using(writer.Block())
            {
                using var getter = EnterGetterConstruction(constructedGetter, structure, writer);
                using var setter = EnterSetterConstruction(constructedSetter, writer);
                using var slots = SlotReach.OfStructClosures(SlotReach.StructClosureSlots(declaring, body, receiving), writer);
                using var factories = BodyEmitter.EnterFactoryCaptures(BodyEmitter.StructFactoryCaptures(body, receiving), writer);
                using var defaultCaptures = BodyEmitter.CaptureDefaults(BodyEmitter.StructDefaultCaptures(body, receiving), writer);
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
            var captured = SlotReach.StructClosureSlots(declaring, expression, receiving);
            var factories = BodyEmitter.StructFactoryCaptures(expression, receiving);
            var defaultsToCapture = BodyEmitter.StructDefaultCaptures(expression, receiving);
            if(returnsRef || constructedGetter is not null || constructedSetter is not null || factories.Count > 0 || captured.Count > 0 || defaultsToCapture.Count > 0
                || BodyEmitter.StampRegistrations(expression).Count > 0
                || BodyEmitter.NeedsStatements(expression, discarded: isSetter) || BodyEmitter.OwnsPatterns(expression) || LentValues.Within(expression).Count > 0)
            {
                writer.WriteLine(header);

                using(writer.Block())
                {
                    using var getter = EnterGetterConstruction(constructedGetter, structure, writer);
                    using var setter = EnterSetterConstruction(constructedSetter, writer);
                    using var slots = SlotReach.OfStructClosures(captured, writer);
                    using var factoryScope = BodyEmitter.EnterFactoryCaptures(factories, writer);
                    using var defaultCaptures = BodyEmitter.CaptureDefaults(defaultsToCapture, writer);
                    using var stamps = BodyEmitter.RegisterStamps(expression, writer);
                    var lead = isSetter ? null : returnsRef ? "return ref " : "return ";
                    BodyEmitter.EmitOwnedSequenced(expression, lead, result, writer, diagnostics,
                        constructionReturn: constructedGetter is not null && !returnsRef ? ConstructionLowering.CallParameter : null,
                        lendsResult: returnsRef);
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

    private static IDisposable? EnterGetterConstruction(object? member, StructType? structure, CSharpWriter writer)
    {
        if(member is null)
        {
            return null;
        }

        var construction = ConstructionLowering.CallParameter;
        writer.WriteLine($"using var ǀgetter = new {ConstructionLowering.Runtime()}.GetterReturn({ConstructionLowering.GetterKey(member)});");
        writer.WriteLine($"var {construction} = ǀgetter.Call;");
        var receiver = structure is not null && ConstructionLowering.TracksStructFields(structure) ? "ǀaccessorReceiver" : null;
        if(receiver is not null)
        {
            writer.WriteLine($"var {receiver} = {construction}.Receiver;");
        }

        return BodyEmitter.EnterAccessorConstruction(construction, receiver, ConstructionLowering.GetterModifiers(member).ReturnsReadonlyRef);
    }

    private static IDisposable? EnterSetterConstruction(object? member, CSharpWriter writer)
    {
        if(member is null || ConstructionLowering.ConstructionSetter(member)?.ValueParameter is not { } value)
        {
            return null;
        }

        var call = ConstructionLowering.CallParameter;
        var runtime = ConstructionLowering.Runtime();
        var receiver = ConstructionLowering.TracksSetterReceiver(member) ? "ǀaccessorReceiver" : null;
        writer.WriteLine($"var {call} = {runtime}.EnterSetter({ConstructionLowering.SetterKey(member)});");
        if(receiver is not null)
        {
            writer.WriteLine($"var {receiver} = {call}.Receiver;");
        }

        ConstructionLowering.DeclareLambdaParameter(value, call, 0, writer);
        return BodyEmitter.EnterAccessorConstruction(call, receiver);
    }

    public static string EmitBodiless(PropertyAccessor accessor, bool isSetter, string? narrowed = null, bool init = false)
    {
        return $"{Header(accessor, isSetter, isReadonly: false, narrowed: narrowed, init: init)};";
    }

    public static void EmitOverStorage(PropertyAccessor accessor, bool isSetter, bool isReadonly, string storage, CSharpWriter writer, bool sole = false, string? narrowed = null, bool init = false)
    {
        writer.WriteLine($"{Header(accessor, isSetter, isReadonly, sole, narrowed, init)} => {(isSetter ? $"{storage} = value" : storage)};");
    }

    public static bool IsBodiless(PropertyAccessor? accessor)
    {
        return accessor is null or { Body: null, ExpressionBody: null };
    }

    internal static string Header(PropertyAccessor accessor, bool isSetter, bool isReadonly, bool sole = false, string? narrowed = null, bool init = false)
    {
        var keyword = isSetter
            ? init || accessor.IsInit ? "init" : "set"
            : "get";

        // Public on an accessor means "whatever the member said", so only a narrowing is spelled.
        var accessibility = !sole && accessor.Accessibility == Accessibility.Private ? narrowed ?? "private " : "";

        return $"{accessibility}{(isReadonly ? "readonly " : "")}{keyword}";
    }
}