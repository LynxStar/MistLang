using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.AmbientProvider;

/// <summary>
/// In the CLR an indexer is a property with parameters.
/// </summary>
internal static class IndexerProjector
{
    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = MetadataOnlyReflection.Justification)]
    public static void Project(MemberType memberType, Type clrType, AmbientTypeResolver resolver)
    {
        var properties = clrType.GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
        var trusted = ClrReadonlyMembers.Of(clrType);

        foreach(var prop in properties)
        {
            if(IsIndexer(prop) is not true)
            {
                continue;
            }

            if(Judge(prop, memberType, trusted, resolver, out var withheld) is { } projected)
            {
                memberType.IndexersList.Add(projected);
            }
            else if(withheld is { } reason)
            {
                memberType.WithheldMembers.Add(reason.Snapshot(prop));
            }
        }
    }

    /// <summary>
    /// Null when the signature names a type the loaded assemblies do not hold, which skips the member.
    /// </summary>
    internal static bool? IsIndexer(PropertyInfo property)
    {
        try
        {
            return property.GetIndexParameters().Length > 0;
        }
        catch(Exception exception) when(GenericConstraintProjector.IsMetadataFailure(exception))
        {
            return null;
        }
    }

    internal static Indexer? Judge(
        PropertyInfo prop, MemberType memberType, ClrReadonlyMembers? trusted, AmbientTypeResolver resolver, out Withholding? withheld)
    {
        if(!HasVisibleAccessor(prop))
        {
            withheld = new Withholding(WithholdingReason.NonPublic);
            return null;
        }

        var resolvedType = resolver.ResolveInbound(
            prop.PropertyType,
            memberType.Scope,
            ClrNullability.ResultIsNonNull(prop, prop),
            TupleElementNames.Of(prop, prop.PropertyType));
        if(resolvedType is ErrorType or NotProjectedType)
        {
            withheld = new Withholding(WithholdingReason.UnresolvableType, prop.PropertyType);
            return null;
        }

        var parameters = ParameterProjector.Project(prop.GetIndexParameters(), memberType.Scope, resolver, out var unresolvable);
        if(parameters is null)
        {
            withheld = new Withholding(WithholdingReason.UnresolvableType, unresolvable);
            return null;
        }

        var accessibility = ClrAccessibilityMap.FromProperty(prop);
        var modifiers = new MemberModifiers
        {
            Accessibility = accessibility,
            IsStatic = (prop.GetMethod?.IsStatic ?? prop.SetMethod?.IsStatic) == true,
            IsRef = prop.PropertyType.IsByRef,
            ReturnsReadonlyRef = ParameterProjector.IsReadonlyRef(prop.GetMethod?.ReturnParameter),
            IsClrProjected = true,
            ClrResultIsNonNull = ClrNullability.ResultIsNonNull(prop, prop),
        };
        var getterModifiers = trusted?.Contains(prop.GetMethod) == true ? modifiers with { IsReadonly = true } : (MemberModifiers?)null;
        var getter = IsVisibleMethod(prop.GetMethod)
            ? new PropertyAccessor { Accessibility = ClrAccessibilityMap.FromMethod(prop.GetMethod!), OwnModifiers = getterModifiers }
            : null;
        var setter = IsVisibleMethod(prop.SetMethod) ? new PropertyAccessor { Accessibility = ClrAccessibilityMap.FromMethod(prop.SetMethod!) } : null;

        var projected = new Indexer(resolvedType, parameters, modifiers)
        {
            DeclaringType = memberType,
            Getter = getter,
            Setter = setter,
            SlotKind = MethodProjector.SlotKindOf(prop.GetMethod ?? prop.SetMethod),
        };

        AttributeProjector.Project(prop, projected.AttributesList, memberType.Scope, resolver);
        withheld = null;
        return projected;
    }

    private static bool HasVisibleAccessor(PropertyInfo prop)
    {
        return IsVisibleMethod(prop.GetMethod) || IsVisibleMethod(prop.SetMethod);
    }

    private static bool IsVisibleMethod(MethodInfo? method)
    {
        if(method is null)
        {
            return false;
        }

        return method.IsPublic || method.IsFamily || method.IsFamilyOrAssembly;
    }

}