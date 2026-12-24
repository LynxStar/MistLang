using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static bool RetainsCoveredFallback(SwitchExpression choice)
    {
        var earlier = new List<Pattern>();
        foreach(var arm in choice.Arms)
        {
            if(arm.Pattern is CatchAllPattern && (MatchedValues.Covered(earlier, arm.Pattern, choice.Scrutinee.Type)
                || (TypeNameEmitter.IsValueKind(choice.Scrutinee.Type) && earlier.Any(pattern => ExhaustivenessAnalyzer.CoversAll(pattern, choice.Scrutinee.Type)))))
            {
                return true;
            }

            if(arm.Guard is null)
            {
                earlier.Add(arm.Pattern);
            }
        }

        return false;
    }

    // C# rejects a fallback after finite coverage; a runtime true guard preserves Mist's future-proof fallback.
    private static (Action<string>? Guard, bool Force) FallbackGuard(
        SwitchArm arm, SwitchExpression choice, Action<string>? guard, bool force, CSharpWriter writer)
    {
        if(arm.Guard is not null || arm.Pattern is CatchAllPattern || !RetainsCoveredFallback(choice))
        {
            return (guard, force);
        }

        return (lead =>
        {
            var native = lead == " when ";
            if(native)
            {
                writer.Append($"{lead}new bool?(true).GetValueOrDefault()");
            }

            if(force)
            {
                guard?.Invoke(native ? " && " : lead);
            }
        }, true);
    }
}