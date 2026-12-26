using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal static partial class ConstructionLowering
{
    public static PropertyAccessor? Getter(object? member)
    {
        return member switch
        {
            Property { DeclaringType.Assembly.HasMistSource: true, IsSupplied: false } property => property.Getter,
            Indexer { DeclaringType.Assembly.HasMistSource: true, IsSupplied: false } indexer => indexer.Getter,
            _ => null,
        };
    }

    public static MemberModifiers GetterModifiers(object? member)
    {
        return member switch
        {
            Property property => property.Modifiers,
            Indexer indexer => indexer.Modifiers,
            _ => default,
        };
    }

    public static bool TracksGetter(object member)
    {
        return Getter(member) is { } getter
            && (Carries(TypeNameEmitter.Closed(AccessorType(member))) || TracksStackOwner(TypeNameEmitter.Closed(AccessorType(member))) || projectedReturns?.Contains(member) == true)
            && (!AccessorEmitter.IsBodiless(getter) || (member is Property stored && TracksPropertyStorage(stored))
                || (GetterModifiers(member).IsRef && UsesBoxedAccessorReceiver(member)));
    }

    private static IMistType AccessorType(object member)
    {
        return member is Property property ? property.Type : ((Indexer)member).Type;
    }

    public static bool UsesGetterResult(object member)
    {
        return Getter(member) is { } getter && !AsyncPromotion.IsPromoted(getter)
            && (!AccessorEmitter.IsBodiless(getter) || (member is Property property
                && (property.DeclaringType is AbstractType || TracksPropertyStorage(property)))
                || member is Indexer { DeclaringType: AbstractType });
    }

    public static bool TracksPropertyStorage(Property property)
    {
        return property is
        {
            DeclaringType: ConcreteType { IsSupplied: false, Assembly.HasMistSource: true },
            Modifiers.IsRef: false, IsSupplied: false,
            ProjectedParameter: null,
        }
            && (property.Modifiers.IsStatic || property.DeclaringType is ClassType
                || (property.DeclaringType is StructType structure && TracksOwner(structure)))
            && ((property.HasBackingStorage && BodyEmitter.ReturnsConstruction(property.Type))
                || ((property.Getter is { IsAuto: true } || property.Setter is { IsAuto: true })
                    && property is { Modifiers.IsStatic: false, DeclaringType: StructType owner } && TracksOwner(owner)));
    }

    public static bool TracksStructProperty(Property property)
    {
        return property is { Modifiers.IsStatic: false, DeclaringType: StructType } && TracksPropertyStorage(property);
    }

    public static PropertyAccessor? ConstructionSetter(object? member)
    {
        var setter = member switch
        {
            Property
            {
                DeclaringType: ConcreteType { IsSupplied: false, Assembly.HasMistSource: true },
                Modifiers.IsRef: false, IsSupplied: false
            } property => property.Setter,
            Indexer
            {
                DeclaringType: ConcreteType { IsSupplied: false, Assembly.HasMistSource: true },
                Modifiers.IsRef: false, IsSupplied: false
            } indexer => indexer.Setter,
            _ => null,
        };
        return setter is { IsAuto: false, ValueParameter: { } value }
            && (Carries(value.Type) || TracksStackOwner(value.Type) || TracksSetterReceiver(member)) ? setter : null;
    }

    public static bool TracksSetterReceiver(object? member)
    {
        return member switch
        {
            Property { Modifiers.IsStatic: false, DeclaringType: StructType structure } => TracksOwner(structure),
            Indexer { Modifiers.IsStatic: false, DeclaringType: StructType structure } => TracksOwner(structure),
            _ => false,
        };
    }

    public static bool TracksSetterCall(object? member)
    {
        return ConstructionSetter(member) is not null || member switch
        {
            Property
            {
                DeclaringType: AbstractType { Assembly.HasMistSource: true }, Modifiers.IsRef: false, IsSupplied: false,
                Setter: not null
            } property => Carries(TypeNameEmitter.Closed(property.Type)),
            Indexer
            {
                DeclaringType: AbstractType { Assembly.HasMistSource: true }, Modifiers.IsRef: false, IsSupplied: false,
                Setter: not null
            } indexer => Carries(TypeNameEmitter.Closed(indexer.Type)),
            _ => false,
        };
    }

    public static bool AcceptsSetterState(object? member)
    {
        return TracksSetterCall(member)
            || (member is Property { Setter.IsAuto: true } property && TracksPropertyStorage(property));
    }

    public static bool UsesBoxedAccessorReceiver(object member)
    {
        return member is Property { DeclaringType: AbstractType { Assembly.HasMistSource: true }, Modifiers.IsStatic: false }
            or Indexer { DeclaringType: AbstractType { Assembly.HasMistSource: true }, Modifiers.IsStatic: false };
    }

    public static string SetterKey(object member)
    {
        // An implicit implementation receives calls made through the abstract member's name.
        return member is Property property ? $"\"property.{property.Name}\"" : "\"indexer\"";
    }

    public static string PropertyKey(Property property)
    {
        return $"\"{property.DeclaringType?.FullyQualifiedName}.property.{BackingStorage.MemberName(property)}\"";
    }

    public static string PropertyState(Property property)
    {
        return $"ǀconstructedProperty_{BackingStorage.MemberName(property)}";
    }

    public static string PropertyStore(Property property)
    {
        return $"ǀstoreProperty_{BackingStorage.MemberName(property)}";
    }

    public static string GetterKey(object member)
    {
        return member is Property property ? $"\"{property.Name}\"" : "\"[]\"";
    }

    public static string ForwardGetter(Property target, Property source, string access)
    {
        return ForwardedRead(target, source, access) is { } read ? $"get {{ {read} }}" : $"get => {access};";
    }

    public static string? ForwardedRead(Property target, Property source, string access)
    {
        if(!Carries(TypeNameEmitter.Closed(target.Type)) || !UsesGetterResult(source) || target.Name == source.Name)
        {
            return null;
        }

        var runtime = Runtime();
        var type = TypeNameEmitter.Emit(target.Type);
        var key = GetterKey(source);
        var before = TracksSetterReceiver(source) || UsesBoxedAccessorReceiver(source) ? $"{key}, ǀgetter.Call.Receiver" : "";
        return $"using var ǀgetter = new {runtime}.GetterReturn({GetterKey(target)}); "
            + $"return {runtime}.Return(ǀgetter.Call, {runtime}.GetterResult<{type}>({runtime}.BeforeGetter({before}), {access}, {key}));";
    }

    public static string ForwardSetter(Property target, Property source, string access)
    {
        var keyword = target.Setter is { IsInit: true } && source.Setter is { IsInit: true } ? "init" : "set";
        return $"{keyword} => {ForwardedWrite(target, source, access)};";
    }

    public static string ForwardedWrite(Property target, Property source, string access)
    {
        if(target.Name == source.Name || !AcceptsSetterState(target) || !AcceptsSetterState(source))
        {
            return $"{access} = value";
        }

        var runtime = Runtime();
        return $"{access} = {runtime}.ForwardSetter(value, {SetterKey(target)}, {SetterKey(source)})";
    }

    private static void EmitPropertyState(CSharpWriter writer)
    {
        var table = TypeNames.Of("System.Runtime.CompilerServices.ConditionalWeakTable");
        writer.WriteLine($"private static readonly {table}<object, Flag> boxedReceivers = new();");
        writer.WriteLine("public static T RecordBox<T>(T box, State state) where T : class");
        using(writer.Block())
        {
            writer.WriteLine("boxedReceivers.Add(box, new Flag(state));");
            writer.WriteLine("return box;");
        }

        writer.WriteLine("public static State BoxedReceiver(object? receiver)");
        using(writer.Block())
        {
            writer.WriteLine("if (receiver is null || !receiver.GetType().IsValueType) { return true; }");
            writer.WriteLine("var slot = boxedReceivers.GetValue(receiver, static _ => new Flag(true));");
            writer.WriteLine("return State.Alias(slot);");
        }

        writer.WriteBlankLine();
        var threadStatic = TypeNames.Attribute("System.ThreadStatic");
        writer.WriteLine($"[{threadStatic}] private static ulong getterVersion;");
        writer.WriteLine($"[{threadStatic}] private static string? getterKey;");
        writer.WriteLine($"[{threadStatic}] private static State getterState;");
        writer.WriteLine($"[{threadStatic}] private static string? receiverKey;");
        writer.WriteLine($"[{threadStatic}] private static State receiverState;");
        writer.WriteLine("public static ulong BeforeGetter() => getterVersion;");
        writer.WriteLine("public static ulong BeforeGetter(string key, State receiver)");
        using(writer.Block())
        {
            writer.WriteLine("receiverKey = key;");
            writer.WriteLine("receiverState = receiver;");
            writer.WriteLine("return getterVersion;");
        }

        writer.WriteLine("public static (T Value, State Constructed) StoreProperty<T>((T Value, State Constructed) value, ref State receiver, string key)");
        using(writer.Block())
        {
            writer.WriteLine("_ = StageSetter(value, key, State.Share(ref receiver), out _);");
            writer.WriteLine("return value;");
        }

        writer.WriteLine("public static T IndexReceiver<T>(T index, string key, State receiver)");
        using(writer.Block())
        {
            writer.WriteLine("_ = BeforeGetter(key, receiver);");
            writer.WriteLine("return index;");
        }

        writer.WriteLine("private static Call EnterGetter(string key)");
        using(writer.Block())
        {
            writer.WriteLine("var call = Call.Create();");
            writer.WriteLine("if (receiverKey == key) { call = call.WithReceiver(receiverState); }");
            writer.WriteLine("receiverKey = null;");
            writer.WriteLine("receiverState = default;");
            writer.WriteLine("return call;");
        }

        writer.WriteLine("private static State TakeGetterState(ulong before, string key)");
        using(writer.Block())
        {
            writer.WriteLine("var state = before != getterVersion && key == getterKey ? getterState : (State)true;");
            writer.WriteLine("receiverKey = null;");
            writer.WriteLine("receiverState = default;");
            writer.WriteLine("getterKey = null;");
            writer.WriteLine("getterState = default;");
            writer.WriteLine("return state;");
        }

        writer.WriteLine("public static (T Value, State Constructed) GetterResult<T>(ulong before, T value, string key) => Read(value, TakeGetterState(before, key));");
        writer.WriteLine("public static ReadonlyLocation<T> ReadonlyGetterLocation<T>(ulong before, in T value, string key)");
        using(writer.Block())
        {
            writer.WriteLine("var call = Call.Create();");
            writer.WriteLine("call.Returned(TakeGetterState(before, key));");
            writer.WriteLine("return ReadonlyResultLocation(call, in value);");
        }

        writer.WriteLine("public static Location<T> GetterLocation<T>(ulong before, ref T value, string key)");
        using(writer.Block())
        {
            writer.WriteLine("var call = Call.Create();");
            writer.WriteLine("call.Returned(TakeGetterState(before, key));");
            writer.WriteLine("return Locate(ref value, ref call.ResultReference);");
        }

        writer.WriteBlankLine();
        // A native getter publishes after its cleanup, which can itself read another getter.
        writer.WriteLine($"public readonly struct GetterReturn(string key) : {TypeNames.Of("System.IDisposable")}");
        using(writer.Block())
        {
            writer.WriteLine("public Call Call { get; } = EnterGetter(key);");
            writer.WriteLine("public void Dispose()");
            using(writer.Block())
            {
                writer.WriteLine("getterVersion = unchecked(getterVersion + 1);");
                writer.WriteLine("getterKey = key;");
                writer.WriteLine("getterState = Call.ReturnConstructed;");
            }
        }

        writer.WriteBlankLine();
        writer.WriteLine($"[{threadStatic}] private static (string? Key, Call Call) stagedSetter;");
        writer.WriteLine("public static T StageSetter<T>((T Value, State Constructed) value, string key, State receiver, out (T Value, State Constructed) result)");
        using(writer.Block())
        {
            writer.WriteLine("result = value;");
            writer.WriteLine("var call = Call.Create().WithReceiver(receiver);");
            writer.WriteLine("var argument = call.Argument(0, value);");
            writer.WriteLine("stagedSetter = (key, call);");
            writer.WriteLine("return argument;");
        }

        writer.WriteLine("public static Call EnterSetter(string key, out Call call) => call = EnterSetter(key);");
        writer.WriteLine("public static Call EnterSetter(string key) => TryEnterSetter(key, out var call) ? call : default;");
        writer.WriteLine("public static bool TryEnterSetter(string key, out Call call)");
        using(writer.Block())
        {
            writer.WriteLine("var staged = stagedSetter;");
            writer.WriteLine("stagedSetter = default;");
            writer.WriteLine("call = staged.Call;");
            writer.WriteLine("return staged.Key == key;");
        }

        writer.WriteLine("public static T ForwardSetter<T>(T value, string from, string to)");
        using(writer.Block())
        {
            writer.WriteLine("if (stagedSetter.Key == from) { stagedSetter.Key = to; }");
            writer.WriteLine("return value;");
        }

        writer.WriteBlankLine();
    }
}