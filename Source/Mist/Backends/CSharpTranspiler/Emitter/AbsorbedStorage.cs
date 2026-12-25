using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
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

    private readonly StructType absorbing;
    private readonly FlattenedStruct flattened;
    private readonly AbsorbedStorage? outer;
    private readonly SortedDictionary<string, string> accessors = new(StringComparer.Ordinal);
    private readonly HashSet<string> written = new(StringComparer.Ordinal);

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

    public AbsorbedStorage? Resume(Property property)
    {
        var writesField = property is { Modifiers.IsStatic: false, Setter.IsInit: false } && !ReferenceEquals(property.DeclaringType, absorbing) && BackingStorage.DeclaredField(property) is not null;
        if(!absorbing.IsReadonly || (!writesField && !ReadonlySetters.SettableByAncestors(property, absorbing)))
        {
            return null;
        }

        current = this;
        return this;
    }

    public void Dispose()
    {
        current = outer;
    }

    public static string? Declared(Property property)
    {
        return current is { absorbing.IsReadonly: true } && !property.Modifiers.IsStatic && !ReceiverSpelling.Carries && BackingStorage.DeclaredField(property) is { } storage
            ? $"{AsRef}(in this.{storage})" : null;
    }

    public static string? Place(object? member)
    {
        return member switch
        {
            _ when current is null || ReceiverSpelling.Carries => null,
            Field { Modifiers.IsStatic: false } field when current.Holds(StoredField.Of(field)) => $"{AsRef}(in this.{StoredField.Name(field)})",
            Property property when current.Holds(property) && !ReadsState(property) => current.Backing(property),
            _ => null,
        };
    }

    // Place leaves a property that carries construction state to its getter, because only the getter reports that state to a read.
    public static string? Written(Expression target)
    {
        var property = target switch
        {
            PropertyReferenceExpression reference => reference.Property,
            MemberAccessExpression { Receiver: ThisExpression, IsConditional: false, Member: PropertyResult found } => found.Property,
            _ => null,
        };
        return property is not null && current is { } storage && !ReceiverSpelling.Carries && storage.Holds(property) ? storage.Backing(property) : null;
    }

    public void EmitAccessors(CSharpWriter writer)
    {
        foreach(var (name, type) in accessors.Where(accessor => written.Add(accessor.Key)))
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
            && flattened.Properties.Contains(property);
    }

    private static bool ReadsState(Property property)
    {
        return ConstructionLowering.TracksPropertyStorage(property) && ConstructionLowering.Carries(TypeNameEmitter.Closed(property.Type));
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
}