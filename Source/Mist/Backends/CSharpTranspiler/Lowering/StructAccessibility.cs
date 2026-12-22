using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// C# refuses <c>protected</c> inside a struct, which nothing can derive from there. Mist has already enforced it, so
/// the emitted member has only to reach every use Mist admits. Private does not: a derived struct is a C# type of its
/// own, and it names a static member, a constructor and a nested type through the struct that declares them. Internal
/// does, since a project is emitted into one assembly with the projects it references.
/// </summary>
internal static class StructAccessibility
{
    public static Accessibility Of(Accessibility declared, IMistType? holder)
    {
        return declared is Accessibility.Protected && holder is StructType ? Accessibility.Internal : declared;
    }

    public static MemberModifiers Of(MemberModifiers declared, IMistType? holder)
    {
        return declared with { Accessibility = Of(declared.Accessibility, holder) };
    }
}