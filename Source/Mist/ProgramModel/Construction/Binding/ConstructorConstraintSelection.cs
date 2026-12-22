using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal static class ConstructorConstraintSelection
{
    public static Constructor? Find(ConcreteType type, TypeSubstitution closing, IReadOnlyList<IMistType> signature, TypeInterner? interner)
    {
        return type.ConstructorsList.Find(constructor =>
            !constructor.Modifiers.IsStatic
            && constructor.Modifiers.Accessibility == Accessibility.Public
            && constructor.ParametersList.Count == signature.Count
            && constructor.ParametersList.Select((parameter, i) =>
                ConversionRelation.IsIdentity(closing.Apply(parameter.Type, interner), signature[i])).All(same => same));
    }

    public static int SelectSignature(
        IReadOnlyList<IReadOnlyList<IMistType>> signatures, IReadOnlyList<IMistType> arguments, Func<IMistType, IMistType>? close = null)
    {
        var matching = Enumerable.Range(0, signatures.Count).Where(i => signatures[i].Count == arguments.Count).ToList();
        var exact = matching.Where(i => signatures[i].Zip(arguments).All(pair => ConversionRelation.IsIdentity(closed(pair.First), closed(pair.Second)))).ToList();
        if(exact.Count == 1)
        {
            return exact[0];
        }

        var applicable = matching.Where(i => applies(i, ConversionRelation.IsImplicit)).ToList();
        if(applicable.Count == 0)
        {
            applicable = matching.Where(i => applies(i, (from, to) =>
                ConversionRelation.IsImplicit(from, to) || ConversionClassifier.AgreesUpToUnknownValues(from, to))).ToList();
        }

        var preferred = applicable.Where(i => applicable.All(j => i == j
            || signatures[i].Zip(signatures[j]).All(pair => ConversionRelation.IsWithin(pair.First, pair.Second)))).ToList();
        return preferred.Count == 1 ? preferred[0] : -1;

        bool applies(int index, Func<IMistType, IMistType, bool> converts)
        {
            return signatures[index].Zip(arguments).All(pair => converts(closed(pair.Second), closed(pair.First)));
        }

        IMistType closed(IMistType type)
        {
            return close is null ? type : close(type);
        }
    }
}