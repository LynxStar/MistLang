using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class AccessorEmitter
{
    /// <param name="isSetter">Not derivable from the accessor: a bodiless one has the same shape in either slot.</param>
    public static void Emit(
        PropertyAccessor accessor,
        object owner,
        bool isSetter,
        bool isReadonly,
        CSharpWriter writer,
        DiagnosticBag diagnostics,
        IMistType? result = null, string access = "", StructType? self = null, bool memberReadonly = false, bool? init = null)
    {
        var header = Header(accessor, isSetter, isReadonly, access, init);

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

        if(receiving is not null && RefStructMembers.Boxed(EmissionFlow.Graphs.Clones, receiving, owner, accessor) is not null)
        {
            writer.WriteLine($"{header} => {BodyEmitter.UnreachedBody()};");
            return;
        }

        using var defaults = (receiving ?? declaring) is ConcreteType concrete ? DefaultWitnesses.UsingStored(concrete) : null;
        using var naming = BodyEmitter.EnterAccessorBody((receiving ?? declaring) as ConcreteType, declaring);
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
                BodyEmitter.EmitIndexReceipt(owner, body, writer, received => BodyEmitter.EmitAccessorBlock(
                    body, structure, declaring as StructType, isReadonly || memberReadonly, isSetter ? ["value"] : [], received, diagnostics));
            }

            return;
        }

        if(accessor.ExpressionBody is { } expression)
        {
            ShiftedPackElements.Refuse(isSetter ? null : new ReturnStatement(expression, result), diagnostics);
            using var reach = LocalReceiverReach.Enter(expression, structure);
            if(structure is not null && AccessorLocalReceiverLimits.Refuse(expression, structure, diagnostics))
            {
                return;
            }

            using var lifetimes = LifetimeLowering.Enter(expression, owner);
            var captured = SlotReach.StructClosureSlots(declaring, expression, receiving);
            var factories = BodyEmitter.StructFactoryCaptures(expression, receiving);
            var defaultsToCapture = BodyEmitter.StructDefaultCaptures(expression, receiving);
            if(returnsRef || BodyEmitter.ReceivesIndex(owner) || constructedGetter is not null || constructedSetter is not null || factories.Count > 0 || captured.Count > 0 || defaultsToCapture.Count > 0
                || BodyEmitter.StampRegistrations(expression).Count > 0
                || BodyEmitter.NeedsStatements(expression, discarded: isSetter) || BodyEmitter.OwnsPatterns(expression) || LifetimeLowering.Lends(expression))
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
                    BodyEmitter.EmitIndexReceipt(owner, expression, writer, received => BodyEmitter.EmitOwnedSequenced(expression, lead, result, received, diagnostics,
                        constructionReturn: constructedGetter is not null && !returnsRef ? ConstructionLowering.CallParameter : null,
                        lendsResult: returnsRef));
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

    public static string EmitBodiless(PropertyAccessor accessor, bool isSetter, string access, bool? init = null)
    {
        return $"{Header(accessor, isSetter, isReadonly: false, access, init)};";
    }

    public static void EmitOverStorage(PropertyAccessor accessor, bool isSetter, bool isReadonly, string storage, CSharpWriter writer, string access, bool? init = null)
    {
        writer.WriteLine($"{Header(accessor, isSetter, isReadonly, access, init)} => {(isSetter ? $"{storage} = value" : storage)};");
    }

    public static bool IsBodiless(PropertyAccessor? accessor)
    {
        return accessor is null or { Body: null, ExpressionBody: null };
    }

    internal static string Header(PropertyAccessor accessor, bool isSetter, bool isReadonly, string access, bool? init = null)
    {
        var keyword = isSetter
            ? init ?? accessor.IsInit ? "init" : "set"
            : "get";

        return $"{access}{(isReadonly ? "readonly " : "")}{keyword}";
    }
}