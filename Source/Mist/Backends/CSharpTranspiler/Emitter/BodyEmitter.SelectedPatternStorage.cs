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
    private static PatternStorage? SelectedPatternStorage(SwitchExpression choice, DiagnosticBag diagnostics, bool needsCell)
    {
        if(!Selectable(choice) || (needsCell && !Operands.Selected(choice).All(HasOwnerCell)))
        {
            return null;
        }

        // A ref conditional cannot remain on the C# evaluation stack while a later operand awaits. An owner cell can.
        var tag = TemporaryName();
        var selector = new CSharpWriter();
        var locations = new List<string>();
        emitSelection(choice);
        if(needsCell)
        {
            return new PatternStorage($"{tag}.Value", $"({selector}) is var {tag}");
        }

        return new PatternStorage(SelectedLocation(tag, locations), $"({selector}) is var {tag}");

        void emitSelection(SwitchExpression selection)
        {
            EmitLocationSelection(selection, selector, diagnostics, byRef: false, arm =>
            {
                var result = LocationOperand(arm.Result);
                if(result is SwitchExpression nested)
                {
                    emitSelection(nested);
                }
                else if(needsCell)
                {
                    selector.Append(LocalNames.Identifier(((LocalReferenceExpression)result).Local));
                }
                else
                {
                    selector.Append(locations.Count.ToString(CultureInfo.InvariantCulture));
                    locations.Add(RenderDirectLocation(result, diagnostics));
                }
            });
        }
    }

    private static string SelectedLocation(string tag, IReadOnlyList<string> locations)
    {
        var location = locations[^1];
        for(var i = locations.Count - 2; i >= 0; i--)
        {
            location = $"({tag} == {i} ? ref {locations[i]} : ref {location})";
        }

        return location;
    }

    private static bool HasOwnerCell(Expression source)
    {
        return LocationOperand(source) is LocalReferenceExpression local && LocalNames.HasCell(local.Local);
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
            bound.ExceptWith(LocationBindings(arm.Pattern, choice.Scrutinee, arm, held: false).Select(binding => binding.Local));
        }

        return !BodyWalker.DescendantsAndSelf(arm.Result).OfType<LocalReferenceExpression>().Any(reference => bound.Contains(reference.Local));
    }
}