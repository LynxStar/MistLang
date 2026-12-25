using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The C# member that holds a property's storage. An auto-property keeps C#'s synthesized field,
/// which assigning the property writes and nothing else runs, so a default and a constructor fill
/// the slot by assigning the property. A property with an accessor of its own declares a private
/// field instead (properties Requirement 14.6): assigning such a property would run its setter, and
/// a default runs no user code (defaultability Requirement 6), so the slot is written by name. A
/// set-only auto-property declares one too, because C# synthesizes no storage without a getter, and so does a
/// get-only one whose constructor writes end the value they displace, because C# lends no reference to a synthesized
/// field outside an accessor. That last field takes a name no Mist program can spell, because constructor bodies,
/// where a user's local could capture it, write it unqualified.
/// </summary>
internal static class BackingStorage
{
    public static string? DeclaredField(Property property)
    {
        if(ReplacementLifetimes.ReplacesInConstructors(property))
        {
            return IdentifierSpelling.Generated("__field", MemberName(property));
        }

        return property is { Modifiers.IsIntrinsic: false, HasBackingStorage: true }
            && (IsSetOnly(property) || !(AccessorEmitter.IsBodiless(property.Getter) && AccessorEmitter.IsBodiless(property.Setter)))
            ? $"__{MemberName(property)}_field"
            : null;
    }

    public static string MetadataName(Property property)
    {
        return DeclaredField(property) ?? $"<{MemberName(property)}>k__BackingField";
    }

    public static string Slot(Property property)
    {
        return DeclaredField(property) ?? MemberName(property);
    }

    public static string Slot(InstanceStorage storage)
    {
        return storage.Property is { } property && DeclaredField(property) is { } field ? field : IdentifierSpelling.Of(MemberName(storage));
    }

    public static string MemberName(Property property)
    {
        return property.ImplementedClosing is null ? property.Name : QualifiedCall.HiddenName(property);
    }

    public static string MemberName(InstanceStorage storage)
    {
        return storage.Property is { } property ? MemberName(property) : storage.Name;
    }

    private static bool IsSetOnly(Property property)
    {
        return property is { Getter: null, Setter.IsAuto: true, DeclaringType: not AbstractType };
    }
}