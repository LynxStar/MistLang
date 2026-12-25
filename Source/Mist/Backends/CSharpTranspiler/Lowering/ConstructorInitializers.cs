using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal static class ConstructorInitializers
{
    // Each application completes its assignment before the next value is evaluated, with values passed
    // as arguments so a ref local or parameter needs no closure capture.
    public static string Apply(NewExpression allocation, Func<Expression, string> render, Func<ObjectInitializerAssignment, string> entering, string? seed = null)
    {
        var constructed = new NewExpression(allocation.Node, allocation.Type, allocation.Arguments,
            allocation.Constructor, [], allocation.ParameterTypes)
        { ContextTypes = allocation.ContextTypes, EmptySpreads = allocation.EmptySpreads, IsLeftToCSharp = allocation.IsLeftToCSharp };
        var result = seed ?? render(constructed);
        var product = TypeNameEmitter.Emit(allocation.Type);

        for(var index = 0; index < allocation.Initializer.Count; index++)
        {
            var entry = allocation.Initializer[index];
            var target = $"__constructed{index}";
            var value = $"__initialized{index}";
            var valueType = TypeNameEmitter.Emit(BodyEmitter.InitializedSlot(entry) ?? entry.Value.Type);
            var init = ReadonlySetters.InitializedBy(allocation, entry);
            var setter = init is null ? TrackedSetter(entry) : null;
            if(setter is not null)
            {
                valueType = $"({valueType}, {ConstructionLowering.Runtime()}.State)";
            }

            var keys = entry.Add is { } add ? ContextKeyWitnesses.Arguments(add, keys: null) : new List<string>();
            keys.Add(value);
            var assignment = init is not null ? InitializerWrites.Entry(allocation, entry, target, value).TrimEnd(';')
                : (setter ?? entry.MemberName) is { } member
                ? $"{target}.{member} = {value}" : $"{HiddenBaseCall.AddTarget(allocation, entry, target)}.Add({string.Join(", ", keys)})";
            result = $"(({TypeNames.Of("System.Func")}<{product}, {valueType}, {product}>)(({target}, {value}) => {{ {assignment}; return {target}; }}))({result}, {entering(entry)})";
        }

        return result;
    }

    public static string? TrackedSetter(ObjectInitializerAssignment entry)
    {
        return entry switch
        {
            { Member: FieldResult { Field: var field }, TargetType: { } type } => TrackedSetter(field, type),
            { Member: PropertyResult { Property: { Setter.IsAuto: true } property } }
                when ConstructionLowering.TracksPropertyStorage(property) => ConstructionLowering.PropertyStore(property),
            _ => null,
        };
    }

    public static Property? ComputedSetter(ObjectInitializerAssignment entry)
    {
        return entry.Member is PropertyResult { Property: var property } && ConstructionLowering.ConstructionSetter(property) is { } setter
            && !AsyncPromotion.IsPromoted(setter)
            ? property : null;
    }

    public static bool UsesReceiverState(ObjectInitializerAssignment entry)
    {
        return StructProperty(entry) is not null || ConstructionLowering.TracksSetterReceiver(ComputedSetter(entry));
    }

    public static Property? StructProperty(ObjectInitializerAssignment entry)
    {
        return entry.Member is PropertyResult { Property: { Setter.IsAuto: true } property } && ConstructionLowering.TracksStructProperty(property)
            ? property : null;
    }

    public static void EmitTrackedSetter(Field field, IMistType type, CSharpWriter writer)
    {
        if(TrackedSetter(field, type) is not { } setter)
        {
            return;
        }

        var runtime = ConstructionLowering.Runtime();
        var payload = IdentifierSpelling.Of(field.Name);
        var state = ConstructionLowering.FieldName(field);
        var end = DropInsertion.ReleasesInstalled(type) ? BodyEmitter.ConstructionRelease(type) : "null";
        writer.WriteLine($"internal ({TypeNameEmitter.Emit(type)}, {runtime}.State) {setter}");
        using(writer.Block())
        {
            writer.WriteLine($"set => {runtime}.Assign({runtime}.Locate(ref this.{payload}, ref this.{state}), value, {end});");
        }
    }

    private static string? TrackedSetter(Field field, IMistType type)
    {
        return !FieldEmitter.IsReadonly(field, field.DeclaringType?.IsReadonly == true)
            && ConstructionLowering.TracksInstance(field, TypeNameEmitter.Closed(type))
            ? $"{ConstructionLowering.FieldName(field)}ǀinit" : null;
    }
}