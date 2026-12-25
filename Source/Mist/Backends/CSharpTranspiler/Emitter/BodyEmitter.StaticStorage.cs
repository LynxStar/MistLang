using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// A read or a write of static storage that <see cref="StaticHolders"/> keeps per value: the holder the closing's
/// values find, then the member. A closing written in the program supplies its values as a call through it does, a
/// capture's initializer evaluated here and nowhere else; a bare name inside the type's own members, or a type
/// deriving from it, supplies the hidden field or the hidden parameters through the closing the enclosing type
/// names, which <see cref="SlotReach"/> refuses where nothing carries them. A struct holds copies of its
/// ancestors' statics, so a struct's own holder keeps them. The holder being built reaches its own members through
/// itself, which is also the one place a readonly static is assigned.
/// </summary>
internal static partial class BodyEmitter
{
    [ThreadStatic]
    private static StaticCopy? staticCopy;

    internal static IDisposable? CopyingStatics(MemberType owner, MemberType? declaring)
    {
        if(owner is not StructType receiving || declaring is not StructType source || ReferenceEquals(receiving, source))
        {
            return null;
        }

        var scope = new StaticCopy(receiving, source, staticCopy);
        staticCopy = scope;
        return scope;
    }

    private static string? HeldStorage(LookupResult? member, Expression? receiver, DiagnosticBag diagnostics)
    {
        return member switch
        {
            FieldResult { Field: var field } => HeldStorage(field, receiver, diagnostics)
                ?? (field.Modifiers.IsStatic ? CopiedNativeStorage(field.DeclaringType ?? field.StorageSource?.DeclaringType, receiver, StoredField.Name(field)) : null),
            PropertyResult { Property: var property } => HeldStorage(property, receiver, diagnostics)
                ?? (property.Modifiers.IsStatic ? CopiedNativeStorage(property.DeclaringType, receiver, IdentifierSpelling.Of(property.Name)) : null),
            _ => null,
        };
    }

    private static string? HeldStorage(Field field, Expression? receiver, DiagnosticBag diagnostics)
    {
        return HeldTarget(field, receiver) is { } target ? $"{Holder(target, receiver, diagnostics)}.{StoredField.Name(field)}" : null;
    }

    private static string? HeldStorage(Property property, Expression? receiver, DiagnosticBag diagnostics)
    {
        return HeldTarget(property, receiver) is { } target ? $"{Holder(target, receiver, diagnostics)}.{IdentifierSpelling.Of(property.Name)}" : null;
    }

    private static StorageTarget? HeldTarget(MemberAccessExpression access)
    {
        return access.Member switch
        {
            FieldResult { Field: var field } => HeldTarget(field, access.Receiver),
            PropertyResult { Property: var property } => HeldTarget(property, access.Receiver),
            _ => null,
        };
    }

    private static StorageTarget? HeldTarget(Field field, Expression? receiver)
    {
        return (field.DeclaringType ?? field.StorageSource?.DeclaringType) is { } declaring
            && StaticTarget(declaring, receiver) is var target && StaticHolders.IsHeld(field, target.Owner)
            ? target
            : null;
    }

    private static StorageTarget? HeldTarget(Property property, Expression? receiver)
    {
        return property.DeclaringType is { } declaring
            && StaticTarget(declaring, receiver) is var target && StaticHolders.IsHeld(property, target.Owner)
            ? target
            : null;
    }

    private static StorageTarget StaticTarget(MemberType declaring, Expression? receiver)
    {
        if(CopiedStaticOwner(declaring, receiver) is { } owner)
        {
            return new StorageTarget(owner, IsCopy: true);
        }

        var through = receiver is TypeReferenceExpression reference
            ? Unaliased(TypeNameEmitter.Closed(reference.ReferencedType)) switch
            {
                ConstructedType constructed => constructed.Definition,
                var written => written,
            }
            : FieldReceiver.Emitting;

        var holder = through is StructType copier && !ReferenceEquals(copier, declaring) && UnsafeReach.DerivesFrom(copier, declaring) ? copier : declaring;
        return new StorageTarget(holder, IsCopy: false);
    }

    private static StructType? CopiedStaticOwner(MemberType? declaring, Expression? receiver)
    {
        return CopyMatch(declaring, receiver) is { } match
            && (match.Comparisons.Count == 0 || SelectedStaticCopy(receiver))
            ? match.Owner
            : null;
    }

    private static StaticHolders.CopyMatch? CopyMatch(MemberType? declaring, Expression? receiver)
    {
        return staticCopy is { } copy && declaring is not null && receiver is TypeReferenceExpression reference
            ? StaticHolders.MatchCopy(copy.Owner, copy.Declaring, declaring, Unaliased(TypeNameEmitter.Closed(reference.ReferencedType)))
            : null;
    }

    internal static IMistType? CopiedStaticReceiver(Method? method, Expression? receiver)
    {
        return method is { Modifiers.IsStatic: true, DeclaringType: { } declaring } && CopiedStaticOwner(declaring, receiver) is { } owner
            ? new ConstructedType(owner, owner.TypeParametersList)
            : null;
    }

    private static string? CopiedNativeStorage(MemberType? declaring, Expression? receiver, string name)
    {
        return CopiedStaticOwner(declaring, receiver) is { } owner && !StaticHolders.Keeps(owner)
            ? $"{TypeNameEmitter.Emit(new ConstructedType(owner, owner.TypeParametersList))}.{name}"
            : null;
    }

