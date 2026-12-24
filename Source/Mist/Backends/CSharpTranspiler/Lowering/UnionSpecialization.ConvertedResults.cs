using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal sealed partial class UnionSpecialization
{
    /// <summary>
    /// The plan for the program, with a copy of each abstract that C# accepts without one but that a class closed with
    /// <c>unknown</c> then answers wrongly: C# converts the result of a forwarder to the nominal closing, which a view of
    /// another closing is not. The one interface serves every program that hands it only nominal objects, so a copy is kept
    /// only where <see cref="CopiedBodies"/> finds that every body means the same with it.
    /// </summary>
    private static (UnionSpecialization Plan, Withheld Reported) Converted(ProgramModelClass model, DiagnosticBag diagnostics, UnionSpecialization? enclosing)
    {
        var respelled = new HashSet<MemberType>();
        var (plan, reported) = Settled(model, diagnostics, respelled, enclosing);
        var refused = new HashSet<MemberType>();
        var together = true;

        while(!plan.unbounded && plan.Respelled(model, converting: true).Where(each => !refused.Contains(each)).ToList() is { Count: > 0 } asking)
        {
            var asked = together ? asking : asking.GetRange(0, 1);
            var widening = respelled.Concat(asked).ToHashSet();
            var (widened, widenedReported) = Settled(model, diagnostics, widening, enclosing);
            if(widened.AnswersFor(plan, model) && widenedReported.Occurrences.Length <= reported.Occurrences.Length)
            {
                (plan, reported, respelled) = (widened, widenedReported, widening);
                continue;
            }

            active = plan;
            refused.UnionWith(asked.Count == 1 ? asked : []);
            together = false;
        }

        return (plan, reported);
    }

    private static (UnionSpecialization Plan, Withheld Reported) Settled(
        ProgramModelClass model, DiagnosticBag diagnostics, HashSet<MemberType> respelled, UnionSpecialization? enclosing)
    {
        Withheld reported;
        UnionSpecialization plan;
        do
        {
            active = enclosing;
            (plan, reported) = Plan(model, diagnostics, respelled);
            active = plan;
            plan.FindApart(model);
            plan.dependencies = plan.Place(model);
        }
        while(!plan.unbounded && plan.AddRespelled(model, respelled));

        return (plan, reported);
    }

    private bool AnswersFor(UnionSpecialization generic, ProgramModelClass model)
    {
        return !unbounded
            && !types.Where(entry => !generic.types.ContainsKey(entry.Key)).Any(entry => IsExtended(entry.Key, model) || entry.Value.Exists(closing => CoincidesInCopy(entry.Key, closing, model)))
            && new CopiedBodies(model, this, generic, readsAbstracts: true).KeepMeaning();
    }
}