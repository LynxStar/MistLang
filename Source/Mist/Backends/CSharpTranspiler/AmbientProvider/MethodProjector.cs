using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.AmbientProvider;

internal static class MethodProjector
{
    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = MetadataOnlyReflection.Justification)]
    public static void Project(MemberType memberType, Type clrType, AmbientTypeResolver resolver)
    {
        var methods = clrType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
        var trusted = ClrReadonlyMembers.Of(clrType);

        foreach(var method in methods)
        {
            if(Judge(method, memberType, trusted, resolver, out var withheld) is { } projected)
            {
                memberType.MethodsList.Add(projected);
            }
            else if(withheld is { } reason)
            {
                memberType.WithheldMembers.Add(reason.Snapshot(method));
            }
        }
    }

    internal static Method? Judge(
        MethodInfo method, MemberType memberType, ClrReadonlyMembers? trusted, AmbientTypeResolver resolver, out Withholding? withheld)
    {
        if(SkipReason(method) is { } reason)
        {
            withheld = new Withholding(reason);
            return null;
        }

        return ProjectMethod(method, memberType, trusted, resolver, out withheld);
    }

    private static Method? ProjectMethod(
        MethodInfo method, MemberType memberType, ClrReadonlyMembers? trusted, AmbientTypeResolver resolver, out Withholding? withheld)
    {
        withheld = null;

        var methodScope = new MethodScope(memberType.Scope)
        {
            IsStatic = method.IsStatic,
        };

        var typeParameters = new List<TypeParameter>();
        if(method.IsGenericMethodDefinition)
        {
            if(!ProjectMethodTypeParameters(method, methodScope, memberType, typeParameters, resolver))
            {
                withheld = new Withholding(WithholdingReason.UnresolvableConstraint);
                return null;
            }
        }

        var returnType = resolver.ResolveInbound(
            method.ReturnType,
            methodScope,
            ClrNullability.ResultIsNonNull(method.ReturnParameter, method),
            TupleElementNames.Of(method.ReturnParameter, method.ReturnType));
        if(returnType is ErrorType or NotProjectedType)
        {
            withheld = new Withholding(WithholdingReason.UnresolvableType, method.ReturnType);
            return null;
        }

        var parameters = ParameterProjector.Project(method.GetParameters(), methodScope, resolver, out var unresolvable);
        if(parameters is null)
        {
            withheld = new Withholding(WithholdingReason.UnresolvableType, unresolvable);
            return null;
        }

        var modifiers = new MemberModifiers
        {
            Accessibility = ClrAccessibilityMap.FromMethod(method),
            IsStatic = method.IsStatic,
            IsReadonly = ClrAttributes.Contain(method.GetCustomAttributesData(), "System.Runtime.CompilerServices.IsReadOnlyAttribute"),
            IsRef = method.ReturnType.IsByRef,
            ReturnsReadonlyRef = ParameterProjector.IsReadonlyRef(method.ReturnParameter),
            IsClrProjected = true,
            ClrResultIsNonNull = ClrNullability.ResultIsNonNull(method.ReturnParameter, method),
        };

        modifiers = trusted?.Promised(method, modifiers) ?? modifiers;

        var newSlot = method.IsVirtual && (method.Attributes & MethodAttributes.NewSlot) != 0;
        var nativeOverride = newSlot ? ResolveClassOverride(method, memberType, resolver) : null;

        var projected = new Method(method.Name, returnType, parameters, modifiers)
        {
            DeclaringType = memberType,
            Scope = methodScope,
            SequenceLengthOperation = ClrSequenceLengths.Of(method),
            IsProjectedRangeSlice = IsRangeSlice(method),
            IsNativeNewSlot = newSlot && nativeOverride is null,
            NativeMetadataToken = method.MetadataToken,
            NativeOverride = nativeOverride,
            IsClrStaticInterfaceSlot = IsStaticInterfaceSlot(method),
            HasNativeBody = method.DeclaringType is { IsInterface: true } && method.IsPublic && !method.IsStatic && !method.IsAbstract,
            SlotKind = SlotKindOf(method, nativeOverride is not null),
            ClrHidesAttribute = ClrAttributes.AnyUnreadable(method.GetCustomAttributesData()),
        };

        projected.TypeParametersList.AddRange(typeParameters);
        foreach(var typeParameter in projected.TypeParametersList)
        {
            typeParameter.DeclaringMethod = projected;
        }

        AttributeProjector.Project(method, projected.AttributesList, methodScope, resolver);

        return projected;
    }

    private static (ConcreteType Owner, int Token)? ResolveClassOverride(
        MethodInfo method, MemberType memberType, AmbientTypeResolver resolver)
    {
        return NativeMethodImplementations.ClassOverride(method, resolver.MetadataRows) is var (owner, token)
            && resolver.Resolve(owner, memberType.Scope) is ConcreteType baseType
            ? (baseType, token)
            : null;
    }

    internal static bool IsStaticInterfaceSlot(MethodInfo method)
    {
        return method is { IsStatic: true, IsVirtual: true, DeclaringType.IsInterface: true };
    }

    internal static bool IsRangeSlice(MethodInfo method)
    {
        return method.Name == "Slice" && !method.IsStatic && !method.IsGenericMethod
            && method.GetParameters() is [var start, var length]
            && start.ParameterType.FullName == typeof(int).FullName
            && length.ParameterType.FullName == typeof(int).FullName;
    }

    internal static NativeSlotKind SlotKindOf(PropertyInfo property, ClrMetadataRows metadata)
    {
        var accessor = property.GetMethod ?? property.SetMethod;
        return SlotKindOf(accessor, accessor is { IsFinal: true } && NativeMethodImplementations.ClassOverride(accessor, metadata) is not null);
    }

    internal static NativeSlotKind SlotKindOf(MethodInfo? method, bool hasClassOverride = false)
    {
        if(method is null || !method.IsVirtual || method.DeclaringType is { IsInterface: true })
        {
            return NativeSlotKind.None;
        }

        if(method.IsAbstract)
        {
            return NativeSlotKind.Required;
        }

        if(!method.IsFinal)
        {
            return NativeSlotKind.Defaulted;
        }

        // A final new slot is how the CLR spells a non-virtual member implementing an interface member, not a
        // sealed override, so C# offers nothing to fill and the member is an ordinary one.
        return hasClassOverride || (method.Attributes & MethodAttributes.NewSlot) == 0 ? NativeSlotKind.Sealed : NativeSlotKind.None;
    }

    /// <summary>
    /// Every parameter is declared before any constraint resolves, so a constraint may name another
    /// parameter of the same method.
    /// </summary>
    private static bool ProjectMethodTypeParameters(
        MethodInfo method,
        ITypeNameScope methodScope,
        MemberType declaringType,
        List<TypeParameter> typeParameters,
        AmbientTypeResolver resolver)
    {
        try
        {
            var clrTypeParams = method.GetGenericArguments();
            for(var i = 0; i < clrTypeParams.Length; i++)
            {
                var clrParam = clrTypeParams[i];
                var typeParam = new TypeParameter(clrParam.Name, i, (Scope)methodScope, declaringType);
                typeParameters.Add(typeParam);
                methodScope.DeclareType(clrParam.Name, typeParam);
            }

            for(var i = 0; i < clrTypeParams.Length; i++)
            {
                if(!GenericConstraintProjector.Project(typeParameters[i], clrTypeParams[i], (Scope)methodScope, resolver))
                {
                    return false;
                }
            }

            return true;
        }
        catch(Exception exception) when(GenericConstraintProjector.IsMetadataFailure(exception))
        {
            return false;
        }
    }

    private static WithholdingReason? SkipReason(MethodInfo method)
    {
        if(!method.IsPublic && !method.IsFamily && !method.IsFamilyOrAssembly)
        {
            return WithholdingReason.NonPublic;
        }

        // Property and event accessors are marked as SpecialName.
        if(method.IsSpecialName)
        {
            return WithholdingReason.AccessorOrOperator;
        }

        if(method.Name == "Finalize" && method.GetParameters().Length == 0 && method.DeclaringType != typeof(object))
        {
            return WithholdingReason.Finalizer;
        }

        return null;
    }
}