    private static string? HeldReceiver(Expression target, Expression part, DiagnosticBag diagnostics)
    {
        return target is MemberAccessExpression access && ReferenceEquals(access.Receiver, part) && HeldTarget(access) is { } held
            ? Holder(held, part, diagnostics)
            : null;
    }

    private static string Holder(StorageTarget target, Expression? receiver, DiagnosticBag diagnostics)
    {
        if(receiver is not null && boundParts?.GetValueOrDefault(receiver) is { } bound)
        {
            return bound;
        }

        var owner = target.Owner;
        receiver = target.IsCopy ? null : receiver;
        var closing = receiver is TypeReferenceExpression reference
            ? WrittenClosing(owner, reference) as ConstructedType
            : SlotRoutes.ClosingFrom(EnclosingType ?? FieldReceiver.Emitting, owner);

        if(StaticHolders.IsBuilding(owner) && (closing is null || IsOwnClosing(closing, owner)))
        {
            return "this";
        }

        using var leaving = receiver is TypeReferenceExpression { ReferencedType: { } written } ? SlotReach.OfPassed(written) : null;
        var nominal = closing is null ? null : NominalClosing(owner, receiver);
        var values = closing is null || HoldsContestedSlots(owner, receiver) ? HiddenReads(owner) : SlotValues(closing, diagnostics, unnamed: "default", nominal: nominal);
        var factories = StaticHolders.Factories(owner);
        values = factories.Count == 0 ? values
            : values.Concat(closing is null ? factories.Select(ReadFactory) : ConstructorWitnesses.Arguments(factories, closing));

        return StaticHolders.Through(nominal is null ? TypeNameEmitter.EmitNamed(closing ?? new ConstructedType(owner, owner.TypeParametersList)) : TypeNameEmitter.EmitNominal(nominal), values);
    }

    /// <summary>
    /// The closing of a base as C# reaches it from the type a static is named through. Naming that type spells a view among its
    /// arguments <c>dynamic</c>, and each base clause then spells its own views nominally unless the base is opened. A struct
    /// declares a copy of the static instead, whose parameters are spelled in the struct, so there a view is <c>dynamic</c>.
    /// </summary>
    private static ConstructedType? NominalClosing(MemberType owner, Expression? receiver)
    {
        if(!SlotRoutes.Carried(owner).Any(ClosingWitnesses.IsWitnessed)
            || StaticThrough(receiver) is not { } through || ReferenceEquals(through, owner) || (receiver is null && through is StructType))
        {
            return null;
        }

        var written = receiver is null ? null : Unaliased(TypeNameEmitter.Closed(((TypeReferenceExpression)receiver).ReferencedType)) as ConstructedType;
        var open = new ConstructedType(through, through.TypeParametersList);
        var reached = written is null ? TypeNameEmitter.Closed(open) as ConstructedType : UnionSpecialization.Specializes(through) ? written : open;

        for(var type = through; !ReferenceEquals(type, owner);)
        {
            if(type is not ConcreteType { BaseType: { } clause })
            {
                return null;
            }

            var closing = TypeSubstitution.ForReceiver(reached);
            var spelled = Unaliased(UnionSpecialization.Specializes(type) ? closing.Apply(clause, interner: null) : clause);
            type = (spelled as ConstructedType)?.Definition as MemberType ?? spelled as MemberType;
            reached = spelled is ConstructedType based
                ? closing.Apply(UnionSpecialization.Opens(based) ? TypeNameEmitter.ErasingViews(based) : based, interner: null) as ConstructedType
                : null;
        }

        reached = through is StructType && reached is not null ? TypeNameEmitter.ErasingViews(reached) : reached;
        return reached is null || written is null || UnionSpecialization.Specializes(through)
            ? reached
            : TypeSubstitution.ForReceiver(TypeNameEmitter.ErasingViews(written)).Apply(reached, interner: null) as ConstructedType;
    }

    internal static IMistType WrittenClosing(MemberType owner, TypeReferenceExpression reference)
    {
        var written = Unaliased(TypeNameEmitter.Closed(reference.ReferencedType));

        return written is ConstructedType { Enclosing: not null } nested && ReferenceEquals(nested.Definition, owner)
            ? nested
            : UnsafeReach.ClosedOwner(owner, written);
    }

    private static bool IsOwnClosing(ConstructedType closing, MemberType owner)
    {
        return SlotRoutes.Carried(owner).All(slot => ReferenceEquals(SlotRoutes.Argument(closing, slot), slot));
    }

    private static bool ConsumedByHolder(MemberAccessExpression access, SlotCapture capture)
    {
        return access.Receiver is TypeReferenceExpression reference
            && HeldTarget(access) is { IsCopy: false, Owner: var owner }
            && WrittenClosing(owner, reference) is var closed
            && (ConsumedByClosing(closed, capture) || ConsumedByWitness(closed, capture));
    }

    private readonly record struct StorageTarget(MemberType Owner, bool IsCopy);

    private sealed class StaticCopy(StructType owner, StructType declaring, StaticCopy? outer) : IDisposable
    {
        public StructType Owner { get; } = owner;

        public StructType Declaring { get; } = declaring;

        public void Dispose()
        {
            staticCopy = outer;
        }
    }
}