using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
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

    /// <summary>
    /// Whether every closing of <paramref name="parameter"/> can be constructed from these arguments. A constant that
    /// converts only by its value reaches a signature <see cref="SelectSignature"/> does not select, and one such
    /// signature leaves C# nothing to choose between.
    /// </summary>
    public static bool Promises(TypeParameter parameter, IReadOnlyList<Expression> arguments, IReadOnlyList<bool> writtenRef)
    {
        var signatures = parameter.ConstraintsList.OfType<ConstructorConstraint>().Select(constraint => constraint.ParameterTypes).ToList();
        if(arguments.Count == 0)
        {
            return signatures.Exists(signature => signature.Count == 0)
                || ConstraintEntailment.GuaranteesKeyword(parameter, TypeParameterConstraintKind.Struct);
        }

        return !writtenRef.Contains(true)
            && (SelectSignature(signatures, [.. arguments.Select(argument => argument.Type)]) >= 0
                || signatures.Count(signature => signature.Count == arguments.Count && signature.Zip(arguments).All(pair =>
                    ConversionRelation.IsImplicit(pair.Second.Type, pair.First) || ConstantConversion.Fits(pair.Second, pair.First))) == 1);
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

        var applicable = matching.Where(i => signatures[i].Zip(arguments)
            .All(pair => ConversionRelation.IsImplicit(closed(pair.Second), closed(pair.First)))).ToList();
        var preferred = applicable.Where(i => applicable.All(j => i == j
            || signatures[i].Zip(signatures[j]).All(pair => ConversionRelation.IsNarrower(pair.First, pair.Second)))).ToList();
        return preferred.Count == 1 ? preferred[0] : -1;

        IMistType closed(IMistType type)
        {
            return close is null ? type : close(type);
        }
    }
}