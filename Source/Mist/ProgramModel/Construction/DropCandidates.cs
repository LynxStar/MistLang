using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction;

internal sealed class DropCandidates(IEnumerable<ConcreteType> types, CloneDerivation clones)
{
    private readonly ILookup<TypeParameterConstraintKind, ConcreteType> byKeyword = types
        .SelectMany(type => KeywordsOf(type, clones).Select(keyword => (keyword, type)))
        .ToLookup(entry => entry.keyword, entry => entry.type);

    public static bool RequiresDrop(TypeParameter parameter)
    {
        return parameter.ConstraintsList.OfType<KeywordConstraint>().Any(constraint => IsDropKeyword(constraint.Kind));
    }

    public IEnumerable<ConcreteType> For(TypeParameter parameter)
    {
        if(parameter.ConstraintsList.OfType<KeywordConstraint>().FirstOrDefault(constraint => IsDropKeyword(constraint.Kind)) is not { } keyword)
        {
            return [];
        }

        return byKeyword[keyword.Kind].Where(type => parameter.ConstraintsList.All(constraint => ReferenceEquals(constraint, keyword) || Satisfies(type, constraint)));
    }

    private static bool IsDropKeyword(TypeParameterConstraintKind kind)
    {
        return kind is TypeParameterConstraintKind.Owned or TypeParameterConstraintKind.Linear or TypeParameterConstraintKind.Affine or TypeParameterConstraintKind.Relevant;
    }

    private static IEnumerable<TypeParameterConstraintKind> KeywordsOf(ConcreteType type, CloneDerivation clones)
    {
        var discipline = OwnedTypes.DisciplineOf(type);

        if(discipline == SubstructuralDiscipline.Linear)
        {
            yield return TypeParameterConstraintKind.Linear;
            yield return TypeParameterConstraintKind.Affine;
            yield return TypeParameterConstraintKind.Relevant;
        }
        else if(discipline == SubstructuralDiscipline.Affine)
        {
            yield return TypeParameterConstraintKind.Affine;
        }
        else
        {
            if(OwnedTypes.IsOwnedType(type, clones))
            {
                yield return TypeParameterConstraintKind.Owned;
            }

            if(discipline == SubstructuralDiscipline.Relevant)
            {
                yield return TypeParameterConstraintKind.Relevant;
            }
        }
    }

    private bool Satisfies(ConcreteType type, TypeParameterConstraint constraint)
    {
        return constraint switch
        {
            KeywordConstraint keyword when IsDropKeyword(keyword.Kind) => byKeyword[keyword.Kind].Contains(type),
            KeywordConstraint { Kind: TypeParameterConstraintKind.Class } => type is ClassType,
            KeywordConstraint { Kind: TypeParameterConstraintKind.Struct } => type is StructType,
            KeywordConstraint { Kind: TypeParameterConstraintKind.Readonly } => Declarations.IsReadonly(type),
            KeywordConstraint { Kind: TypeParameterConstraintKind.Mutable } => !Declarations.IsReadonly(type),
            TypeConstraint typed => SatisfiesBound(type, OwnedTypes.Unwrapped(typed.ConstraintType)),
            _ => true,
        };
    }

    private static bool SatisfiesBound(ConcreteType type, IMistType bound)
    {
        var definition = DefinitionOf(bound);

        return definition is not (ClassType or AbstractType or StructType)
            || definition.FullyQualifiedName == "System.Object"
            || Reaches(type, bound, definition, new HashSet<IMistType>(ReferenceEqualityComparer.Instance));
    }

    private static bool Reaches(IMistType type, IMistType bound, IMistType definition, HashSet<IMistType> path)
    {
        var declared = DefinitionOf(type);

        if(ReferenceEquals(declared, definition))
        {
            return type is not ConstructedType || bound is not ConstructedType
                || ContextKeys.IsOpen(type) || ContextKeys.IsOpen(bound)
                || ConversionRelation.IsWithinAsItself(type, bound) || ConversionClassifier.AgreesUpToUnknownValues(type, bound);
        }

        if(!path.Add(declared))
        {
            return false;
        }

        var reached = ConversionRelation.Bases(type).Any(parent => Reaches(parent, bound, definition, path));
        _ = path.Remove(declared);
        return reached;
    }

    private static IMistType DefinitionOf(IMistType type)
    {
        return type is ConstructedType constructed ? constructed.Definition : type;
    }
}