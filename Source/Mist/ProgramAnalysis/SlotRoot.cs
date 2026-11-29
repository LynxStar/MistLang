using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramAnalysis;

internal enum SlotStart
{
    Local,
    This,
    StaticField,
    Element,
    Computed,
    RefCall,
}

internal sealed record SlotStep(Field Field, IMistType? Holder);

/// <summary>
/// Where a location lent as <c>borrowed ref</c> starts and which fields it passes through, read through <see cref="RefAliases"/>:
/// a <c>ref</c> local is the location it aliases, and a <c>ref</c>-returning call each location its returns name. A location
/// another rule refuses (not a location, readonly storage, a candidate inference failed, a parameter whose tier the declaration
/// rules refuse, a field of <c>this</c> where the member's declared tier is the one at fault) is <see cref="Silent"/>, so it
/// draws one complaint.
/// </summary>
internal sealed record SlotRoot(
    SlotStart Start, string Location, RootTier? Tier, bool Copyable, IReadOnlyList<SlotStep> Steps, bool Silent = false)
{
    public IReadOnlyList<SlotRoot> Aliases { get; init; } = [];

    public bool IsRoot => Steps.Count == 0;

    public static SlotRoot Of(Expression location, LocalOwnership locals, ThisTiers tiers, object? member, object? root)
    {
        var place = OwnershipAnalyzer.Unwrapped(SlotBorrowArguments.Location(location));
        var reading = new Reading(OwnershipFlow.Spelled(place) ?? "the argument", locals, tiers, member, root);

        if(StorageLocations.NotALocation(place) is not null || ReadonlyStorage.Of(place, member, leaseRoots: true) is not null
            || (place is InvocationExpression { Signature: { } refused } && DeclarationTiers.RefusesRefReturn(refused)))
        {
            return new SlotRoot(SlotStart.Computed, reading.Spelled, null, Copyable: false, [], Silent: true);
        }

        return place is InvocationExpression { Signature.Modifiers.IsRef: true }
            ? reading.Aliased([.. RefAliases.Of(place, root)], [])
            : reading.Decompose(place, []);
    }

    private sealed record Reading(string Spelled, LocalOwnership Locals, ThisTiers Tiers, object? Member, object? Root)
    {
        public SlotRoot Aliased(IReadOnlyList<RefAliases.Aliased> places, List<SlotStep> after)
        {
            return new SlotRoot(SlotStart.RefCall, Spelled, null, Copyable: false, after)
            {
                Aliases = [.. places.Select(place => From(place, [.. after]))],
            };
        }

        public SlotRoot Decompose(Expression expression, List<SlotStep> steps)
        {
            var current = OwnershipAnalyzer.Unwrapped(expression);

            while(true)
            {
                switch(current)
                {
                    case MemberAccessExpression { Member: FieldResult { Field: var field }, Receiver: var receiver }:
                        if(field.Modifiers.IsStatic)
                        {
                            return new SlotRoot(SlotStart.StaticField, Spelled, null, Copyable: false, steps);
                        }

                        steps.Insert(0, new SlotStep(field, receiver.Type));
                        current = OwnershipAnalyzer.Unwrapped(receiver);
                        continue;

                    case FieldReferenceExpression { Field: var field }:
                        if(field.Modifiers.IsStatic)
                        {
                            return new SlotRoot(SlotStart.StaticField, Spelled, null, Copyable: false, steps);
                        }

                        steps.Insert(0, new SlotStep(field, field.DeclaringType));
                        return This(steps);

                    case ThisExpression:
                        return This(steps);

                    case LocalReferenceExpression { Local: { IsRef: true, Parameter: null } } alias:
                        var aliased = RefAliases.Of(alias, Root).ToList();
                        if(aliased is [{ Root: var referent } only] && !ReferenceEquals(referent, alias))
                        {
                            return From(only, steps);
                        }

                        return aliased.Exists(place => ReferenceEquals(place.Root, alias)) ? Local(alias.Local, steps) : Aliased(aliased, steps);

                    case LocalReferenceExpression { Local: var local }:
                        return Local(local, steps);

                    case IndexExpression or ElementReadExpression:
                        return new SlotRoot(SlotStart.Element, Spelled, null, Copyable: false, steps);

                    default:
                        return new SlotRoot(SlotStart.Computed, Spelled, null, Copyable: false, steps);
                }
            }
        }

        private SlotRoot From(RefAliases.Aliased place, List<SlotStep> after)
        {
            var steps = place.Path.Select(field => new SlotStep(field, null)).Concat(after).ToList();
            return place.Root is { } root ? Decompose(root, steps) : This(steps);
        }

        private SlotRoot Local(LocalVariable local, List<SlotStep> steps)
        {
            return Locals.Failed(local) || DeclarationTiers.RefusesParameter(local, OwnedSlots.Clones) || (local.IsContextBound && steps.Count == 0)
                ? new SlotRoot(SlotStart.Local, Spelled, null, Copyable: false, steps, Silent: true)
                : new SlotRoot(SlotStart.Local, Spelled, RootTiers.Of(local, Locals, Tiers), Untiered(local), Held(steps, local.Type));
        }

        private SlotRoot This(List<SlotStep> steps)
        {
            var silent = steps.Count > 0 && Member is Method { DeclaredThisTier: < ThisTier.Borrowed };
            var tier = ThisTiers.Source(Member, Root, Tiers) switch
            {
                ThisTier.Owned => RootTier.Owned,
                ThisTier.Borrowed => RootTier.Borrowed,
                ThisTier.Frozen => RootTier.Frozen,
                ThisTier.ReadonlyRef => RootTier.ReadonlyRef,
                _ => (RootTier?)null,
            };

            return new SlotRoot(SlotStart.This, Spelled, tier, Copyable: false, Held(steps, steps.FirstOrDefault()?.Holder), silent);
        }

        private static List<SlotStep> Held(List<SlotStep> steps, IMistType? root)
        {
            var holder = root;
            var held = new List<SlotStep>(steps.Count);

            foreach(var step in steps)
            {
                held.Add(step.Holder is null ? step with { Holder = holder ?? step.Field.DeclaringType } : step);
                holder = step.Field.Type;
            }

            return held;
        }

        private static bool Untiered(LocalVariable local)
        {
            return !local.IsRef && WrittenTiers.Of(local) == WrittenTier.None && OwnedTypes.IsCopyable(local.Type, OwnedSlots.Clones);
        }
    }
}