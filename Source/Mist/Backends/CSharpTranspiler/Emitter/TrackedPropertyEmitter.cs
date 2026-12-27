using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class TrackedPropertyEmitter
{
    public static void EmitState(Property property, bool isStatic, CSharpWriter writer, string? initializer = null)
    {
        var runtime = ConstructionLowering.Runtime();
        writer.WriteLine($"{BackingStorage.Accessibility(property)} {(isStatic ? "static " : "")}{runtime}.State {ConstructionLowering.PropertyState(property)}{initializer};");
    }

    public static void EmitGetter(string header, Property property, string storage, CSharpWriter writer)
    {
        var runtime = ConstructionLowering.Runtime();
        var state = ConstructionLowering.TracksStructProperty(property)
            ? $"ǀgetter.Call.Receiver.Field({ConstructionLowering.PropertyKey(property)})" : ConstructionLowering.PropertyState(property);
        writer.WriteLine(header);
        using(writer.Block())
        {
            writer.WriteLine($"using var ǀgetter = new {runtime}.GetterReturn({ConstructionLowering.GetterKey(property)});");
            writer.WriteLine(IsStackOwner(property) ? $"return {runtime}.ReadOwner(ǀgetter.Call, {storage}, {state});"
                : $"return {runtime}.Return(ǀgetter.Call, {runtime}.Read({storage}, {state}));");
        }
    }

    private static bool IsStackOwner(Property property)
    {
        return ConstructionLowering.TracksStackOwner(TypeNameEmitter.Closed(property.Type));
    }

    public static bool Replaces(Property property)
    {
        return property is { DeclaringType: ConcreteType, Setter.IsAuto: true }
            && LocalLifetimes.IsRelevant(EmissionFlow.Graphs, TypeNameEmitter.Closed(property.Type));
    }

    public static void EmitSetter(string header, Property property, string storage, CSharpWriter writer)
    {
        writer.WriteLine(header);
        using(writer.Block())
        {
            var tracked = ConstructionLowering.TracksPropertyStorage(property);
            var replaces = Replaces(property);
            if(!tracked)
            {
                writer.WriteLine($"{BodyEmitter.ReplacementStore(storage, "value", property.Type)};");
                return;
            }

            var runtime = ConstructionLowering.Runtime();
            var key = ConstructionLowering.SetterKey(property);
            var structure = ConstructionLowering.TracksStructProperty(property);
            var stackOwner = IsStackOwner(property);
            var carries = stackOwner || ConstructionLowering.Carries(TypeNameEmitter.Closed(property.Type));
            var store = replaces && !carries ? BodyEmitter.ReplacementStore(storage, "value", property.Type) : $"{storage} = value";
            if(structure)
            {
                writer.WriteLine($"if (!{runtime}.TryEnterSetter({key}, out var ǀsetter))");
                using(writer.Block())
                {
                    writer.WriteLine($"{store};");
                    writer.WriteLine("return;");
                }

                writer.WriteLine("var ǀreceiver = ǀsetter.Receiver;");
            }
            else
            {
                writer.WriteLine($"var ǀsetter = {runtime}.EnterSetter({key});");
            }

            var state = structure ? $"{runtime}.State.Field(ref ǀreceiver, {ConstructionLowering.PropertyKey(property)})"
                : ConstructionLowering.PropertyState(property);
            if(replaces && carries)
            {
                var end = BodyEmitter.ConstructionRelease(property.Type);
                writer.WriteLine(stackOwner ? $"{runtime}.AssignOwner(ref {storage}, ref {state}, ǀsetter.Passed(0), value, {end});"
                    : $"{runtime}.Assign({runtime}.Locate(ref {storage}, ref {state}), (value, ǀsetter.HasArgument(0)), {end});");
                return;
            }

            writer.WriteLine($"{store};");
            writer.WriteLine($"{runtime}.State.Install(ref {state}, ǀsetter.HasArgument(0));");
        }
    }

    public static void EmitStore(Property property, string propertyName, bool isStatic, bool init, CSharpWriter writer)
    {
        if(property.Setter is not { IsAuto: true } || IsStackOwner(property))
        {
            return;
        }

        var runtime = ConstructionLowering.Runtime();
        var modifiers = isStatic ? "internal static" : "internal";
        var keyword = init ? "init" : "set";
        var target = isStatic ? propertyName : $"this.{propertyName}";
        writer.WriteLine($"{modifiers} ({TypeNameEmitter.Emit(property.Type)} Value, {runtime}.State Constructed) {ConstructionLowering.PropertyStore(property)}");
        using(writer.Block())
        {
            writer.WriteLine(keyword);
            using(writer.Block())
            {
                var value = ConstructionLowering.TracksStructProperty(property) ? "value.Value"
                    : $"{runtime}.StageSetter(value, {ConstructionLowering.SetterKey(property)}, true, out _)";
                writer.WriteLine($"{target} = {value};");
            }
        }
    }
}