using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class GenericEmissionProfile
{
    public static void Type(MemberType declaration, ConstructedType? closing, string emittedName)
    {
        if(EmissionProfile.Current is not { } profile || (declaration.TypeParametersList.Count == 0 && closing is null))
        {
            return;
        }

        var name = declaration.FullyQualifiedName;
        if(closing is not null)
        {
            profile.Generic(declaration, name, "type", "copied", closing.FullyQualifiedName);
        }
        else if(Monomorph.InScope() is { } width && width.Owns(declaration.TypeParametersList))
        {
            profile.Generic(declaration, name, "type", "per width", string.Join(",", width.Widths));
        }
        else
        {
            profile.Generic(declaration, name, "type", emittedName.Contains('<') ? "shared" : "erased", "");
        }
    }

    public static void Method(Method method, ExtensionBlock? block = null, bool? generic = null)
    {
        if(EmissionProfile.Current is not { } profile)
        {
            return;
        }

        var copy = UnionSpecialization.CopyOf(method);
        if(method.TypeParametersList.Count == 0 && (block is null || block.TypeParametersList.Count == 0) && copy is null)
        {
            return;
        }

        var name = DiagnosticSnapshot.Symbol(method, method.Name).Identity;
        if(block is not null)
        {
            name = $"{block.CarrierName}.{name}";
        }

        var kind = block is null ? "method" : "extension method";
        if(copy is not null)
        {
            profile.Generic(method, name, kind, "copied", UnionSpecialization.Name(method, copy));
        }
        else if(Monomorph.InScope() is { } width && width.Owns(method.TypeParametersList))
        {
            profile.Generic(method, name, kind, "per width", string.Join(",", width.Widths));
        }
        else
        {
            var isGeneric = generic ?? (method.TypeParametersList.Exists(parameter => !SlotRoutes.IsValueRouted(parameter))
                || SlotLift.Synthesized(method.TypeParametersList).Count > 0);
            profile.Generic(method, name, kind, isGeneric ? "shared" : "erased", "");
        }
    }

    public static void ExtensionProperty(Property property, ExtensionBlock block, string? copy, bool generic)
    {
        if(EmissionProfile.Current is { } profile && (block.TypeParametersList.Count > 0 || copy is not null))
        {
            var form = copy is not null ? "copied" : generic ? "shared" : "erased";
            profile.Generic(property, $"{block.CarrierName}.{property.Name}", "extension property", form, copy ?? "");
        }
    }
}