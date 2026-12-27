using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.ProgramModel.Model;

namespace Mist.Backends.CSharpTranspiler.Staged.Facts.Provisional;

internal static class Dispatch
{
    public static IEnumerable<MethodKey> InheritedMethods(MemberTable? parent, IMistType owner)
    {
        return parent?.Methods.Where(key => !key.Declaration.Modifiers.IsStatic && key.Declaration is not Constructor)
            .Select(key => key with { Owner = owner }) ?? [];
    }

    public static ImmutableArray<SlotBinding> Bindings(MemberTable? parent, IMistType owner, IEnumerable<SlotBinding> answers)
    {
        var inheritedSlots = (parent?.Bindings ?? []).Select(binding => binding with { Target = binding.Target with { Owner = owner } });
        return answers.Concat(inheritedSlots).DistinctBy(binding => binding.Slot).ToImmutableArray();
    }

    public static IEnumerable<SlotBinding> Answers(IMistType owner, ConcreteType declaration, MemberTable? parent, StagedCensus? census = null)
    {
        var contracts = MemberTable.ContractsOf(declaration, census).Concat(parent?.Contracts ?? []).ToArray();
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
                if(MemberTable.Getter(contract, slot, census) is { } source && MemberTable.Getter(owner, target, census) is { } destination)
                {
                    yield return new SlotBinding(source, destination);
                }
            }

            foreach(var ancestor in MemberTable.ContractsOf(contract, census))
            {
                foreach(var binding in bind((AbstractType)ancestor, mapping))
                {
                    yield return binding;
                }
            }
        }
    }

    // A default keeps the slot answers of the first concrete type that took its body.
    public static MemberTable Writer(MemberTable table, Method method)
    {
        if(table.Base is { } parent && (method.DeclaringType is AbstractType
            ? parent.Methods.Contains(new MethodKey(method, parent.Owner, []))
            : method.DeclaringType != TypeClasses.Declaration(table.Owner)))
        {
            return Writer(parent, method);
        }

        return table;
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