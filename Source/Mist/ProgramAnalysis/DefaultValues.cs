using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

internal static class DefaultValues
{
    public static DefaultValue? Implicit(MemberRun plan, IMistType type)
    {
        return plan is { Member: ConcreteType { IsSupplied: false, Assembly.HasMistSource: true }, Inputs.Length: 0 }
            ? Of(type) : null;
    }

    public static DefaultValue Of(IMistType type, bool stamp = false)
    {
        return Read(type, [], new(Defaultability.ClosingComparer), stamp);
    }

    private static DefaultValue Read(IMistType type, IReadOnlyList<DefaultEntry> overrides, HashSet<IMistType> path, bool stamp)
    {
        var declaration = PurityJudge.DefinitionOf(type);
        if(stamp && type is not ITupleType && declaration is not StructType)
        {
            return new(type, EnumSemantics.Default(type) is null ? DefaultKind.Zero : DefaultKind.Enumeration);
        }

        if(declaration.FullyQualifiedName == WellKnownTypes.String.FullyQualifiedName)
        {
            return new(type, DefaultKind.Text);
        }

        if(EnumClosings.Declared(type) is not null)
        {
            return new(type, DefaultKind.Enumeration);
        }

        if(type is ITupleType tuple)
        {
            return new(type, DefaultKind.Tuple, [.. tuple.ElementTypes.Select(element => new DefaultFill(element, element, Read(element, [], path, stamp), null))]);
        }

        if(OptionalUnion.IsOptional(type) || declaration is StructType { IsSupplied: true } or StructType { Assembly.Kind: MistAssemblyKind.Ambient })
        {
            return new(type, DefaultKind.Zero);
        }

        if(declaration is not ConcreteType { IsSupplied: false, Assembly.Kind: not MistAssemblyKind.Ambient } owner || !path.Add(type))
        {
            return new(type, DefaultKind.Unsupported);
        }

        var bypass = Defaultability.NeedsSentinel(owner) || InstanceStorage.Of(owner).Any(slot => slot.Initializer is not null
            && (Defaultability.BlockEntry(owner, slot) is not null || overrides.Any(entry => entry.FieldName == slot.Name)));
        var closing = TypeSubstitution.ForReceiver(type as ConstructedType);
        var fills = new List<DefaultFill>();
        foreach(var slot in InstanceStorage.Of(owner))
        {
            var entry = overrides.FirstOrDefault(item => item.FieldName == slot.Name) ?? Defaultability.BlockEntry(owner, slot);
            var target = closing.Apply(slot.Type, null);
            if(entry is null && slot.Initializer is { } initializer)
            {
                if(!bypass)
                {
                    continue;
                }

                entry = new DefaultValueEntry(slot.Name, initializer);
            }

            if(entry is DefaultValueEntry value)
            {
                fills.Add(new(slot.Member, target, null, value));
                continue;
            }

            var child = entry is DefaultBindingEntry { BoundType: { } bound } binding
                ? Read(closing.Apply(bound, null), binding.NestedEntries, path, stamp)
                : Read(target, [], path, stamp);
            if(child.Kind != DefaultKind.Zero)
            {
                fills.Add(new(slot.Member, target, child, null));
            }
        }

        _ = path.Remove(type);
        if(stamp && fills.Count == 0)
        {
            return new(type, DefaultKind.Zero);
        }

        return bypass && owner.BaseType is not null ? new(type, DefaultKind.Unsupported)
            : new DefaultValue(type, DefaultKind.Instance, [.. fills]) { BypassConstructor = bypass };
    }
}