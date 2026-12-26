using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal sealed partial class UnionSpecialization
{
    /// <summary>
    /// The plan for the program, with a copy of each abstract that C# accepts without one but that a class closed with
    /// <c>unknown</c> then answers wrongly: C# converts the result of a forwarder to the nominal closing, which a view of
    /// another closing is not, and runs a slot's default where the class's own member is spelled <c>dynamic</c>. The one
    /// interface serves every program that hands it only nominal objects, so a copy is kept only where
    /// <see cref="CopiedBodies"/> finds that every body means the same with it. A default that never ran in Mist has no
    /// meaning to keep, so what reads such a slot is not asked.
    /// </summary>
    private static (UnionSpecialization Plan, Withheld Reported) Converted(ProgramModelClass model, DiagnosticBag diagnostics, UnionSpecialization? enclosing, SharedBases shared)
    {
        using var timer = EmissionProfile.Time("UnionSpecialization.Converted");
        EmissionProfile.Current?.Program("UnionSpecialization.Converted", model.TypeInterner);

        var requests = new Requests();
        var (plan, reported) = Settled(model, diagnostics, requests, enclosing, shared);
        var refused = new HashSet<MemberType>();
        var together = true;

        while(!plan.unbounded && plan.Respelled(model, converting: true).Where(each => !refused.Contains(each)).ToList() is { Count: > 0 } asking)
        {
            var asked = together ? asking : asking.GetRange(0, 1);
            var widening = requests.With(asked);
            var superseded = plan.Superseded(model);
            var (widened, widenedReported) = Settled(model, diagnostics, widening, enclosing, shared, "Union trial: converted result types");
            if(widened.AnswersFor(plan, model, superseded) && widenedReported.Occurrences.Length <= reported.Occurrences.Length)
            {
                (plan, reported, requests) = (widened, widenedReported, widening);
                continue;
            }

            active = plan;
            refused.UnionWith(asked.Count == 1 ? asked : []);
            together = false;
        }

        if(!plan.unbounded && requests.HasOptional)
        {
            var superseded = plan.Superseded(model);
            var (widened, widenedReported) = Settled(model, diagnostics, requests.WithOptional(), enclosing, shared, "Union trial: converted optional results");
            if(widened.AnswersFor(plan, model, superseded, callsBounds: true) && widenedReported.Occurrences.Length <= reported.Occurrences.Length)
            {
                return (widened, widenedReported);
            }

            active = plan;
        }

        return (plan, reported);
    }

    private static (UnionSpecialization Plan, Withheld Reported) Settled(
        ProgramModelClass model, DiagnosticBag diagnostics, Requests requests, UnionSpecialization? enclosing, SharedBases shared, string? trial = null)
    {
        using var timer = EmissionProfile.Time("UnionSpecialization.Settled");
        using var trialTimer = trial is null ? default : EmissionProfile.Time(trial);
        if(EmissionProfile.Current is { } profile)
        {
            var input = requests.ProfileInput(profile);
            profile.Program("UnionSpecialization.Settled", model.TypeInterner, input);
            if(trial is not null)
            {
                profile.Program(trial, model.TypeInterner, input);
            }
        }

        Withheld reported;
        UnionSpecialization plan;
        do
        {
            active = enclosing;
            (plan, reported) = Plan(model, diagnostics, requests.Types, requests.Methods);
            active = plan;
            plan.shared = shared;
            plan.FindApart(model);
            plan.dependencies = plan.Place(model);
            if(shared.Insert(model, plan.dependencies.Divided))
            {
                plan.dependencies = null;
                plan.dependencies = plan.Place(model);
            }
        }
        while(plan.unbounded ? requests.Withdraw() : plan.AddRefused(model, requests) | plan.AddRespelled(model, requests.Types));

        return (plan, reported);
    }

    private HashSet<Method> Superseded(ProgramModelClass model)
    {
        var conformers = model.TypesByFQN.Values.OfType<ConcreteType>()
            .Where(type => type is { OwesDeclarations: false, Assembly.Kind: not MistAssemblyKind.Ambient } && !types.ContainsKey(type)).ToList();
        var kept = conformers.SelectMany(RespelledAnswers.KeptDefaults).ToHashSet();
        foreach(var instance in types.Values.SelectMany(instances => instances))
        {
            using var copy = TypeEmitter.Specializing(instance);
            kept.UnionWith(RespelledAnswers.KeptDefaults(instance));
        }

        return [.. model.TypesByFQN.Values.OfType<AbstractType>().Where(type => !type.OwesDeclarations)
            .SelectMany(type => type.MethodsList).Where(slot => slot.Body is not null && !kept.Contains(slot))];
    }

    private bool AnswersFor(UnionSpecialization generic, ProgramModelClass model, IReadOnlySet<Method> superseded, bool callsBounds = false)
    {
        return !unbounded
            && !types.Where(entry => !generic.types.ContainsKey(entry.Key)).Any(entry => IsExtended(entry.Key, model) || entry.Value.Exists(closing => CoincidesInCopy(entry.Key, closing, model)))
            && new CopiedBodies(model, this, generic, superseded: superseded, callsBounds: callsBounds).KeepMeaning();
    }
}