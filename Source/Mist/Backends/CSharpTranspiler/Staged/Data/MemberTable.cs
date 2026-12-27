using System.Collections.Immutable;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.ProgramModel.Model;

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
        var inherited = parent?.Methods.Where(key => !key.Declaration.Modifiers.IsStatic && key.Declaration is not Constructor)
            .Select(key => key with { Owner = owner }) ?? [];
        var own = declaration.EnumerateDelegates().Where(method => method.TypeParametersList.Count == 0)
            .Select(method => new MethodKey(method, owner, []));
        var getters = Getters(owner, declaration.PropertiesList, census);
        var inheritedSlots = (parent?.Bindings ?? []).Select(binding => binding with { Target = binding.Target with { Owner = owner } });
        var bindings = answers.Concat(inheritedSlots).DistinctBy(binding => binding.Slot).ToImmutableArray();
        var indexers = declaration.IndexersList.Where(MemberBody.Supports).Select(indexer => MemberBody.Index(indexer, owner));
        var methods = inherited.Concat(own).Concat(getters).Concat(indexers).Concat(bindings.Select(binding => binding.Target)).Distinct();
        return new MemberTable(owner, parent, [.. parent?.Fields.Where(field => !field.Declaration.Modifiers.IsStatic) ?? [], .. fields, .. ValueClosings.Fields(owner)],
            [.. methods], [.. (parent?.Contracts ?? []).Concat(ContractsOf(declaration, census)).Distinct(Defaultability.ClosingComparer)], bindings);
    }

    public static IEnumerable<IMistType> ContractsOf(MemberType declaration, StagedCensus? census = null)
    {
        var concrete = declaration as ConcreteType;
        foreach(var contract in declaration.BaseAbstractTypes.Where(type => type != concrete?.DerivedCloneConformance)
            .Concat(concrete?.ConformancesList.Select(mapping => mapping.AbstractType) ?? []))
        {
            if(contract is not AbstractType { IsSupplied: false } supported || !supported.Assembly.HasMistSource)
            {
                var reason = $"abstract conformance {contract.Name}";
                if(census is null)
                {
                    throw new UnsupportedConstructException(reason);
                }

                census.Refuse(declaration.FullyQualifiedName, "", StagedCensus.Origin(declaration), reason);
                continue;
            }

            yield return supported;
        }
    }

    public static IEnumerable<SlotBinding> Answers(IMistType owner, ConcreteType declaration, MemberTable? parent, StagedCensus? census = null)
    {
        var contracts = ContractsOf(declaration, census).Concat(parent?.Contracts ?? []).ToArray();
        if(contracts.Length == 0)
        {
            yield break;
        }

        var fillers = ConformanceAnalyzer.Fillers(owner).ToList();
        var seen = new HashSet<AbstractType>();
        foreach(var contract in contracts)
        {
            var mapping = declaration.ConformancesList.Find(item => item.AbstractType == contract);
            foreach(var binding in bind((AbstractType)contract, mapping))
            {
                yield return binding;
            }
        }

        IEnumerable<SlotBinding> bind(AbstractType contract, ConformanceDeclaration? mapping)
        {
            if(!seen.Add(contract))
            {
                yield break;
            }

            foreach(var slot in contract.MethodsList)
            {
                var answer = ConformanceAnswers.Method(slot, TypeSubstitution.Empty, fillers, mapping, interner: null, receiver: owner);
                var target = answer?.Member ?? (slot.Body is not null ? slot : null);
                if(target is null)
                {
                    var reason = $"unfilled slot {slot.Name}";
                    if(census is null)
                    {
                        throw new UnsupportedConstructException(reason);
                    }

                    census.Refuse(owner.FullyQualifiedName, slot.Name, StagedCensus.Origin(owner), reason);
                    continue;
                }

                yield return new SlotBinding(MethodKey.Plain(slot), new MethodKey(target, owner, []));
            }

            foreach(var slot in contract.PropertiesList)
            {
                var answer = ConformanceAnswers.Property(slot, TypeSubstitution.Empty, fillers, mapping, interner: null, receiver: owner);
                var target = answer?.Member ?? slot;
                if(Getter(contract, slot, census) is { } source && Getter(owner, target, census) is { } destination)
                {
                    yield return new SlotBinding(source, destination);
                }
            }

            foreach(var ancestor in ContractsOf(contract, census))
            {
                foreach(var binding in bind((AbstractType)ancestor, mapping))
                {
                    yield return binding;
                }
            }
        }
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

    private static MethodKey? Getter(IMistType owner, Property property, StagedCensus? census)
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

    // A default keeps the slot answers of the first concrete type that took its body.
    public MemberTable Writer(Method method)
    {
        if(Base is not null && (method.DeclaringType is AbstractType
            ? Base.Methods.Contains(new MethodKey(method, Base.Owner, []))
            : method.DeclaringType != TypeClasses.Declaration(Owner)))
        {
            return Base.Writer(method);
        }

        return this;
    }

    public static MethodKey Resolve(MethodKey selected, MemberTable? writer)
    {
        if(selected.Declaration.DeclaringType is { Assembly.Kind: MistAssemblyKind.Ambient, TypeParametersList.Count: 0 } supplied)
        {
            return selected with { Owner = supplied };
        }

        if(selected.Declaration.DeclaringType is not AbstractType contract)
        {
            return selected;
        }

        var slot = selected with { Owner = contract };
        if(TypeClasses.Declaration(selected.Owner) is AbstractType)
        {
            return slot;
        }

        if(writer is null)
        {
            return selected;
        }

        var binding = writer.Bindings.FirstOrDefault(item => item.Slot == slot)
            ?? throw new UnsupportedConstructException($"unresolved slot {selected.Declaration.Name}");
        return binding.Target with { Owner = selected.Owner };
    }
}