using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Emitter.Facts;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter.Data;

internal sealed record SlotBinding(MethodKey Slot, MethodKey Target);

internal sealed record MemberTable(
    IMistType Owner,
    MemberTable? Base,
    ImmutableArray<ClosedField> Fields,
    ImmutableArray<MethodKey> Methods,
    ImmutableArray<IMistType> Contracts,
    ImmutableArray<SlotBinding> Bindings)
{
    public Field? WholeValue { get; init; }

    public static MemberTable Intrinsic(IMistType owner, StructType declaration, EmitterCensus? census, IMistType? unit)
    {
        // The runtime owns the representation. The reserved word cannot collide with a Mist member.
        var field = new Field("base", owner, default, new MemberModifiers { Accessibility = Accessibility.Internal })
        {
            DeclaringType = declaration,
        };
        var table = Create(owner, declaration, null, [], census, unit: unit);
        return table with { Fields = [new ClosedField(field, owner, null)], WholeValue = field };
    }

    public static MemberTable Create(IMistType owner, ConcreteType declaration, MemberTable? parent, IEnumerable<SlotBinding> answers,
        EmitterCensus? census = null, ValueClosings? values = null, IMistType? unit = null)
    {
        var closing = TypeSubstitution.ForReceiver(owner as ConstructedType);
        var storage = ProgramFacts.BackingSlots(declaration).Select(property =>
            new Field(property.Name, property.Type, default, property.Modifiers with { IsReadonly = false })
            {
                DeclaringType = declaration,
                Initializer = property.Initializer,
            });
        var fields = declaration.FieldsList.Concat(storage).Select(field =>
        {
            var type = closing.Apply(field.Type, interner: null);
            var implied = field.Modifiers.IsStatic && field.Initializer is null && StaticStorage.NeedsDefault(type);
            return new ClosedField(field, values?.Canonical(type) ?? type, MemberBody.Initializer(field, owner, implied));
        });
        var flattened = declaration is StructType ? parent : null;
        var inherited = InheritedMembers.InheritedMethods(flattened, owner);
        var own = declaration.EnumerateDelegates().Where(method => method.TypeParametersList.Count == 0)
            .Select(method => new MethodKey(method, owner, []));
        if(values is not null && declaration is ClassType && parent is not null && ValueClosings.Fields(parent.Owner).Any()
            && !declaration.ConstructorsList.Exists(constructor => !constructor.Modifiers.IsStatic))
        {
            own = own.Append(new MethodKey(values.Implicit(declaration), owner, []));
        }

        var accessors = Accessors(owner, declaration, census, unit);
        var bindings = InheritedMembers.Bindings(parent, owner, answers);
        var methods = inherited.Concat(own).Concat(accessors).Concat(bindings.Where(binding => binding.Slot.Declaration.TypeParametersList.Count == 0).Select(binding => binding.Target)).Distinct();
        return new MemberTable(owner, parent, [.. flattened?.Fields.Where(InheritedMembers.Inherited) ?? [], .. StaticStorage.Order(fields), .. ValueClosings.Fields(owner)],
            [.. methods], [.. (parent?.Contracts ?? []).Concat(InheritedMembers.ContractsOf(owner, census)).Distinct(ClosingComparison.Copy)], bindings);
    }

    public static IEnumerable<MethodKey> Accessors(IMistType owner, MemberType type, EmitterCensus? census, IMistType? unit)
    {
        var properties = type.PropertiesList.Where(property => type is not AbstractType || !property.Modifiers.IsStatic);
        foreach(var member in properties.Cast<object>().Concat(type.IndexersList.Where(MemberBody.Supports)))
        {
            if(census is null)
            {
                foreach(var key in MemberBody.Accessors(member, owner, unit))
                {
                    yield return key;
                }

                continue;
            }

            MethodKey[] keys = [];
            census.Attempt(owner.FullyQualifiedName, (member as Property)?.Name ?? "this[]", EmitterCensus.Origin(owner),
                () => keys = [.. MemberBody.Accessors(member, owner, unit)]);
            foreach(var key in keys)
            {
                yield return key;
            }
        }
    }
}