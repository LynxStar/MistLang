using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Facts;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Staged.Storage;

internal enum CsKind
{
    Enum,
    Class,
    Struct,
    RefStruct,
    Interface,
}

internal sealed record Forwarder(CsSignature Slot, CsSignature Target, bool Getter)
{
    public (int Position, int Width)? Input { get; init; }

    public (int Position, int Width)? Output { get; init; }
}

internal sealed record BaseConversion(CsNamed Destination, ImmutableArray<string> Fields);

internal sealed record FieldLayout(Accessibility Access, bool Readonly);

internal sealed record AutomaticProperty(bool PublicSetter, ImmutableArray<CsAttribute> Attributes);

internal sealed record TypeLayout(CsKind Kind, ImmutableArray<CsType> Contracts,
    ImmutableArray<Forwarder> Forwarders, ImmutableArray<BaseConversion> Conversions)
{
    public ImmutableDictionary<Field, FieldLayout> Fields { get; init; } = ImmutableDictionary<Field, FieldLayout>.Empty;

    public Accessibility Access { get; init; }

    public bool Readonly { get; init; }

    internal static bool ReadonlyType(DeclaredType type)
    {
        return type is StructType { Modifiers.IsReadonly: true } or StructType { CloneSource.IsIntrinsic: true };
    }

    public ImmutableArray<CsAttribute> Attributes { get; init; } = [];

    public ImmutableDictionary<string, AutomaticProperty> Automatic { get; init; } = ImmutableDictionary<string, AutomaticProperty>.Empty;

    public CsNamed? Instance { get; init; }

    public DefaultConstructor? Default { get; init; }

    public ImmutableArray<PackedRegionLayout> Regions { get; init; } = [];

    public EnumMember? EnumDefault { get; init; }

    public FlagLayout? Flags { get; init; }

    public ImmutableDictionary<MethodKey, OperatorLayout> Operators { get; init; } = ImmutableDictionary<MethodKey, OperatorLayout>.Empty;

    public bool CloneOverride { get; init; }

    public bool CloneVirtual { get; init; }

    public CsSignature? Copy { get; init; }

    public string? Backing { get; init; }

    private static IEnumerable<Forwarder> ForwardersFor(SlotBinding binding, IReadOnlyDictionary<MethodKey, CsSignature> signatures,
        ILookup<IMistType, MethodKey> slots)
    {
        if(binding.Slot.NeedsAssociatedType && !signatures.ContainsKey(binding.Slot))
        {
            yield break;
        }

        Forwarder bridge(MethodKey slot, MethodKey target)
        {
            return new Forwarder(signatures[slot], signatures[target], slot.Declaration is MemberBody { Origin: Property })
            {
                Input = ProgramFacts.TuplePack(slot),
                Output = ProgramFacts.TuplePack(target),
            };
        }

        if(binding.Slot.Declaration.TypeParametersList.Count == 0)
        {
            yield return bridge(binding.Slot, binding.Target);
            yield break;
        }

        foreach(var key in slots[binding.Slot.Owner])
        {
            if((key with { Arguments = [] }) == binding.Slot)
            {
                yield return bridge(key, binding.Target with { Arguments = key.Arguments });
            }
        }
    }

    private static IEnumerable<Forwarder> ViewForwarders(ClosedType type, IReadOnlyDictionary<MethodKey, CsSignature> signatures,
        ILookup<IMistType, MethodKey> slots)
    {
        foreach(var view in type.Views)
        {
            foreach(var slot in slots[view.Type])
            {
                var signature = signatures[slot];
                var target = slot with { Owner = type.Type };
                if(!signatures.TryGetValue(target, out var implementation))
                {
                    throw new UnsupportedConstructException($"missing implementation of generic view member {signature.Name}");
                }

                if(!ConversionFacts.Forwards(target, slot))
                {
                    throw new UnsupportedConstructException($"generic view adaptation of {signature.Name}");
                }

                yield return new Forwarder(signature, implementation, slot.Declaration is MemberBody { Origin: Property });
            }
        }
    }

    public static bool Native(EnumDefinition? definition)
    {
        return definition is { NativeAllowed: true } && definition.Variants.All(variant => variant.Number is not null);
    }

    public static TypeLayout Choose(ClosedType type, Func<IMistType, CsType> represent, IReadOnlyDictionary<MethodKey, CsSignature> signatures,
        ILookup<IMistType, MethodKey> slots)
    {
        if(type.IsView && !type.InstantiatedView)
        {
            return new TypeLayout(CsKind.Interface, [], [], []);
        }

        var kind = type.Declaration switch
        {
            StructType { IsRef: true } => CsKind.RefStruct,
            EnumType when Native(type.Enumeration) => CsKind.Enum,
            EnumType or StructType => CsKind.Struct,
            AbstractType => CsKind.Interface,
            _ => CsKind.Class,
        };
        if(type.Enumeration is { } enumeration)
        {
            return new TypeLayout(kind, [], [], [])
            {
                EnumDefault = enumeration.Default,
                Flags = kind == CsKind.Struct && enumeration.Flags is { } flags ? FlagLayout.Choose(flags) : null,
            };
        }

        var conversions = ImmutableArray.CreateBuilder<BaseConversion>();
        for(var ancestor = type.Declaration is StructType ? type.Table.Base : null; ancestor is not null; ancestor = ancestor.Base)
        {
            var fields = ancestor.Fields.Where(InheritedMembers.Inherited).ToArray();
            if(fields.Any(field => field.Declaration.Modifiers is { IsReadonly: true } or { Accessibility: Accessibility.Private }))
            {
                throw new UnsupportedConstructException($"conversion with inaccessible or readonly storage on {ancestor.Owner.Name}");
            }

            conversions.Add(new BaseConversion((CsNamed)represent(ancestor.Owner), [.. fields.Select(field => field.Declaration.Name)]));
        }

        var forwards = type.Table.Bindings.SelectMany(binding => ForwardersFor(binding, signatures, slots));
        forwards = forwards.Concat(ViewForwarders(type, signatures, slots));
        var bases = type.Table.Contracts.Concat(type.Views.Select(view => view.Type)).Select(represent);
        if(type.InstantiatedView)
        {
            bases = bases.Append(represent(type.Type));
        }

        if(type.Declaration is ClassType { BaseType: { } parent })
        {
            bases = bases.Prepend(represent(type.Table.Base?.Owner ?? parent));
        }

        var member = (MemberType)type.Declaration;
        var automatic = member.PropertiesList.Where(property => member is ClassType && property is
        { Getter.IsAuto: true, Setter: null or { IsAuto: true }, Modifiers.IsStatic: false, Modifiers.Accessibility: Accessibility.Public });
        return new TypeLayout(kind, [.. bases], [.. forwards], conversions.ToImmutable())
        {
            Regions = [.. PackedFacts.Regions(type.Type, represent)],
            Backing = ProgramFacts.Backing(type.Type)?.Name,
            Attributes = [.. member.DeclaredAttributesList.Select(attribute => CsAttribute.Of(attribute, represent))],
            Automatic = automatic.ToImmutableDictionary(property => property.Name, property => new AutomaticProperty(
                property.Setter is { Accessibility: Accessibility.Public }, [.. property.DeclaredAttributesList.Select(attribute => CsAttribute.Of(attribute, represent))])),
        };
    }
}