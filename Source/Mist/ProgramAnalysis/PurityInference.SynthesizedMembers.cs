using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

internal sealed partial class PurityInference
{
    private static Promise CopyPromise => new(true, true, false);

    private Promise Derived(ConcreteType type)
    {
        var promise = CopyPromise;
        var visited = new HashSet<ConcreteType>(ReferenceEqualityComparer.Instance);

        for(IMistType? current = type; current is not null && PurityJudge.DefinitionOf(current) is ConcreteType owner && visited.Add(owner);)
        {
            var closing = TypeSubstitution.ForReceiver(current as ConstructedType);
            promise = promise.Meet(CopiedStorage(owner, closing));
            current = owner.BaseType is { } parent ? closing.Apply(parent, interner) : null;
        }

        foreach(var subclass in Clones.SubclassesOf(type))
        {
            promise = promise.Meet(CopiedStorage(subclass, TypeSubstitution.Empty));
        }

        return promise;
    }

    private Promise CopiedStorage(ConcreteType owner, TypeSubstitution closing)
    {
        return InstanceStorage.Of(owner)
            .SelectMany(slot => CloneDerivation.Copied(closing.Apply(slot.Type, interner)))
            .Aggregate(Promise.All, (promise, held) => promise.Meet(CopyOf(held)));
    }

    private Promise CopyOf(IMistType type)
    {
        var verdict = Clones.Judge(type);
        if(verdict.Kind == CloneKind.Unchangeable)
        {
            return Promise.All;
        }

        var target = type is TypeParameter parameter ? CloneDerivation.ClonableBound(parameter) : type;
        return verdict.IsClonable && target is not null && CopyCalls.Declared(target) is { } clone
            ? Answer(clone)
            : Promise.None;
    }

    private Promise SynthesizedDrop(Method slot, ConcreteType receiver, TypeSubstitution target)
    {
        return Release(ContextBinding.TypesOf(slot, key => target.Apply(key, interner)), receiver, [], origin: null);
    }

    private Promise ReleaseWritten(IReadOnlyList<IMistType> declared, IMistType written, TypeSubstitution closing, List<ReleaseVisit> releasing)
    {
        var held = closing.Apply(written, interner);
        return Release(declared, held, releasing, ReferenceEquals(written, held) ? null : new ReleaseOrigin(written, closing));
    }

    private Promise Release(IReadOnlyList<IMistType> declared, IMistType held, List<ReleaseVisit> releasing, ReleaseOrigin? origin)
    {
        if(!DropSynthesis.Droppable(flowGraphs.Clones, held))
        {
            return Promise.All;
        }

        if(held is TypeParameter || TaskResult.Awaits(held))
        {
            return Promise.None;
        }

        if(ResultTransfers.Payloads(held) is { Count: > 0 } payloads)
        {
            var templates = origin is { } open ? ResultTransfers.Payloads(open.Type) : [];
            return ReleaseEach(declared, payloads, templates, releasing, origin);
        }

        if(UnionMembers.Union(held) is { } union)
        {
            var templates = origin is { } open ? UnionMembers.Of(open.Type) ?? [] : [];
            return ReleaseEach(declared, union.Constituents, templates, releasing, origin);
        }

        if(PurityJudge.DefinitionOf(held) is not ConcreteType owner)
        {
            return Promise.None;
        }

        held = OwnedTypes.Unwrapped(held);
        var promise = ReleaseStorage(declared, owner, held, releasing, origin?.Type);
        foreach(var subclass in Clones.SubclassesOf(owner))
        {
            if(ReceiverReachability.Closing(subclass, held, interner) is { } reachable)
            {
                promise = promise.Meet(ReleaseStorage(declared, subclass, reachable, releasing, via: null));
            }
        }

        return promise;
    }

    private Promise ReleaseEach(IReadOnlyList<IMistType> declared, IReadOnlyList<IMistType> parts, IReadOnlyList<IMistType> templates, List<ReleaseVisit> releasing, ReleaseOrigin? origin)
    {
        var promise = Promise.All;
        foreach(var part in parts)
        {
            ReleaseOrigin? source = null;
            if(origin is { Closing: var closing } && templates.FirstOrDefault(template => ReferenceEquals(closing.Apply(template, interner), part)) is { } written
                && !ReferenceEquals(written, part))
            {
                source = new ReleaseOrigin(written, closing);
            }

            promise = promise.Meet(Release(declared, part, releasing, source));
        }

        return promise;
    }

    private Promise ReleaseStorage(IReadOnlyList<IMistType> declared, ConcreteType owner, IMistType held, List<ReleaseVisit> releasing, IMistType? via)
    {
        if(releasing.Exists(visit => ContextKeys.Same(visit.Type, held)))
        {
            return Promise.All;
        }

        if(held is ConstructedType constructed && via is not null && ExpandsRelease(constructed, releasing, via))
        {
            return Promise.None;
        }

        releasing.Add(new ReleaseVisit(held, via));
        var closing = TypeSubstitution.ForReceiver(held as ConstructedType);
        try
        {
            if(owner.IsDisposableDrop)
            {
                return ReleaseCalls.Drops(flowGraphs.Clones, owner, awaitable: false).FirstOrDefault().Drop is { } dispose ? Through(dispose, closing, declared) : Promise.None;
            }

            var promise = Promise.All;
            var drop = owner.IsIntrinsic ? null : OwnedTypes.DeclaredDrop(owner);
            if(drop is not null)
            {
                promise = Through(drop, closing, declared).Meet(ReleaseWritten(declared, drop.ReturnType, closing, releasing));
            }
            else if(DropSynthesis.Synthesizes(flowGraphs.Clones, owner) || owner is StructType)
            {
                foreach(var stored in InstanceStorage.Of(owner))
                {
                    promise = promise.Meet(ReleaseWritten(declared, stored.Type, closing, releasing));
                }
            }

            if((drop is null || owner is ClassType) && owner.BaseType is { } parent)
            {
                var closed = closing.Apply(parent, interner);
                if(PurityJudge.DefinitionOf(closed) is ConcreteType baseType)
                {
                    promise = promise.Meet(ReleaseStorage(declared, baseType, closed, releasing, ReferenceEquals(parent, closed) ? null : parent));
                }
            }

            return promise;
        }
        finally
        {
            releasing.RemoveAt(releasing.Count - 1);
        }
    }

    // Union branches keep the type written for each branch so distinct fixed alternatives do not look like expansion.
    private static bool ExpandsRelease(ConstructedType held, List<ReleaseVisit> releasing, IMistType via)
    {
        var source = releasing[^1].Type;
        for(var index = 1; index < releasing.Count; index++)
        {
            var visit = releasing[index];
            if(ReferenceEquals(visit.Via, via) && visit.Type is ConstructedType previous && ReferenceEquals(previous.Definition, held.Definition)
                && ReferenceEquals(PurityJudge.DefinitionOf(releasing[index - 1].Type), PurityJudge.DefinitionOf(source))
                && ClosedContainment.RepeatsArgument(previous, held)
                && ClosedContainment.RepeatsArgument(releasing[index - 1].Type, source))
            {
                return true;
            }
        }

        return false;
    }

    private sealed record ReleaseVisit(IMistType Type, IMistType? Via);

    private sealed record ReleaseOrigin(IMistType Type, TypeSubstitution Closing);
}