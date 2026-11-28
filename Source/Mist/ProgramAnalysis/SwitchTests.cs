using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis;

/// <summary>
/// A guard runs before the arms after it test the same value (ownership-v3 Requirements 10.3 and 10.6), so a guard that hands
/// off what it was given, or the value under test, would leave a later arm testing a value that has ended. Only a bare
/// <c>_</c> tests nothing.
/// </summary>
internal static class SwitchTests
{
    public static bool TestedAfter(SwitchExpression choice, SwitchArm arm)
    {
        var index = -1;
        for(var i = 0; i < choice.Arms.Count; i++)
        {
            if(ReferenceEquals(choice.Arms[i], arm))
            {
                index = i;
            }
        }

        return index >= 0 && choice.Arms.Skip(index + 1).Any(later => later.Pattern is not CatchAllPattern { Binding: null });
    }

    public static (SwitchExpression Choice, SwitchArm Arm)? GuardOf(object at, IReadOnlyDictionary<object, object> parents)
    {
        var current = at;
        while(parents.TryGetValue(current, out var parent))
        {
            switch(parent)
            {
                case SwitchArm arm when ReferenceEquals(arm.Guard, current):
                    return parents.TryGetValue(arm, out var choice) && choice is SwitchExpression switched ? (switched, arm) : null;
                case SwitchArm or LambdaExpression or AsyncBlockExpression or Statement:
                    return null;
            }

            current = parent;
        }

        return null;
    }

    public static bool Ends(SwitchExpression choice, SwitchArm arm, bool handsOff, bool tested)
    {
        return handsOff && tested && TestedAfter(choice, arm);
    }
}