using Mist.ProgramAnalysis.Rules;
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

    public static Field? Backing(IMistType type)
    {
        return PurityJudge.DefinitionOf(type) is ConcreteType { CloneSource.IsIntrinsic: true } clone
            ? clone.FieldsList.Find(field => field.Name == "Value" && !field.Modifiers.IsStatic) : null;
    }

    public static IReadOnlyList<(Field From, Field To, IMistType Type)>? Fields(IMistType from, IMistType to)
    {
        var source = Storage(from);
        var target = Storage(to);
        if(source is null || target is null || source.Count != target.Count)
        {
            return null;
        }

        var result = new List<(Field, Field, IMistType)>();
        foreach(var (read, write) in source.Zip(target))
        {
            if(read.Field.Name != write.Field.Name || !ContextKeys.Same(read.Type, write.Type))
            {
                return null;
            }

            result.Add((read.Field, write.Field, read.Type));
        }

        return result;
    }

    private static List<(Field Field, IMistType Type)>? Storage(IMistType owner)
    {
        var result = new List<(Field, IMistType)>();
        foreach(var (type, _, substitution) in ConformanceAnalyzer.ReceiverChain(owner).Reverse())
        {
            if(type.IsSupplied || type.PropertiesList.Exists(property => !property.Modifiers.IsStatic
                && (property.UsesBackingField || property.Getter is { IsAuto: true })))
            {
                return null;
            }

            foreach(var field in type.FieldsList.Where(MemberInheritance.Inherited))
            {
                result.Add((field, substitution.Apply(field.Type, interner: null)));
            }
        }

        return result;
    }
}