using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Scopes;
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
    private static bool qualifiesEveryMember;

    [field: ThreadStatic]
    public static ExtensionBlock? Extension { get; private set; }

    [ThreadStatic]
    private static bool? asyncReceiverCell;

    [ThreadStatic]
    private static string? carriedName;

    [ThreadStatic]
    private static string? abstractDefaultReceiver;

    [field: ThreadStatic]
    public static bool IsReadonly { get; private set; }

    public static bool HasCell => asyncReceiverCell == true;

    [field: ThreadStatic]
    public static bool IsLent { get; private set; }

    public static bool QualifiesBackingStorage => asyncReceiverCell.HasValue;

    [field: ThreadStatic]
    public static IMistType? CarriedType { get; private set; }

    public static IMistType? CellOwner => HasCell ? CarriedType : null;

    public static string This => CarriedType is null ? abstractDefaultReceiver ?? "this" : (carriedName ?? Carrier) + (HasCell ? ".Value" : "");

    public static bool Carries => CarriedType is not null;

    public static string Qualifier(MemberType? declaringType, bool isStatic, string? name = null)
    {
        if(abstractDefaultReceiver is not null && declaringType is AbstractType && !isStatic)
        {
            return This + ".";
        }

        if(isStatic && declaringType is not null && NestedUnionPlacement.SkippedOwner(declaringType) is { } skipped)
        {
            return TypeNameEmitter.Emit(skipped) + ".";
        }

        if(isStatic && declaringType is not null && UnsafeReach.EnclosingOwner(declaringType) is { } enclosing)
        {
            return TypeNameEmitter.Emit(enclosing) + ".";
        }

        if(isStatic && declaringType is not null && DefaultMemberDuplication.Written is { Entry.Method.DeclaringType: { } contract }
            && UnsafeReach.Around(contract, declaringType) is { } around)
        {
            return TypeNameEmitter.Emit(around.Closing) + ".";
        }

        if(isStatic && declaringType is not null && name is not null && CopyReach.HiddenOwner(BodyEmitter.EnclosingType ?? FieldReceiver.Emitting, declaringType, name) is { } hidden)
        {
            return TypeNameEmitter.Emit(hidden) + ".";
        }

        if(CarriedType is null || declaringType is null || (isStatic && HasCell) || (!qualifiesEveryMember && !ReferenceEquals(declaringType, CarriedType)))
        {
            return isStatic && declaringType is not null && name is not null && HiddenOwner(declaringType, name) is { } outer ? TypeNameEmitter.Emit(outer) + "." : "";
        }

        if(!isStatic)
        {
            return This + ".";
        }

        var owner = UnsafeReach.Closed(declaringType);

        return TypeNameEmitter.Emit(owner is MemberType open ? RespelledGroups.OpenOwner(open) : owner) + ".";
    }

    /// <summary>
    /// The enclosing type whose static a bare name means, where C# would stop at an instance member of a nearer enclosing
    /// type. Mist leaves that member out of the lookup, since a nested type holds no receiver for it.
    /// </summary>
    private static IMistType? HiddenOwner(MemberType declaringType, string name)
    {
        var isHidden = false;
        var body = BodyEmitter.EnclosingType ?? FieldReceiver.Emitting;
        for(var type = ((body as ConstructedType)?.Definition ?? body) as MistType; type is not null; type = type.DeclaringType)
        {
            if(UnsafeReach.DerivesFrom(type, declaringType))
            {
                var owner = UnsafeReach.ClosedOwner(declaringType, type);
                return !isHidden ? null : owner is MemberType open ? RespelledGroups.OpenOwner(open) : owner;
            }

            isHidden |= TypeMemberLookup.Find(type, LookupRequest.Member(name, MemberVisibility.InstanceOnly, locationNode: null)) is not NotFoundResult;
        }

        return null;
    }

    public static ReadonlyScope WithReadonly(bool isReadonly)
    {
        var scope = new ReadonlyScope(IsReadonly);
        IsReadonly = isReadonly;
        return scope;
    }

    internal readonly struct ReadonlyScope(bool previous) : IDisposable
    {
        public void Dispose()
        {
            IsReadonly = previous;
        }
    }

    public static IDisposable Enter(IMistType type, bool qualifiesEveryMember = false, bool? hasCell = null, string? name = null, bool isLent = false)
    {
        var scope = new Scope(CarriedType, ReceiverSpelling.qualifiesEveryMember, Extension, asyncReceiverCell, carriedName, IsLent);
        IsLent = isLent;
        CarriedType = type;
        carriedName = name;
        asyncReceiverCell = hasCell;
        ReceiverSpelling.qualifiesEveryMember = qualifiesEveryMember;
        return scope;
    }

    public static IDisposable EnterExtension(ExtensionBlock block)
    {
        var scope = new Scope(CarriedType, qualifiesEveryMember, Extension, asyncReceiverCell, carriedName, IsLent);
        Extension = block;
        return scope;
    }

    public static IDisposable EnterAbstractDefault(string interfaceName)
    {
        var scope = new AbstractDefaultScope(abstractDefaultReceiver);
        abstractDefaultReceiver = $"(({interfaceName})this)";
        return scope;
    }

    private sealed class AbstractDefaultScope(string? previous) : IDisposable
    {
        public void Dispose()
        {
            abstractDefaultReceiver = previous;
        }
    }

    private sealed class Scope(IMistType? outer, bool outerQualifies, ExtensionBlock? outerExtension, bool? outerCell, string? outerName, bool outerLent) : IDisposable
    {
        public void Dispose()
        {
            CarriedType = outer;
            asyncReceiverCell = outerCell;
            carriedName = outerName;
            IsLent = outerLent;
            qualifiesEveryMember = outerQualifies;
            Extension = outerExtension;
        }
    }
}