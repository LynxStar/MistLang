using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Types;

internal interface IProjectionRegistry
{
    OwnershipKind? ProjectedOwnership(ITypeParameter parameter);
    IMistType Variant(IMistType source, ProjectionVariant variant, string name, INamespaceLevel level, BodyTypeTypeDeclarationNode declaration);
    void RefuseProjection(BodyTypeTypeDeclarationNode declaration);
}

internal readonly struct ProjectionVariant
{
    public OwnershipKind Mode { get; }
    public bool IsUndisciplined { get; }

    public ProjectionVariant(OwnershipKind mode, bool isUndisciplined)
    {
        Mode = mode;
        IsUndisciplined = isUndisciplined;
    }

    // U+02B9 is legal in a CLR identifier and cannot appear in a Mist source identifier.
    public string NameOf(string source)
    {
        var suffix = $"ʹ{Mode}";
        if(IsUndisciplined)
        {
            suffix = $"ʹOwned{suffix}";
        }

        var name = TypeSpelling.StripArity(source);
        return $"{name}{suffix}{source[name.Length..]}";
    }
}

internal static class ProjectionVariants
{
    public static ITypeParameter? Slot(IMistType source, IProjectionRegistry registry)
    {
        ITypeParameter? slot = null;
        if(source is IClassType declared && source.DeclaringType is null)
        {
            foreach(var parameter in declared.TypeParameters)
            {
                if(registry.ProjectedOwnership(parameter) is OwnershipKind mode && mode == OwnershipKind.Owned)
                {
                    if(slot is not null)
                    {
                        return null;
                    }

                    slot = parameter;
                }
            }
        }

        return slot;
    }

    public static IReadOnlyList<ProjectionVariant> Plan(TypeBodyDeclarationNode body, string slot)
    {
        var isOwning = false;
        var isRelevant = false;
        if(!body.Constraints.IsDefaultOrEmpty)
        {
            foreach(var clause in body.Constraints)
            {
                if(clause is GenericConstraintClauseWhereClauseNode bound && bound.Name.Lexeme == slot)
                {
                    isOwning = isOwning || IsOwning(bound.Constraints.Constraint);
                    isRelevant = isRelevant || bound.Constraints.Constraint is RelevantConstraintConstraintNode;
                    foreach(var constraint in bound.Constraints.Constraints)
                    {
                        isOwning = isOwning || IsOwning(constraint);
                        isRelevant = isRelevant || constraint is RelevantConstraintConstraintNode;
                    }
                }
            }
        }

        var variants = new List<ProjectionVariant>();
        if(!isOwning && !isRelevant)
        {
            variants.Add(new ProjectionVariant(OwnershipKind.Owned, true));
            AddStorage(variants, true, true);
        }

        AddStorage(variants, false, !isOwning);
        return variants;
    }

    private static void AddStorage(List<ProjectionVariant> variants, bool isUndisciplined, bool isShared)
    {
        variants.Add(new ProjectionVariant(OwnershipKind.Borrowed, isUndisciplined));
        variants.Add(new ProjectionVariant(OwnershipKind.Frozen, isUndisciplined));
        variants.Add(new ProjectionVariant(OwnershipKind.ReadonlyRef, isUndisciplined));
        if(isShared)
        {
            variants.Add(new ProjectionVariant(OwnershipKind.Unrestricted, isUndisciplined));
        }
    }

    private static bool IsOwning(ConstraintNode constraint)
    {
        return constraint is AffineConstraintConstraintNode or LinearConstraintConstraintNode or OwnedConstraintConstraintNode;
    }
}