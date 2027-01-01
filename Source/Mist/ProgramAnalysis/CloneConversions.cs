using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

internal static class CloneConversions
{
    public static CastOperator? ToSource(IMistType from, IMistType to)
    {
        return ConversionRelation.CloneSourceOf(from) is { } source && ContextKeys.Same(source, to)
            && PurityJudge.DefinitionOf(from) is ConcreteType clone
            ? clone.CastOperatorsList.Find(op => op.CopiesClone && op.IsImplicit) : null;
    }

    public static bool StorageChange(IMistType source, IMistType target)
    {
        return WidensStorage(source, target) || WidensStorage(target, source);
    }

    public static bool WidensStorage(IMistType source, IMistType target)
    {
        if(source is not ConstructedType { Definition: StructType { IsSupplied: false } declaration } from
            || target is not ConstructedType to || to.Definition != declaration || from.Enclosing != to.Enclosing
            || declaration.TypeParametersList.Count != from.TypeArguments.Count || from.TypeArguments.Count != to.TypeArguments.Count)
        {
            return false;
        }

        var changed = false;
        foreach(var (index, slot) in declaration.TypeParametersList.Index())
        {
            var left = from.TypeArguments[index];
            var right = to.TypeArguments[index];
            if(ContextKeys.Same(left, right))
            {
                continue;
            }

            if(!slot.IsDependent || slot.IsPack || left is not LiftedType { Value: long or ulong or bool or char }
                || RuntimeValues.RuntimeDomain(right, slot) is null)
            {
                return false;
            }

            changed = true;
        }

        return changed;
    }

    public static bool Shares(IMistType type, CloneDerivation clones)
    {
        return CloneDerivation.Copied(type).All(part => clones.Judge(part).Kind == CloneKind.Unchangeable);
    }

    public static bool NeedsDispatch(IMistType type, CloneDerivation clones)
    {
        return PurityJudge.DefinitionOf(type) is ClassType owner && clones.SubclassesOf(owner)
            .Any(child => InstanceStorage.Of(child).Any(slot => !Shares(slot.Type, clones)));
    }

    public static Parameter? Receiver(Method method)
    {
        return method is CastOperator { ClonesThrough: not null } conversion ? conversion.SourceParameter : null;
    }

    public static CastOperator? Wrap(IMistType result)
    {
        return Backing(result)?.DeclaringType is ConcreteType clone
            ? clone.CastOperatorsList.Find(op => op.CopiesClone && !op.IsImplicit) : null;
    }

    public static Field? Backing(IMistType type)
    {
        return PurityJudge.DefinitionOf(type) is ConcreteType { CloneSource.IsIntrinsic: true } clone
            ? clone.FieldsList.Find(field => field.Name == "Value" && !field.Modifiers.IsStatic) : null;
    }

    public static IReadOnlyList<(object From, object To, IMistType Type, IMistType Destination)>? Fields(IMistType from, IMistType to)
    {
        var source = Storage(from);
        var target = Storage(to);
        if(source is null || target is null || source.Count != target.Count)
        {
            return null;
        }

        var result = new List<(object, object, IMistType, IMistType)>();
        foreach(var (read, write) in source.Zip(target))
        {
            if(read.Name != write.Name || read.Member.GetType() != write.Member.GetType()
                || (read.Member != write.Member && !ContextKeys.Same(read.Type, write.Type)))
            {
                return null;
            }

            result.Add((read.Member, write.Member, read.Type, write.Type));
        }

        return result;
    }

    private static List<(object Member, string Name, IMistType Type)>? Storage(IMistType owner)
    {
        var result = new List<(object, string, IMistType)>();
        foreach(var (type, _, substitution) in ConformanceAnalyzer.ReceiverChain(owner).Reverse())
        {
            if(type.IsSupplied)
            {
                return null;
            }

            foreach(var field in type.FieldsList.Where(MemberInheritance.Inherited))
            {
                result.Add((field, field.Name, substitution.Apply(field.Type, interner: null)));
            }

            foreach(var property in FlowContent.BackingSlots(type).Where(property => !property.Modifiers.IsStatic))
            {
                result.Add((property, property.Name, substitution.Apply(property.Type, interner: null)));
            }
        }

        return result;
    }
}