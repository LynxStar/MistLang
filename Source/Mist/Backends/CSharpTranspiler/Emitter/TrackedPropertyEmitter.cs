using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Model.Members;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class TrackedPropertyEmitter
{
    public static void EmitState(Property property, bool isStatic, CSharpWriter writer, string? initializer = null)
    {
        var runtime = ConstructionLowering.Runtime();
        writer.WriteLine($"private {(isStatic ? "static " : "")}{runtime}.State {ConstructionLowering.PropertyState(property)}{initializer};");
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
            writer.WriteLine($"return {runtime}.Return(ǀgetter.Call, {runtime}.Read({storage}, {state}));");
        }
    }

    public static void EmitSetter(string header, Property property, string storage, CSharpWriter writer)
    {
        var runtime = ConstructionLowering.Runtime();
        writer.WriteLine(header);
        using(writer.Block())
        {
            writer.WriteLine($"{storage} = value;");
            var key = ConstructionLowering.SetterKey(property);
            if(!ConstructionLowering.TracksStructProperty(property))
            {
                writer.WriteLine($"{ConstructionLowering.PropertyState(property)} = {runtime}.EnterSetter({key}).HasArgument(0);");
            }
            else
            {
                writer.WriteLine($"if ({runtime}.TryEnterSetter({key}, out var ǀsetter))");
                using(writer.Block())
                {
                    writer.WriteLine("var ǀreceiver = ǀsetter.Receiver;");
                    writer.WriteLine($"{runtime}.State.Install(ref {runtime}.State.Field(ref ǀreceiver, {ConstructionLowering.PropertyKey(property)}), ǀsetter.HasArgument(0));");
                }
            }
        }
    }

    public static void EmitStore(Property property, string propertyName, bool isStatic, CSharpWriter writer)
    {
        if(property.Setter is not { IsAuto: true } setter)
        {
            return;
        }

        var runtime = ConstructionLowering.Runtime();
        var modifiers = isStatic ? "internal static" : "internal";
        var keyword = setter.IsInit ? "init" : "set";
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