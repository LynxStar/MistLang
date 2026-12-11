using System.Globalization;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static PatternStorage? SelectedPatternStorage(SwitchExpression choice, DiagnosticBag diagnostics)
    {
        if(!Selectable(choice))
        {
            return null;
        }

        // Only the arm number survives suspension. The selector and its guards run once at the pattern test.
        var tag = TemporaryName();
        var selector = new CSharpWriter();
        var locations = new List<string>();
        EmitSelection(choice);
        var location = locations[^1];
        for(var i = locations.Count - 2; i >= 0; i--)
        {
            location = $"({tag} == {i} ? ref {locations[i]} : ref {location})";
        }

        return new PatternStorage(location, $"({selector}) is var {tag}");

        void EmitSelection(SwitchExpression selection)
        {
            EmitLocationSelection(selection, selector, diagnostics, byRef: false, arm =>
            {
                var result = LocationOperand(arm.Result);
                if(result is SwitchExpression nested)
                {
                    EmitSelection(nested);
                }
                else
                {
                    selector.Append(locations.Count.ToString(CultureInfo.InvariantCulture));
                    locations.Add(RenderDirectLocation(result, diagnostics));
                }
            });
        }
    }

    private static bool Selectable(SwitchExpression choice)
    {
        var arms = PackTuplePatterns.Reached(choice.Arms).ToArray();
        return arms.Length > 0 && UnitHoisting.Substitution(choice) is null && arms.All(arm =>
            SameLocationType(arm.Result.Type, choice.Type) && BindingsOutliveSelection(choice, arm)
            && (LocationOperand(arm.Result) is SwitchExpression nested ? Selectable(nested) : RepeatableLocation(arm.Result)));
    }

    private static bool BindingsOutliveSelection(SwitchExpression choice, SwitchArm arm)
    {
        var bound = BodyWalker.DescendantsAndSelf(arm.Pattern).OfType<Pattern>().Select(pattern => pattern.Binding).OfType<LocalVariable>().ToHashSet();
        if(bound.Count == 0)
        {
            return true;
        }

        if(RepeatableLocation(choice.Scrutinee))
        {
            bound.ExceptWith(LocationBindings(arm.Pattern, choice.Scrutinee, arm, held: false));
        }

        return !BodyWalker.DescendantsAndSelf(arm.Result).OfType<LocalReferenceExpression>().Any(reference => bound.Contains(reference.Local));
    }
}