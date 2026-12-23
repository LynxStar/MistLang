using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The runtime binder reads an object by the narrowest of its types the call may name, so a class closed with a
/// private or protected nested type has no members outside that type's scope. Where a program closes a generic with
/// one and also views a class closed with <c>unknown</c>, every nested type is reachable across the assembly: all of
/// them, because C# refuses a member whose type is less accessible than the type that declares it.
/// </summary>
internal static class UnknownViewAccess
{
    [ThreadStatic]
    private static bool granted;

    public static IDisposable Enter(ProgramModelClass model)
    {
        return Enter(Needed(model));
    }

    public static bool Grants(IMistType type)
    {
        return granted && ((type as ConstructedType)?.Definition ?? type) is DeclaredType { DeclaringType: MemberType };
    }

    internal static bool Needed(ProgramModelClass model)
    {
        return SourceTypes.Of(model).Any(IsRestricted)
            && model.TypeInterner.ConstructedTypes.Any(type => type.Definition is ClassType && UnknownViews.IsClosedWithUnknown(type))
            && SlotSensitivity.Closings(model, [.. SourceBodies.Of(model).Select(body => body.Root)]).Any(closing => closing.Arguments.Any(IsRestricted));
    }

    private static bool IsRestricted(IMistType type)
    {
        return Declarations.Effective(type) is Accessibility.Private or Accessibility.Protected;
    }

    private static Scope Enter(bool grant)
    {
        var enclosing = granted;
        granted = grant;
        return new Scope(enclosing);
    }

    private sealed class Scope(bool enclosing) : IDisposable
    {
        public void Dispose()
        {
            granted = enclosing;
        }
    }
}