using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.AmbientProvider;

internal static class StorageProjector
{
    /// <summary>
    /// A reference assembly reduces these structs' one <c>IntPtr</c> to a private <c>int</c>, which reads as unchangeable,
    /// yet that pointer names a GC handle-table slot whose target any copy of the struct can set.
    /// </summary>
    private static readonly HashSet<string> GcHandles = new(StringComparer.Ordinal)
    {
        "System.Runtime.InteropServices.GCHandle",
        "System.Runtime.InteropServices.GCHandle`1",
        "System.Runtime.InteropServices.PinnedGCHandle`1",
        "System.Runtime.InteropServices.WeakGCHandle`1",
        "System.Runtime.DependentHandle",
    };

    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = MetadataOnlyReflection.Justification)]
    public static void Project(ConcreteType concreteType, Type clrType, AmbientTypeResolver resolver)
    {
        var fields = new List<StorageField>();
        IMistType? baseType = null;
        var complete = false;
        try
        {
            complete = !ClrAttributes.Contain(
                clrType.Assembly.GetCustomAttributesData(), "System.Runtime.CompilerServices.ReferenceAssemblyAttribute");
            if(!complete && resolver.RuntimeStorage.Implementation(clrType) is { } implementation)
            {
                clrType = implementation;
                complete = true;
            }

            complete &= !ClrAttributes.Contain(
                clrType.GetCustomAttributesData(), "System.Runtime.CompilerServices.InlineArrayAttribute");
            if(clrType.BaseType is { FullName: not "System.Object" and not "System.ValueType" } baseClrType)
            {
                baseType = Resolve(baseClrType, concreteType.Scope, resolver);
                complete &= IsResolved(baseType);
            }

            foreach(var field in clrType.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                var type = Resolve(field.FieldType, concreteType.Scope, resolver);
                complete &= IsResolved(type);
                var visible = concreteType.FieldsList.Find(projected => !projected.Modifiers.IsStatic && projected.Name == field.Name);
                fields.Add(new StorageField(field.Name, type, visible));
                complete &= !ClrAttributes.Contain(
                    field.GetCustomAttributesData(), "System.Runtime.CompilerServices.FixedBufferAttribute");
            }

            if(clrType.FullName is { } name && GcHandles.Contains(name))
            {
                fields.Add(new StorageField("<handle>", ErrorType.Instance));
                complete = false;
            }
        }
        catch(Exception exception) when(GenericConstraintProjector.IsMetadataFailure(exception))
        {
            complete = false;
        }

        concreteType.ImportedStorage = new StorageLayout(complete, fields, baseType);
    }

    private static IMistType Resolve(Type clrType, Scope scope, AmbientTypeResolver resolver)
    {
        try
        {
            // By-ref field storage cannot inherit the value semantics of its referenced element.
            return clrType.IsByRef || clrType.IsPointer || clrType.IsFunctionPointer
                ? ErrorType.Instance
                : resolver.ResolveStorage(clrType, scope);
        }
        catch(Exception exception) when(GenericConstraintProjector.IsMetadataFailure(exception))
        {
            return ErrorType.Instance;
        }
    }

    private static bool IsResolved(IMistType type)
    {
        return type switch
        {
            ErrorType or NotProjectedType => false,
            IUnionType union => union.Constituents.All(IsResolved),
            _ => true,
        };
    }
}