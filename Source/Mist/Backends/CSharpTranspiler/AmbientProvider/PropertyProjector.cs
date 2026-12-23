using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.AmbientProvider;

internal static class PropertyProjector
{
    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = MetadataOnlyReflection.Justification)]
    public static void Project(MemberType memberType, Type clrType, AmbientTypeResolver resolver)
    {
        var properties = clrType.GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
        var trusted = ClrReadonlyMembers.Of(clrType);

        foreach(var prop in properties)
        {
            var isIndexer = IndexerProjector.IsIndexer(prop);
            if(isIndexer is null)
            {
                var reason = HasVisibleAccessor(prop) ? WithholdingReason.UnresolvableType : WithholdingReason.NonPublic;
                memberType.WithheldMembers.Add(new Withholding(reason).Snapshot(prop));
            }

            if(isIndexer is not false)
            {
                continue;
            }

            if(Judge(prop, memberType, trusted, resolver, out var withheld) is { } projected)
            {
                memberType.PropertiesList.Add(projected);
            }
            else if(withheld is { } reason)
            {
                memberType.WithheldMembers.Add(reason.Snapshot(prop));
            }
        }
    }

    internal static Property? Judge(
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

        var projected = new Property(prop.Name, resolvedType, modifiers)
        {
            DeclaringType = memberType,
            Getter = CreateGetter(prop, modifiers, trusted),
            Setter = CreateSetter(prop),
            SlotKind = MethodProjector.SlotKindOf(prop, resolver.MetadataRows),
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

    private static PropertyAccessor? CreateGetter(PropertyInfo prop, MemberModifiers modifiers, ClrReadonlyMembers? trusted)
    {
        if(prop.GetMethod is { } getMethod && IsVisibleMethod(getMethod))
        {
            return new PropertyAccessor
            {
                Accessibility = ClrAccessibilityMap.FromMethod(getMethod),
                IsClrStaticInterfaceSlot = MethodProjector.IsStaticInterfaceSlot(getMethod),
                OwnModifiers = trusted?.Promised(getMethod, modifiers),
            };
        }

        return null;
    }

    internal static PropertyAccessor? CreateSetter(PropertyInfo prop)
    {
        var setMethod = prop.SetMethod;
        if(!IsVisibleMethod(setMethod))
        {
            return null;
        }

        var isInit = setMethod!.ReturnParameter
            .GetRequiredCustomModifiers()
            .Any(t => t.FullName == "System.Runtime.CompilerServices.IsExternalInit");

        return new PropertyAccessor
        {
            IsInit = isInit,
            Accessibility = ClrAccessibilityMap.FromMethod(setMethod),
            IsClrStaticInterfaceSlot = MethodProjector.IsStaticInterfaceSlot(setMethod),
            HasNativeBody = setMethod.DeclaringType is { IsInterface: true } && !setMethod.IsStatic && !setMethod.IsAbstract,
            IsClrReadonly = setMethod.DeclaringType is { IsValueType: true }
                && ClrAttributes.Contain(setMethod.GetCustomAttributesData(), "System.Runtime.CompilerServices.IsReadOnlyAttribute"),
        };
    }
}