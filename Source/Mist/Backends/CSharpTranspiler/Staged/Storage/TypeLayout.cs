using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Facts;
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

internal sealed record Forwarder(CsSignature Slot, CsSignature Target, bool Getter);

internal sealed record BaseConversion(CsNamed Destination, ImmutableArray<string> Fields);

internal sealed record TypeLayout(CsKind Kind, ImmutableArray<CsNamed> Contracts,
    ImmutableArray<Forwarder> Forwarders, ImmutableArray<BaseConversion> Conversions)
{
    public EnumMember? EnumDefault { get; init; }

    public FlagLayout? Flags { get; init; }

    public CsSignature? Copy { get; init; }

    public static TypeLayout Choose(ClosedType type, Func<IMistType, CsType> represent, IReadOnlyDictionary<MethodKey, CsSignature> signatures)
    {
        var kind = type.Declaration switch
        {
            StructType { IsRef: true } => CsKind.RefStruct,
            EnumType when type.Enumeration is { NativeAllowed: true } definition && definition.Variants.All(variant => variant.Number is not null) => CsKind.Enum,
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
        for(var ancestor = type.Table.Base; ancestor is not null; ancestor = ancestor.Base)
        {
            var fields = ancestor.Fields.Where(InheritedMembers.Inherited).ToArray();
            if(fields.Any(field => field.Declaration.Modifiers is { IsReadonly: true } or { Accessibility: Accessibility.Private })
                || ancestor.Methods.Any(key => key.Declaration is MemberBody { Origin: Property { Getter.IsAuto: true } }))
            {
                throw new UnsupportedConstructException($"conversion with inaccessible or readonly storage on {ancestor.Owner.Name}");
            }

            conversions.Add(new BaseConversion((CsNamed)represent(ancestor.Owner), [.. fields.Select(field => field.Declaration.Name)]));
        }

        var forwards = type.Table.Bindings.Select(binding => new Forwarder(signatures[binding.Slot], signatures[binding.Target],
            binding.Slot.Declaration is MemberBody { Origin: Property }));
        var bases = type.Table.Contracts.Select(contract => (CsNamed)represent(contract));
        if(type.Declaration is ClassType { BaseType: { } parent })
        {
            bases = bases.Prepend((CsNamed)represent(parent));
        }

        return new TypeLayout(kind, [.. bases], [.. forwards], conversions.ToImmutable());
    }
}