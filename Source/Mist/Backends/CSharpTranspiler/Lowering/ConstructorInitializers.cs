using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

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
            if(init is null && TrackedSetter(entry) is not null && !StoresOwner(entry))
            {
                valueType = $"({valueType}, {ConstructionLowering.Runtime()}.State)";
            }

            var keys = entry.Add is { } add ? ContextKeyWitnesses.Arguments(add, keys: null) : new List<string>();
            keys.Add(value);
            var assignment = init is not null ? InitializerWrites.Entry(allocation, entry, target, value).TrimEnd(';')
                : (StoreName(entry) ?? entry.MemberName) is { } member
                ? $"{target}.{member} = {value}" : $"{HiddenBaseCall.AddTarget(allocation, entry, target)}.Add({string.Join(", ", keys)})";
            result = $"(({TypeNames.Of("System.Func")}<{product}, {valueType}, {product}>)(({target}, {value}) => {{ {assignment}; return {target}; }}))({result}, {entering(entry)})";
        }

        return result;
    }

    public static string? StoreName(ObjectInitializerAssignment entry)
    {
        return TrackedSetter(entry) ?? (entry.Member is FieldResult { Field: var field } ? ReplacementSetter(field) : null);
    }

    private static string? ReplacementSetter(Field field)
    {
        return field is
        {
            DeclaringType: ConcreteType { IsIntrinsic: false, Assembly.HasMistSource: true, IsReadonly: false },
            Modifiers: { IsStatic: false, IsIntrinsic: false, IsReadonly: false },
        }
            && (OptionalUnion.InnerType(field.Type) is not null || TypeNameEmitter.IsReferenceKind(field.Type))
            && LocalLifetimes.IsRelevant(field.Type)
            ? $"{ConstructionLowering.FieldName(field)}ǀinit" : null;
    }

    public static string? TrackedSetter(ObjectInitializerAssignment entry)
    {
        return entry switch
        {
            { Member: FieldResult { Field: var field }, TargetType: { } type } => TrackedSetter(field, type),
            { Member: PropertyResult { Property: { Setter.IsAuto: true } property } }
                when ConstructionLowering.TracksPropertyStorage(property)
                => StoresOwner(entry) ? IdentifierSpelling.Of(property.Name) : ConstructionLowering.PropertyStore(property),
            _ => null,
        };
    }

    public static bool StoresOwner(ObjectInitializerAssignment entry)
    {
        return entry.TargetType is { } type && ConstructionLowering.TracksStackOwner(TypeNameEmitter.Closed(type));
    }

    public static Property? ComputedSetter(ObjectInitializerAssignment entry)
    {
        return entry.Member is PropertyResult { Property: var property } && ConstructionLowering.ConstructionSetter(property) is { } setter
            && !AsyncPromotion.IsPromoted(setter)
            ? property : null;
    }

    public static bool UsesReceiverState(ObjectInitializerAssignment entry)
    {
        return ReceiverKey(entry) is not null || ConstructionLowering.TracksSetterReceiver(ComputedSetter(entry));
    }

    public static string? ReceiverKey(ObjectInitializerAssignment entry)
    {
        return entry switch
        {
            { Member: PropertyResult { Property: { Setter.IsAuto: true } property } }
                when ConstructionLowering.TracksStructProperty(property) => ConstructionLowering.SetterKey(property),
            { Member: FieldResult { Field: { DeclaringType: StructType } field }, TargetType: { } type }
                when TrackedSetter(field, type) is not null => ConstructionLowering.FieldKey(field),
            _ => null,
        };
    }

    public static void EmitFieldSetter(Field field, IMistType type, bool inReadonlyType, CSharpWriter writer)
    {
        if(FieldEmitter.IsReadonly(field, inReadonlyType))
        {
            return;
        }

        var payload = IdentifierSpelling.Of(field.Name);
        var access = UnionSpecialization.Admits(type, Accessibility.Internal, field.DeclaringType!)
            ? "internal " : MemberAccessibility.Spell(field.Modifiers.Accessibility, field.DeclaringType, field);
        if(TrackedSetter(field, type) is not { } setter)
        {
            if(ReplacementSetter(field) is { } replacement)
            {
                writer.WriteLine($"{access}{TypeNameEmitter.Emit(type)} {replacement}");
                using(writer.Block())
                {
                    writer.WriteLine($"set => {BodyEmitter.ReplacementStore($"this.{payload}", "value", type)};");
                }
            }

            return;
        }

        var runtime = ConstructionLowering.Runtime();
        var state = ConstructionLowering.FieldName(field);
        var end = DropInsertion.ReleasesInstalled(type) ? BodyEmitter.ConstructionRelease(type) : "null";
        var stackOwner = ConstructionLowering.TracksStackOwner(TypeNameEmitter.Closed(type));
        writer.WriteLine(stackOwner ? $"{access}{TypeNameEmitter.Emit(type)} {setter}" : $"{access}({TypeNameEmitter.Emit(type)}, {runtime}.State) {setter}");
        using(writer.Block())
        {
            if(field.DeclaringType is StructType)
            {
                var key = ConstructionLowering.FieldKey(field);
                writer.WriteLine("set");
                using(writer.Block())
                {
                    writer.WriteLine($"if (!{runtime}.TryEnterSetter({key}, out var ǀsetter)) {{ this.{payload} = value{(stackOwner ? "" : ".Item1")}; return; }}");
                    writer.WriteLine("var ǀreceiver = ǀsetter.Receiver;");
                    writer.WriteLine(stackOwner ? $"{runtime}.AssignOwner(ref this.{payload}, ref {runtime}.State.Field(ref ǀreceiver, {key}), ǀsetter.Passed(0), value, {end});"
                        : $"{runtime}.Assign({runtime}.Locate(ref this.{payload}, ref {runtime}.State.Field(ref ǀreceiver, {key})), value, {end});");
                }

                return;
            }

            writer.WriteLine($"set => {runtime}.Assign({runtime}.Locate(ref this.{payload}, ref this.{state}), value, {end});");
        }
    }

    private static string? TrackedSetter(Field field, IMistType type)
    {
        return !FieldEmitter.IsReadonly(field, field.DeclaringType?.IsReadonly == true)
            && (ConstructionLowering.TracksInstance(field, TypeNameEmitter.Closed(type)) || ConstructionLowering.TracksStructField(field, TypeNameEmitter.Closed(type)))
            ? $"{ConstructionLowering.FieldName(field)}ǀinit" : null;
    }
}