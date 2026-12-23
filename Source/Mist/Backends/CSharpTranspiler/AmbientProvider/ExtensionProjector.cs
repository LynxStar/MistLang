using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using ParameterModifier = Mist.ProgramModel.Model.Enums.ParameterModifier;
using ProgramModelType = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.AmbientProvider;

internal static class ExtensionProjector
{
    private const string ExtensionAttributeFullName =
        "System.Runtime.CompilerServices.ExtensionAttribute";

    /// <summary>
    /// Each extension method gets its own <see cref="ExtensionBlock"/> because generic extension methods
    /// resolve their receiver to distinct type instances, each method's TSource being a unique TypeParameter.
    /// A namespace waits for its first lookup unless a class in it comes from one of <paramref name="upFront"/>.
    /// </summary>
    public static void ProjectExtensions(
        Dictionary<string, Type> clrTypes,
        AmbientTypeResolver resolver,
        ProgramModelType programModel,
        IReadOnlySet<Assembly>? upFront = null)
    {
        // Static class in CLR = abstract + sealed.
        foreach(var declaring in clrTypes.Values.Where(clrType => clrType.IsAbstract && clrType.IsSealed)
            .GroupBy(clrType => clrType.Namespace ?? ""))
        {
            var ns = programModel.GetOrAddNamespace(declaring.Key);
            ns.DeferExtensions(() =>
            {
                foreach(var extensionClass in declaring.Where(HasExtensionAttribute))
                {
                    ScanExtensionClass(extensionClass, resolver, programModel);
                }
            });

            if(upFront is not null && declaring.Any(clrType => upFront.Contains(clrType.Assembly)))
            {
                _ = ns.Extensions;
            }
        }
    }

    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = MetadataOnlyReflection.Justification)]
    private static void ScanExtensionClass(
        Type extensionClass,
        AmbientTypeResolver resolver,
        ProgramModelType programModel)
    {
        var namespaceName = extensionClass.Namespace ?? "";

        MethodInfo[] methods;
        try
        {
            methods = extensionClass.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly);
        }
        catch
        {
            return;
        }

        foreach(var method in methods)
        {
            if(!IsExtensionMethod(method))
            {
                continue;
            }

            try
            {
                ProjectExtensionMethod(method, namespaceName, resolver, programModel);
            }
            catch(Exception exception) when(GenericConstraintProjector.IsMetadataFailure(exception))
            {
                continue;
            }
        }
    }

    private static void ProjectExtensionMethod(
        MethodInfo method,
        string namespaceName,
        AmbientTypeResolver resolver,
        ProgramModelType programModel)
    {
        ParameterInfo[] allParams;
        try
        {
            allParams = method.GetParameters();
        }
        catch
        {
            return;
        }

        if(allParams.Length == 0)
        {
            return;
        }

        // The receiver is read before anything is resolved: its CLR shape decides which type parameters
        // belong to the block, and those have to be in place for the receiver type to reference them.
        var receiverParam = allParams[0];
        var receiverClrType = receiverParam.ParameterType.IsByRef
            ? receiverParam.ParameterType.GetElementType()!
            : receiverParam.ParameterType;

        if(HasPointerType(receiverClrType))
        {
            return;
        }

        // Parented to null: ambient extensions have no file scope.
        var blockScope = new ExtensionScope(null);
        var extensionBlock = new ExtensionBlock("self", namespaceName, blockScope, null);

        var methodScope = new MethodScope(blockScope) { IsStatic = true };

        var clrTypeParams = method.IsGenericMethodDefinition
            ? method.GetGenericArguments()
            : [];

        var methodTypeParameters = ProjectTypeParameters(
            clrTypeParams, receiverClrType, extensionBlock, blockScope, methodScope, resolver);

        if(methodTypeParameters is null)
        {
            return;
        }

        // The receiver may only name block-level parameters, so it resolves against the block.
        var receiverType = resolver.Resolve(receiverClrType, blockScope, TupleElementNames.Of(receiverParam, receiverClrType));
        if(receiverType is ErrorType or NotProjectedType)
        {
            return;
        }

        // Everything else may name both levels, so it resolves against the method.
        var returnType = resolver.ResolveInbound(
            method.ReturnType,
            methodScope,
            ClrNullability.ResultIsNonNull(method.ReturnParameter, method),
            TupleElementNames.Of(method.ReturnParameter, method.ReturnType));
        if(returnType is ErrorType or NotProjectedType)
        {
            return;
        }

        var remainingClrParams = allParams[1..];
        var parameters = ParameterProjector.Project(remainingClrParams, methodScope, resolver);
        if(parameters is null)
        {
            return;
        }

        extensionBlock.ResolvedReceiverType = receiverType;

        // NOT static, though the CLR method is. An extension block's members are reached THROUGH a
        // receiver, which is what `self` names and what makes them instance-shaped in Mist; a
        // Mist-declared block marks none of them static either.
        var modifiers = new MemberModifiers
        {
            Accessibility = Accessibility.Public,
            IsRef = method.ReturnType.IsByRef,
            ReturnsReadonlyRef = ParameterProjector.IsReadonlyRef(method.ReturnParameter),
            IsClrProjected = true,
            ClrResultIsNonNull = ClrNullability.ResultIsNonNull(method.ReturnParameter, method),
        };

        var projected = new Method(method.Name, returnType, parameters, modifiers)
        {
            Scope = methodScope,
            ProjectedBlock = extensionBlock,
            SequenceLengthOperation = ClrSequenceLengths.Of(method),
            ClrReceiver = Receiver(method, receiverParam),
            ClrHidesAttribute = ClrAttributes.AnyUnreadable(method.GetCustomAttributesData()),
        };

        projected.TypeParametersList.AddRange(methodTypeParameters);
        foreach(var typeParameter in projected.TypeParametersList)
        {
            typeParameter.DeclaringMethod = projected;
        }

        AttributeProjector.Project(method, projected.AttributesList, methodScope, resolver);

        extensionBlock.MethodsList.Add(projected);

        var ns = programModel.GetOrAddNamespace(namespaceName);
        if(!ns.Extensions.TryGetValue(receiverType, out var list))
        {
            list = [];
            ns.Extensions[receiverType] = list;
        }

        list.Add(extensionBlock);
    }

    /// <summary>
    /// C# reads a method by the ref-safety rules its module was compiled under. A module without the attribute predates
    /// the rule that a ref struct result may refer to what a by-ref parameter names, so its receiver counts as scoped.
    /// </summary>
    private static ParameterModifier Receiver(MethodInfo method, ParameterInfo receiver)
    {
        var modifier = ParameterProjector.BuildModifier(receiver);
        return modifier.IsRef && !method.ReturnType.IsByRef
            && !ClrAttributes.Contain(method.Module.GetCustomAttributesData(), "System.Runtime.CompilerServices.RefSafetyRulesAttribute")
                ? modifier with { IsScoped = true }
                : modifier;
    }

    /// <summary>
    /// Returns the method-level type parameters; the block-level ones are added to
    /// <paramref name="extensionBlock"/>.
    /// <para>
    /// The CLR has no extension blocks -- a method's type parameters are one flat list -- so resugaring
    /// has to decide where each came from. A parameter the receiver type mentions was the block's; the
    /// rest were the method's.
    /// </para>
    /// <para>
    /// Ordinals stay as the CLR numbered them rather than becoming positions within either list,
    /// because the constraint projection below indexes back into the flat CLR list by ordinal.
    /// </para>
    /// </summary>
    private static List<TypeParameter>? ProjectTypeParameters(
        Type[] clrTypeParams,
        Type receiverClrType,
        ExtensionBlock extensionBlock,
        ExtensionScope blockScope,
        MethodScope methodScope,
        AmbientTypeResolver resolver)
    {
        var methodTypeParameters = new List<TypeParameter>();
        if(clrTypeParams.Length == 0)
        {
            return methodTypeParameters;
        }

        var blockLevel = PartitionBlockLevel(clrTypeParams, receiverClrType);

        // Both sets are created before any constraint is resolved, so a constraint may name any
        // parameter regardless of which level it landed on.
        for(var i = 0; i < clrTypeParams.Length; i++)
        {
            var clrParam = clrTypeParams[i];

            // Null declaring type: these belong to the block or the method, never to a type.
            if(blockLevel.Contains(clrParam))
            {
                extensionBlock.TypeParametersList.Add(new TypeParameter(clrParam.Name, i, blockScope, null!));
            }
            else
            {
                var typeParam = new TypeParameter(clrParam.Name, i, methodScope, null!);
                methodTypeParameters.Add(typeParam);
                methodScope.DeclareType(clrParam.Name, typeParam);
            }
        }

        // Resolved against the method scope, which sees both levels through its parent.
        foreach(var typeParam in extensionBlock.TypeParametersList)
        {
            if(!GenericConstraintProjector.Project(typeParam, clrTypeParams[typeParam.Ordinal], methodScope, resolver))
            {
                return null;
            }
        }

        foreach(var typeParam in methodTypeParameters)
        {
            if(!GenericConstraintProjector.Project(typeParam, clrTypeParams[typeParam.Ordinal], methodScope, resolver))
            {
                return null;
            }
        }

        return methodTypeParameters;
    }

    /// <summary>
    /// The type parameters that belong to the block: those the receiver type mentions, plus any a
    /// block-level parameter's constraints mention.
    /// <para>
    /// The second part is what makes a block-level parameter constrained by a method-level one
    /// representable. Both would need to be visible at the block, and the method scope is the inner
    /// one, so the referenced parameter is promoted instead. Iterated to a fixed point, since a
    /// promoted parameter's own constraints may pull in more.
    /// </para>
    /// </summary>
    private static HashSet<Type> PartitionBlockLevel(Type[] clrTypeParams, Type receiverClrType)
    {
        var blockLevel = new HashSet<Type>();

        foreach(var clrParam in clrTypeParams)
        {
            if(Mentions(receiverClrType, clrParam))
            {
                _ = blockLevel.Add(clrParam);
            }
        }

        var changed = true;
        while(changed)
        {
            changed = false;

            foreach(var promoted in blockLevel.ToArray())
            {
                foreach(var constraint in promoted.GetGenericParameterConstraints())
                {
                    foreach(var clrParam in clrTypeParams)
                    {
                        if(!blockLevel.Contains(clrParam) && Mentions(constraint, clrParam))
                        {
                            _ = blockLevel.Add(clrParam);
                            changed = true;
                        }
                    }
                }
            }
        }

        return blockLevel;
    }

    private static bool Mentions(Type type, Type candidate)
    {
        if(type.IsGenericParameter)
        {
            return type == candidate;
        }

        if(type.HasElementType)
        {
            var element = type.GetElementType();
            return element is not null && Mentions(element, candidate);
        }

        if(type.IsGenericType)
        {
            foreach(var argument in type.GetGenericArguments())
            {
                if(Mentions(argument, candidate))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// SpecialName methods are property and event accessors.
    /// </summary>
    private static bool IsExtensionMethod(MethodInfo method)
    {
        if(method.IsSpecialName)
        {
            return false;
        }

        return HasExtensionAttribute(method);
    }

    private static bool HasExtensionAttribute(MemberInfo member)
    {
        try
        {
            return ClrAttributes.Contain(member.GetCustomAttributesData(), ExtensionAttributeFullName);
        }
        catch
        {
            return false;
        }
    }

    private static bool HasPointerType(Type type)
    {
        return type.IsPointer || (type.IsByRef && type.GetElementType()!.IsPointer);
    }
}