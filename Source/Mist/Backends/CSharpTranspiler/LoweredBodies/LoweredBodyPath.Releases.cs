using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Lowering;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.LoweredBodies;

internal static partial class LoweredBodyPath
{
    private static void CheckReleases(Method method, Block body, LoweredBlock lowered, ConcreteType? holder, LifetimePlan plan,
        List<string> reasons, List<string> revisions)
    {
        var held = new Dictionary<object, LifetimeRelease>(ReferenceEqualityComparer.Instance);
        var declarations = new List<Declare>();
        foreach(var step in Steps(lowered))
        {
            switch(step)
            {
                case OnExit scope:
                    held[scope.Origin!] = scope.Cleanup.Statements is [Branch] ? LifetimeRelease.Guarded : LifetimeRelease.AtExit;
                    break;

                case Declare { Local.Kind: LoweredLocalKind.Declared, Origin: LocalDeclarationStatement } declaration:
                    declarations.Add(declaration);
                    break;

                case Release release:
                    if(TaskResult.Awaits(release.Target.Type) || DropInsertion.AwaitsDrop(release.Target.Type))
                    {
                        reasons.Add("release: requires awaiting");
                    }
                    else if(DropInsertion.ExitAction(release.Target.Type) is null)
                    {
                        reasons.Add("backend: no release for the closed type");
                    }

                    if(release.Target is MemberPlace { Field: { } field } && ConstructionLowering.TracksInstance(field, release.Target.Type))
                    {
                        reasons.Add("backend: release depends on field construction state");
                    }

                    break;
            }
        }

        foreach(var local in declarations)
        {
            var declaration = (LocalDeclarationStatement)local.Origin!;
            var expected = DropInsertion.ReleaseOf(declaration, plan);
            if(plan.ReleaseOf(declaration) != expected)
            {
                revisions.Add($"local {declaration.Local.Name}: {plan.ReleaseOf(declaration)} to {expected}");
            }

            if(expected != plan.ReleaseOf(declaration) || held.GetValueOrDefault(declaration) != (DropInsertion.Releases(local.Local.Type) ? expected : LifetimeRelease.None))
            {
                reasons.Add($"backend: release disagreement for local {declaration.Local.Name}");
            }
        }

        var parameters = DropInsertion.ReleasedParameters(method, body, plan);
        foreach(var parameter in method.ParametersList)
        {
            var expected = parameters.Find(item => ReferenceEquals(item.Parameter, parameter)).Release;
            if(plan.ReleaseOf(parameter) != expected)
            {
                revisions.Add($"parameter {parameter.Name}: {plan.ReleaseOf(parameter)} to {expected}");
            }

            if(!DropInsertion.Releases(TypeNameEmitter.Closed(parameter.Type)))
            {
                expected = LifetimeRelease.None;
            }

            if(held.GetValueOrDefault(parameter) != expected)
            {
                reasons.Add($"backend: release disagreement for parameter {parameter.Name}");
            }
        }

        var storage = holder is null ? [] : DropInsertion.ReleasedStorage(method, holder, plan);
        foreach(var (slot, release) in storage)
        {
            if(plan.ReleaseOf(slot.Member) != release)
            {
                revisions.Add($"storage {slot.Name}: {plan.ReleaseOf(slot.Member)} to {release}");
            }
        }

        if(storage.Any(item => held.GetValueOrDefault(item.Slot.Member) != item.Release) || held.Keys.Count(key => key is Field or Property) != storage.Count)
        {
            reasons.Add("backend: release disagreement for storage");
        }
    }

    private static IEnumerable<LoweredStatement> Steps(LoweredStatement statement)
    {
        yield return statement;
        IEnumerable<LoweredStatement> children = statement switch
        {
            LoweredBlock block => block.Statements,
            OnExit held => [held.During, held.Cleanup],
            Branch { Otherwise: { } other } branch => [branch.Then, other],
            Branch branch => [branch.Then],
            Loop loop => [loop.Body],
            _ => [],
        };

        foreach(var step in children.SelectMany(Steps))
        {
            yield return step;
        }
    }
}