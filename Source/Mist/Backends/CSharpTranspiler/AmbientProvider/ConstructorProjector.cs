using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.AmbientProvider;

internal static class ConstructorProjector
{
    public static void Project(ConcreteType concreteType, Type clrType, AmbientTypeResolver resolver)
    {
        concreteType.ConstructorsList.AddRange(Of(concreteType, clrType, resolver));
    }

    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = MetadataOnlyReflection.Justification)]
    public static IEnumerable<Constructor> Of(ConcreteType concreteType, Type clrType, AmbientTypeResolver resolver)
    {
        var constructors = clrType.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly);

        foreach(var ctor in constructors)
        {
            if(!ctor.IsPublic && !ctor.IsFamily && !ctor.IsFamilyOrAssembly)
            {
                continue;
            }

            var nativeParameters = ctor.GetParameters();
            var parameters = ParameterProjector.Project(nativeParameters, concreteType.Scope, resolver);
            if(parameters is null)
            {
                continue;
            }

            var modifiers = new MemberModifiers
            {
                Accessibility = ClrAccessibilityMap.FromMethod(ctor),
            };

            var projected = new Constructor(concreteType.Name, concreteType, parameters, modifiers)
            {
                DeclaringType = concreteType,
                NativeParameterDefaults = [.. nativeParameters.Select(parameter => parameter.IsOptional ? parameter.RawDefaultValue : null)],
                SetsRequiredMembers = ClrAttributes.Contain(
                    ctor.GetCustomAttributesData(), "System.Diagnostics.CodeAnalysis.SetsRequiredMembersAttribute"),
                ClrHidesAttribute = ClrAttributes.AnyUnreadable(ctor.GetCustomAttributesData()),
            };
            AttributeProjector.Project(ctor, projected.AttributesList, concreteType.Scope, resolver);
            yield return projected;
        }
    }
}