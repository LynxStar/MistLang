using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// How a body spells its own receiver: <c>this</c> inside a type, and a receiver parameter where the body
/// is written outside the type it runs on. Inside the extension block that carries an intrinsic type's
/// Mist-bodied members an implicit reference to a sibling member has to name it too, C# resolving nothing
/// through an extension block's receiver by bare name; inside a conversion running a <c>Clone</c> body every
/// implicit member does, since a bare name would resolve against the newtype the conversion is written in.
/// </summary>
internal static class ReceiverSpelling
{
    public const string Carrier = "@this";

    [ThreadStatic]
    private static IMistType? carried;

    [ThreadStatic]
    private static bool qualifiesEveryMember;

    [field: ThreadStatic]
    public static ExtensionBlock? Extension { get; private set; }

    [field: ThreadStatic]
    public static bool HasCell { get; private set; }

    public static IMistType? CarriedType => carried;

    public static IMistType? CellOwner => HasCell ? carried : null;

    public static string This => carried is null ? "this" : HasCell ? Carrier + ".Value" : Carrier;

    public static bool Carries => carried is not null;

    public static string Qualifier(MemberType? declaringType, bool isStatic)
    {
        if(carried is null || declaringType is null || (isStatic && HasCell) || (!qualifiesEveryMember && !ReferenceEquals(declaringType, carried)))
        {
            return "";
        }

        return (isStatic ? TypeNameEmitter.Emit(UnsafeReach.Closed(declaringType)) : This) + ".";
    }

    public static IDisposable Enter(IMistType type, bool qualifiesEveryMember = false, bool hasCell = false)
    {
        var scope = new Scope(carried, ReceiverSpelling.qualifiesEveryMember, Extension, HasCell);
        carried = type;
        HasCell = hasCell;
        ReceiverSpelling.qualifiesEveryMember = qualifiesEveryMember;
        return scope;
    }

    public static IDisposable EnterExtension(ExtensionBlock block)
    {
        var scope = new Scope(carried, qualifiesEveryMember, Extension, HasCell);
        Extension = block;
        return scope;
    }

    private sealed class Scope(IMistType? outer, bool outerQualifies, ExtensionBlock? outerExtension, bool outerCell) : IDisposable
    {
        public void Dispose()
        {
            carried = outer;
            HasCell = outerCell;
            qualifiesEveryMember = outerQualifies;
            Extension = outerExtension;
        }
    }
}