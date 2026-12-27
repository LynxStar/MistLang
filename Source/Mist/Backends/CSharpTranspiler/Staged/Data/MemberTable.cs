using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Staged.Facts;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Staged.Data;

internal sealed record SlotBinding(MethodKey Slot, MethodKey Target);

internal sealed record MemberTable(
    IMistType Owner,
    MemberTable? Base,
    ImmutableArray<ClosedField> Fields,
    ImmutableArray<MethodKey> Methods,
    ImmutableArray<IMistType> Contracts,
    ImmutableArray<SlotBinding> Bindings)
{
    public static MemberTable Create(IMistType owner, ConcreteType declaration, MemberTable? parent, IEnumerable<SlotBinding> answers,
        StagedCensus? census = null, ValueClosings? values = null)
    {
        var closing = TypeSubstitution.ForReceiver(owner as ConstructedType);
        var fields = declaration.FieldsList.Select(field =>
        {
            var type = closing.Apply(field.Type, interner: null);
            return new ClosedField(field, values?.Canonical(type) ?? type, MemberBody.Initializer(field, owner));
        });
        var flattened = declaration is StructType ? parent : null;
        var inherited = InheritedMembers.InheritedMethods(flattened, owner);
        var own = declaration.EnumerateDelegates().Where(method => method.TypeParametersList.Count == 0)
            .Select(method => new MethodKey(method, owner, []));
        var getters = Getters(owner, declaration.PropertiesList, census);
        var bindings = InheritedMembers.Bindings(parent, owner, answers);
        var indexers = declaration.IndexersList.Where(MemberBody.Supports).Select(indexer => MemberBody.Index(indexer, owner));
        var methods = inherited.Concat(own).Concat(getters).Concat(indexers).Concat(bindings.Where(binding => binding.Slot.Declaration.TypeParametersList.Count == 0).Select(binding => binding.Target)).Distinct();
        return new MemberTable(owner, parent, [.. flattened?.Fields.Where(InheritedMembers.Inherited) ?? [], .. fields, .. ValueClosings.Fields(owner)],
            [.. methods], [.. (parent?.Contracts ?? []).Concat(InheritedMembers.ContractsOf(owner, census)).Distinct(Defaultability.ClosingComparer)], bindings);
    }

    public static IEnumerable<MethodKey> Getters(IMistType owner, IEnumerable<Property> properties, StagedCensus? census)
    {
        foreach(var property in properties)
        {
            if(Getter(owner, property, census) is { } key)
            {
                yield return key;
            }
        }
    }

    public static MethodKey? Getter(IMistType owner, Property property, StagedCensus? census)
    {
        if(census is null)
        {
            return MemberBody.Getter(property, owner);
        }

        MethodKey? getter = null;
        census.Attempt(owner.FullyQualifiedName, property.Name, StagedCensus.Origin(owner),
            () => getter = MemberBody.Getter(property, owner));
        return getter;
    }
}