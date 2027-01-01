using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter.Facts;

internal static class InheritedMembers
{
    public static MistDiagnostic? StorageRefusal(MemberType owner, Field field)
    {
        return RefStructPositions.Field(owner, field);
    }

    public static bool Inherited(ClosedField field)
    {
        return MemberInheritance.Inherited(field.Declaration);
    }

    public static IEnumerable<IMistType> ContractsOf(IMistType declaration, EmitterCensus? census)
    {
        foreach(var contract in MemberInheritance.Contracts(declaration))
        {
            if(TypeClasses.Declaration(contract) is AbstractType supported
                && (supported.Assembly.Kind == MistAssemblyKind.Ambient || (!supported.IsSupplied && supported.Assembly.HasMistSource)))
            {
                yield return contract;
                continue;
            }

            var reason = $"abstract conformance {contract.Name}";
            if(census is null)
            {
                throw new UnsupportedConstructException(reason);
            }

            census.Refuse(declaration.FullyQualifiedName, "", EmitterCensus.Origin(declaration), reason);
        }
    }

    public static IEnumerable<MethodKey> InheritedMethods(MemberTable? parent, IMistType owner)
    {
        return parent?.Methods.Where(key => MemberInheritance.Inherited(key.Declaration))
            .Select(key => key with { Owner = owner }) ?? [];
    }

    public static ImmutableArray<SlotBinding> Bindings(MemberTable? parent, IMistType owner, IEnumerable<SlotBinding> answers)
    {
        var inherited = (parent?.Bindings ?? []).Select(binding => binding with
        {
            Target = TypeClasses.Declaration(owner) is ClassType ? binding.Target : binding.Target with { Owner = owner },
        });
        return [.. MemberInheritance.Preferred(answers, inherited, binding => binding.Slot)];
    }

    public static IEnumerable<SlotBinding> Answers(IMistType owner, MemberTable? parent, EmitterCensus? census, IMistType? unit)
    {
        var inherited = parent?.Contracts ?? [];
        foreach(var (closing, slot, target) in MemberInheritance.Answers(CloneDerivation.Empty, owner, inherited, type => ContractsOf(type, census)))
        {
            if(slot is TypeParameter value)
            {
                yield return Bind(MemberBody.ValueSlot(value, closing), MemberBody.ValueSlot(value, owner));
            }
            else if(slot is Property or Indexer && target is not null)
            {
                foreach(var source in MemberBody.Accessors(slot, closing, unit))
                {
                    var destination = source.Declaration is MemberBody { SetterFor: not null }
                        ? MemberBody.Setter(target, owner, unit!)
                        : target is Property getter ? MemberBody.Getter(getter, owner) : MemberBody.Index((Indexer)target, owner);
                    yield return Bind(source, destination);
                }
            }
            else if(target is Method method)
            {
                yield return Bind(new MethodKey((Method)slot, closing, []), new MethodKey(method, owner, []));
            }
            else
            {
                var missing = (Method)slot;
                if(TypeClasses.NativeContract(closing) && missing.DeclaringType is AbstractType contract
                    && NativeDefaults.Answer(missing, contract, [.. QualifiedAnswers.Reached(owner).Select(item => item.Abstract)]))
                {
                    continue;
                }

                var name = missing.Name;
                var reason = $"unfilled slot {name}";
                if(census is null)
                {
                    throw new UnsupportedConstructException(reason);
                }

                census.Refuse(owner.FullyQualifiedName, name, EmitterCensus.Origin(owner), reason);
            }
        }
    }

    private static SlotBinding Bind(MethodKey slot, MethodKey target)
    {
        if(target.Declaration.DeclaringType is AbstractType && slot.Owner is ConstructedType contract)
        {
            target = target with { Contract = contract };
        }

        return new SlotBinding(slot, ProgramFacts.Resolve(target, null));
    }

    public static MemberTable Writer(MemberTable table, Method method)
    {
        if(table.Base is null)
        {
            return table;
        }

        var ancestors = new List<MemberTable>();
        for(var parent = table.Base; parent is not null; parent = parent.Base)
        {
            ancestors.Add(parent);
        }

        var writer = MemberInheritance.Writer(table.Owner, method.DeclaringType, method is MemberBody body ? body.Origin : method,
            ancestors.Select(parent => (parent.Owner, parent.Bindings.Select(binding => Origin(binding.Target)))));
        return writer == table.Owner ? table : ancestors.First(parent => parent.Owner == writer);
    }

    private static object Origin(MethodKey key)
    {
        return key.Declaration is MemberBody body ? body.Origin : key.Declaration;
    }
}