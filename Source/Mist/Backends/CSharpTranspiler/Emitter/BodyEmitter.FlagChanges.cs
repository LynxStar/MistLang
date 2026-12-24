using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    [ThreadStatic]
    private static Expression? discardedChange;

    internal static bool IsFlagChange(Expression expression)
    {
        return expression is CompoundAssignmentExpression { Value: FlagChangeExpression };
    }

    /// <summary>
    /// The target is read after the flags and the value, just before the store, because either may change it or run a
    /// getter's effects first. C#'s own compound operators read their target before their right side, so they are written
    /// only where the right side runs nothing. Where an accessor suspends, a struct receiver is reached again through its
    /// bound parts, since C# holds no reference across an await.
    /// </summary>
    private static string FlagChange(CompoundAssignmentExpression compound, FlagChangeExpression change, DiagnosticBag diagnostics)
    {
        if(NativeFlagChange(compound, change, diagnostics) is { } native)
        {
            return ReferenceEquals(discardedChange, compound) ? native : $"({native}, {Render(change.On, diagnostics)}).Item2";
        }

        if(StorageLocations.NotALocation(compound.Target) is not null)
        {
            return FlagChangeThroughAccessors(compound, change, diagnostics);
        }

        return MayWriteConstructedContents(compound.Target)
            && ConstructedLocation(compound.Target, RenderLocation(compound.Target, diagnostics), diagnostics) is { } location
            && ConstructedCompound(compound, location, diagnostics) is { } constructed
                ? constructed
                : ChangedLocation(change, Target(compound, diagnostics), diagnostics);
    }

    private static string ChangedLocation(FlagChangeExpression change, string location, DiagnosticBag diagnostics)
    {
        return FlagChanges.Change(location, Render(change.Flags, diagnostics), Render(change.On, diagnostics), SetHolder(change));
    }

    private static string? SetHolder(FlagChangeExpression change)
    {
        return change.FlagsType is { DeclarationNode: not null } declared ? TypeNameEmitter.Emit(declared) : null;
    }

    private static string FlagChangeThroughAccessors(CompoundAssignmentExpression compound, FlagChangeExpression change, DiagnosticBag diagnostics)
    {
        var target = compound.Target;
        var receivers = BoundParts(target);
        if(AsyncAccessors.UsesStorage(target))
        {
            var receiver = ReceiverOf(target);
            receivers = receivers.SelectMany(part => ReferenceEquals(part, receiver) && CarriesReceiver(part) && LocationParts(part) is { } parts ? parts : [part]);
        }

        var values = new[] { change.Flags, change.On }.Where(value => !IsConstant(value));
        var parts = receivers.Concat(values).Where(part => UnitHoisting.Substitution(part) is null).ToList();

        return WithBoundParts(target, parts, diagnostics, () =>
        {
            var on = Render(change.On, diagnostics);
            if(UnsafeReach.Compound(compound, RenderReached(compound.Target, diagnostics),
                old => FlagChanges.With(old, Render(change.Flags, diagnostics), on, SetHolder(change)), () => ReplayTarget(compound.Target, diagnostics)) is { } reached)
            {
                return $"({reached}, {on}).Item2";
            }

            var updated = new LocalReferenceExpression(change.Node, new LocalVariable("updated", change.FlagsType));
            boundParts = new Dictionary<Expression, string>(boundParts ?? [], ReferenceEqualityComparer.Instance)
            {
                [updated] = FlagChanges.With(Render(target, diagnostics), Render(change.Flags, diagnostics), on, SetHolder(change)),
            };

            return $"({Render(new AssignmentExpression(target.Node, target, updated, target.Type), diagnostics)}, {on}).Item2";
        });
    }

    private static List<Expression>? LocationParts(Expression location)
    {
        return location switch
        {
            LocalReferenceExpression or FieldReferenceExpression or ThisExpression
                or MemberAccessExpression { Member: FieldResult, Receiver: TypeReferenceExpression } => [],
            MemberAccessExpression { Member: FieldResult, Receiver: var holder } => TypeNameEmitter.IsValueKind(holder.Type) ? LocationParts(holder) : [holder],
            IndexExpression { Indexer: null } element => [element.Receiver, element.Index],
            _ => null,
        };
    }

    private static string? NativeFlagChange(CompoundAssignmentExpression compound, FlagChangeExpression change, DiagnosticBag diagnostics)
    {
        if(!WritesNatively(compound))
        {
            return null;
        }

        var target = Target(compound, diagnostics);
        return change.On is LiteralExpression { Value: true }
            ? $"{target} |= {RenderAt(change.Flags, AssignmentPrecedence, diagnostics)}"
            : $"{target} &= ~{RenderAt(change.Flags, PrefixPrecedence, diagnostics)}";
    }

    private static bool WritesNatively(Expression expression)
    {
        if(expression is not CompoundAssignmentExpression { Target: var target, Value: FlagChangeExpression { On: LiteralExpression, Flags: var flags } })
        {
            return false;
        }

        if(StorageLocations.NotALocation(target) is null)
        {
            return IsConstantOrLocal(flags) && !MayWriteConstructedContents(target);
        }

        var member = AsyncAccessors.Member(target);
        return IsSettled(flags) && !AsyncAccessors.UsesStorage(target) && !UnsafeReach.MayReach(target)
            && !ConstructionLowering.TracksSetterCall(member)
            && !(member is Property property && ConstructionLowering.TracksPropertyStorage(property));
    }

    private static bool IsSettled(Expression flags)
    {
        return flags switch
        {
            LocalReferenceExpression { Local: var local } => !local.IsRef && local.Parameter is not { Modifier.IsRef: true }
                && !UnitHoisting.MayExposeLocation(local, []),
            FlagsLiteralExpression literal => literal.Elements.All(IsSettled),
            _ => IsConstant(flags),
        };
    }

    internal static bool IsConstant(Expression value)
    {
        return value switch
        {
            LiteralExpression or MemberAccessExpression { Member: EnumMemberResult } => true,
            FlagsLiteralExpression literal => literal.Elements.All(IsConstant),
            _ => false,
        };
    }
}