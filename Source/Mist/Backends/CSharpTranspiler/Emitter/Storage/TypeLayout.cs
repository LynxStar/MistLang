using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Facts;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter.Storage;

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
    public CsSignature? Setter { get; init; }

    public bool Implicit { get; init; }

    public (int Position, int Width)? Input { get; init; }

    public (int Position, int Width)? Output { get; init; }
}

internal sealed record FieldLayout(Accessibility Access, bool Readonly, CsType Type);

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

    public ImmutableDictionary<object, AccessorLayout> Accessors { get; init; } = ImmutableDictionary<object, AccessorLayout>.Empty;

    public AccessorLayout? Stored(Field field)
    {
        var property = field.DeclaringType?.PropertiesList.Find(item => item.Name == field.Name);
        return property is null ? null : Accessors.GetValueOrDefault(property);
    }

    public CsNamed? Instance { get; init; }

    public ImmutableArray<CsSignature> ViewFields { get; init; } = [];

    public ImmutableArray<StorageConstructor> Constructors { get; init; } = [];

    public PackedValueLayout? Packed { get; init; }

    public ImmutableArray<PackedRegionLayout> Regions { get; init; } = [];

    public EnumMember? EnumDefault { get; init; }

    public FlagLayout? Flags { get; init; }

    public ImmutableDictionary<MethodKey, OperatorLayout> Operators { get; init; } = ImmutableDictionary<MethodKey, OperatorLayout>.Empty;

    public bool CloneOverride { get; init; }

    public bool CloneVirtual { get; init; }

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

    private static IEnumerable<Forwarder> CombineAccessors(IEnumerable<Forwarder> methods)
    {
        var all = methods.ToArray();
        foreach(var method in all)
        {
            if(method.Slot.Accessor is not { Setter: { } setter, WriteOnly: false } contract)
            {
                yield return method;
            }
            else if(method.Slot.Name != setter.Name)
            {
                var write = all.Single(item => ReferenceEquals(item.Slot.Accessor, contract) && item.Slot.Name == setter.Name);
                yield return method with { Setter = write.Target };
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
                Attributes = CsAttribute.Project(((EnumType)type.Declaration).DeclaredAttributesList, represent),
                EnumDefault = enumeration.Default,
                Flags = kind == CsKind.Struct && enumeration.Flags is { } flags ? FlagLayout.Choose(type.Type, flags) : null,
            };
        }

        var member = (MemberType)type.Declaration;
        var root = type.Table;
        while(root.Base is { } ancestor)
        {
            root = ancestor;
        }

        if(root.WholeValue is { } field && InheritedMembers.StorageRefusal(member, field) is { } refusal)
        {
            throw new StorageDiagnosticException(refusal, member.DeclarationNode,
                [DiagnosticSnapshot.Type(field.Type), DiagnosticSnapshot.Type(member, member.Name)]);
        }

        // A stack-only receiver cannot be boxed. Its inherited structural slots dispatch through the concrete members.
        bool materialize(IMistType contract)
        {
            return kind != CsKind.RefStruct || root.WholeValue is null || !TypeClasses.NativeContract(contract)
                || !root.Contracts.Contains(contract, ClosingComparison.Copy);
        }

        var forwards = type.Table.Bindings.Where(binding => materialize(binding.Slot.Owner))
            .SelectMany(binding => ForwardersFor(binding, signatures, slots));
        forwards = forwards.Concat(ViewForwarders(type, signatures, slots));
        var bases = type.Table.Contracts.Where(materialize).Concat(type.Views.Select(view => view.Type)).Select(represent);
        if(type.InstantiatedView)
        {
            bases = bases.Append(represent(type.Type));
        }

        if(type.Declaration is ClassType { BaseType: { } parent })
        {
            bases = bases.Prepend(represent(type.Table.Base?.Owner ?? parent));
        }

        var regions = PackedFacts.Regions(type.Type, represent).ToImmutableArray();
        PackedValueLayout? packed = null;
        if(regions.FirstOrDefault(region => region.Whole) is { } whole)
        {
            packed = PackedValueLayout.Choose(whole.Size, represent(type.Type), bases,
                type.Members.Select(member => signatures[member.Signature.Key]));
            if(packed.Typed is not null)
            {
                bases = bases.Append(packed.Contract);
            }
        }

        var bridges = CombineAccessors(forwards).Select(forward => forward with { Implicit = MemberSurface.Implicit(forward) });
        return new TypeLayout(kind, [.. bases], [.. bridges], [])
        {
            Regions = regions,
            Packed = packed,
            Backing = ProgramFacts.Backing(type.Type)?.Name,
            Attributes = CsAttribute.Project(member.DeclaredAttributesList, represent),
        };
    }
}