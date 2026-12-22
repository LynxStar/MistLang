using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// C# refuses <c>protected</c> inside a struct, which nothing can derive from there. Mist has already enforced it, so
/// the emitted member has only to reach every use Mist admits. Private does not: a derived struct is a C# type of its
/// own, and it names a static member and a nested type through the struct that declares them. Internal does, since
/// a project is emitted into one assembly with the projects it references. A member stays private where
/// it names a restricted .NET type or a Mist type that exposes one: neither can be widened to reach as far as internal.
/// </summary>
internal static class StructAccessibility
{
    public static Accessibility Of(Accessibility declared, IMistType? holder, object member)
    {
        if(declared is not Accessibility.Protected || holder is not StructType structure)
        {
            return declared;
        }

        return NestedUnionDependencies.Written(member).Any(type => NestedUnionDependencies.IsConfined(TypeNameEmitter.Closed(type), structure))
            ? Accessibility.Private
            : Accessibility.Internal;
    }
}