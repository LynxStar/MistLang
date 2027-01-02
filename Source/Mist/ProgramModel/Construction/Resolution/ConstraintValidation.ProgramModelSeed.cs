using Mist.Generated;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Resolution;

internal static class ConstraintValidation
{
    public static TypeParameterConstraintKind? Kind(ConstraintNode node)
    {
        if(node is ClassConstraintConstraintNode)
        {
            return TypeParameterConstraintKind.Class;
        }

        if(node is StructConstraintConstraintNode)
        {
            return TypeParameterConstraintKind.Struct;
        }

        if(node is StampableConstraintConstraintNode)
        {
            return TypeParameterConstraintKind.Stampable;
        }

        if(node is ReadonlyConstraintConstraintNode)
        {
            return TypeParameterConstraintKind.Readonly;
        }

        if(node is MutableConstraintConstraintNode)
        {
            return TypeParameterConstraintKind.Mutable;
        }

        if(node is OwnedConstraintConstraintNode)
        {
            return TypeParameterConstraintKind.Owned;
        }

        if(node is LinearConstraintConstraintNode)
        {
            return TypeParameterConstraintKind.Linear;
        }

        if(node is AffineConstraintConstraintNode)
        {
            return TypeParameterConstraintKind.Affine;
        }

        if(node is RelevantConstraintConstraintNode)
        {
            return TypeParameterConstraintKind.Relevant;
        }

        if(node is DefaultConstraintConstraintNode)
        {
            return TypeParameterConstraintKind.Default;
        }

        if(node is ConstructorConstraintConstraintNode)
        {
            return TypeParameterConstraintKind.Constructor;
        }

        if(node is TypeConstraintConstraintNode)
        {
            return TypeParameterConstraintKind.Type;
        }

        return null;
    }

    public static int Validate(ITypeParameter target, SyntaxNode? anchor, int start, int count, IConstraintSite site)
    {
        var keywords = new HashSet<TypeParameterConstraintKind>();
        var bases = 0;
        var parameterless = false;
        var end = start + count;
        var constraints = target.Constraints;
        for(var index = start; index < end; index++)
        {
            var bound = constraints[index];
            if(bound is ITypeConstraint typed)
            {
                var definition = typed.ConstraintType;
                if(definition is IConstructedType constructed)
                {
                    definition = constructed.Definition;
                }

                if(definition is IClassType)
                {
                    bases++;
                }
                else if(definition is IStructType or IEnumType)
                {
                    site.Invalidate(target);
                    site.ValueBound(typed.ConstraintType, anchor);
                }
            }
            else if(bound is IConstructorConstraint ctor)
            {
                if(ctor.ParameterTypes.Count == 0)
                {
                    parameterless = true;
                }
            }
            else if(!keywords.Add(bound.Kind))
            {
                site.DuplicateKeyword(target, anchor, bound.Kind);
                site.Remove(target, index);
                end--;
                index--;
            }
        }

        if(bases > 1)
        {
            site.Invalidate(target);
            site.MultipleBases(target, anchor);
        }

        if(keywords.Contains(TypeParameterConstraintKind.Struct))
        {
            if(bases > 0)
            {
                site.Invalidate(target);
                site.StructBase(target, anchor);
            }

            if(parameterless)
            {
                site.RedundantConstructor(target, anchor);
            }
        }

        Check(site, target, anchor, keywords, TypeParameterConstraintKind.Class, TypeParameterConstraintKind.Struct);
        Check(site, target, anchor, keywords, TypeParameterConstraintKind.Class, TypeParameterConstraintKind.Stampable);
        Check(site, target, anchor, keywords, TypeParameterConstraintKind.Readonly, TypeParameterConstraintKind.Mutable);
        Check(site, target, anchor, keywords, TypeParameterConstraintKind.Linear, TypeParameterConstraintKind.Affine);
        Check(site, target, anchor, keywords, TypeParameterConstraintKind.Linear, TypeParameterConstraintKind.Relevant);
        Check(site, target, anchor, keywords, TypeParameterConstraintKind.Affine, TypeParameterConstraintKind.Relevant);
        return end;
    }

    private static void Check(IConstraintSite site, ITypeParameter target, SyntaxNode? anchor,
        HashSet<TypeParameterConstraintKind> keywords, TypeParameterConstraintKind left, TypeParameterConstraintKind right)
    {
        if(keywords.Contains(left) && keywords.Contains(right))
        {
            site.Invalidate(target);
            site.Conflict(target, anchor, left, right);
        }
    }
}