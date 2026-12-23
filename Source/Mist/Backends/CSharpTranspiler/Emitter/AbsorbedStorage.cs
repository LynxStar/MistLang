using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// How an ancestor's constructor body names readonly storage once <see cref="StructInitEmitter"/> has made it a
/// method of the absorbing struct. C# writes a readonly field, and any storage of a readonly struct, only from a
/// constructor, so inside that method, and inside a <c>set</c> accessor it calls, the storage is named by reference
/// through <c>Unsafe.AsRef</c>.
/// </summary>
internal sealed class AbsorbedStorage : IDisposable
{
    [ThreadStatic]
    private static AbsorbedStorage? current;

    [ThreadStatic]
    private static (Property Property, string Storage)? written;

    private readonly StructType absorbing;
    private readonly FlattenedStruct flattened;
    private readonly AbsorbedStorage? outer;
    private readonly SortedDictionary<string, string> accessors = new(StringComparer.Ordinal);

    private AbsorbedStorage(StructType absorbing, FlattenedStruct flattened, AbsorbedStorage? outer)
    {
        this.absorbing = absorbing;
        this.flattened = flattened;
        this.outer = outer;
    }

    public static AbsorbedStorage Enter(StructType absorbing, FlattenedStruct flattened)
    {
        current = new AbsorbedStorage(absorbing, flattened, current);
        return current;
    }

    public void Dispose()
    {
        current = outer;
    }

    public static string? Place(object? member)
    {
        return member switch
        {
            _ when current is null || ReceiverSpelling.Carries => null,
            Field { Modifiers.IsStatic: false } field when current.Holds(field) => $"{AsRef}(in this.{IdentifierSpelling.Of(field.Name)})",
            Property property when current.Holds(property) => current.Backing(property),
            _ => null,
        };
    }

    public static IDisposable? EnterSetter(object owner, StructType? absorbing)
    {
        if(owner is not Property property || SetterStorage(property, absorbing) is not { } storage)
        {
            return null;
        }

        var outer = written;
        written = (property, storage);
        return new SetterScope(outer);
    }

    public static string? Written(Property property)
    {
        return written is { } setter && ReferenceEquals(setter.Property, property) ? setter.Storage : null;
    }

    public static string? SetterStorage(Property property, StructType? absorbing)
    {
        return absorbing is { IsReadonly: true } && !ReferenceEquals(absorbing, property.DeclaringType) && property is { Modifiers.IsStatic: false, Setter.IsInit: false }
            && BackingStorage.DeclaredField(property) is { } storage ? $"{AsRef}(in this.{storage})" : null;
    }

    public void EmitAccessors(CSharpWriter writer)
    {
        foreach(var (name, type) in accessors)
        {
            writer.WriteLine($"[{TypeNames.Attribute("System.Runtime.CompilerServices.UnsafeAccessor")}({TypeNames.Of("System.Runtime.CompilerServices.UnsafeAccessorKind")}.Field, Name = \"<{name}>k__BackingField\")]");
            writer.WriteLine($"private static extern ref {type} {Accessor(name)}(ref {TypeEmitter.EmitTypeName(absorbing)} target);");
        }
    }

    private static string AsRef => $"{TypeNames.Of("System.Runtime.CompilerServices.Unsafe")}.AsRef";

    private bool Holds(Field field)
    {
        return FieldEmitter.IsReadonly(field, absorbing.IsReadonly) && flattened.Fields.Any(carried => ReferenceEquals(carried.Field, field));
    }

    private bool Holds(Property property)
    {
        return absorbing.IsReadonly
            && property is { Modifiers.IsStatic: false, Getter.IsAuto: true, Setter: null or { IsAuto: true } }
            && BackingStorage.DeclaredField(property) is null
            && (property.Setter is null || ReadonlySetters.EmitsInit(property, absorbing))
            && !ConstructionLowering.TracksPropertyStorage(property)
            && flattened.Properties.Contains(property);
    }

    private string Backing(Property property)
    {
        accessors[property.Name] = TypeNameEmitter.Emit(property.Type);
        return $"{Accessor(property.Name)}(ref {AsRef}(in this))";
    }

    private static string Accessor(string name)
    {
        return $"{SlotAnchors.Stored}Absorbed{name}";
    }

    private sealed class SetterScope((Property, string)? outer) : IDisposable
    {
        public void Dispose()
        {
            written = outer;
        }
    }
}