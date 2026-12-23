using System.Globalization;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static string? ResumeSelection(Expression source, CSharpWriter writer, DiagnosticBag diagnostics, IReadOnlyList<Expression>? later = null)
    {
        if(!HasLenderSelection(source) || !LendingConvention.LocatedStruct(source.Type)
            || !LendingConvention.AllowsPrivateCopy(source.Type) || ContainsAwait(source) || OwnsPatterns(source))
        {
            return null;
        }

        var type = TypeNameEmitter.Closed(source.Type);
        if(later?.Any(ContainsAwait) == true && TypeNameEmitter.IsValueKind(type)
            && PlanResumablePayload(source, type, later) is { } lender)
        {
            var holder = TemporaryName();
            writer.Write($"var {holder} = ");
            EmitOptionalLocation(lender, type, writer, diagnostics, resumable: true);
            writer.Append(";");
            writer.AppendLine();
            return $"{holder}.Member";
        }

        if(NeedsStatements(source, discarded: false))
        {
            return null;
        }

        if(source is SwitchExpression choice && Operands.Selected(choice).All(ReplayableLocal)
            && SelectedPatternStorage(choice, diagnostics, needsCell: false) is { } selected)
        {
            writer.WriteLine($"_ = {selected.Selection};");
            return selected.Location;
        }

        if(source is CoalesceExpression coalesce && later is not null
            && StructLeases.ResumableLender(LocationOperand(coalesce.Left), LocalTiers.Current) is { } optional
            && !UnitHoisting.MayExposeLocation(optional, later) && ReplayableLocal(coalesce.Right)
            && OptionalUnion.InnerType(Requirement.Unrefined(coalesce.Left.Type)) is { } payload
            && TypeNameEmitter.IsValueKind(payload) && SameLocationType(payload, coalesce.Type)
            && SameLocationType(coalesce.Right.Type, coalesce.Type))
        {
            var left = RenderDirectLocation(LocationOperand(coalesce.Left), diagnostics);
            var right = RenderDirectLocation(LocationOperand(coalesce.Right), diagnostics);
            var present = TemporaryName();
            LifetimeLowering.RequireRuntime();
            writer.WriteLine($"bool {present} = {left}.HasValue;");
            return $"({present} ? ref {TypeNames.Of("MistOwnership")}.PresentPayload(ref {left})[0] : ref {right})";
        }

        return null;
    }

    private static bool ReplayableLocal(Expression source)
    {
        return StructLeases.ResumableLender(LocationOperand(source), LocalTiers.Current) is not null;
    }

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
        EmitSelectedArms(choice, selector, diagnostics, leaf =>
        {
            if(needsCell)
            {
                selector.Append(LocalNames.Identifier(((LocalReferenceExpression)leaf).Local));
            }
            else
            {
                selector.Append(locations.Count.ToString(CultureInfo.InvariantCulture));
                locations.Add(RenderDirectLocation(leaf, diagnostics));
            }
        });
        return needsCell
            ? new PatternStorage($"{tag}.Value", $"({selector}) is var {tag}", Stable: true)
            : new PatternStorage(SelectedLocation(tag, locations), $"({selector}) is var {tag}");
    }

    private static void EmitSelectedArms(SwitchExpression choice, CSharpWriter writer, DiagnosticBag diagnostics, Action<Expression> emitLeaf,
        Func<Expression, Expression>? operand = null)
    {
        EmitLocationSelection(choice, writer, diagnostics, byRef: false, arm =>
        {
            var result = (operand ?? LocationOperand)(arm.Result);
            if(result is SwitchExpression nested)
            {
                EmitSelectedArms(nested, writer, diagnostics, emitLeaf, operand);
            }
            else
            {
                emitLeaf(result);
            }
        });
    }

    private static string SelectedLocation(string tag, IReadOnlyList<string> locations, bool byRef = true)
    {
        var direction = byRef ? "ref " : "";
        var location = locations[^1];
        for(var i = locations.Count - 2; i >= 0; i--)
        {
            location = $"({tag} == {i} ? {direction}{locations[i]} : {direction}{location})";
        }

        return location;
    }

    private static bool HasOwnerCell(Expression source)
    {
        return LocationOperand(source) is LocalReferenceExpression local && LocalNames.HasCell(local.Local);
    }

    private static bool Selectable(SwitchExpression choice, Func<Expression, bool>? acceptsLeaf = null, Func<Expression, Expression>? operand = null)
    {
        var arms = PackTuplePatterns.Reached(choice.Arms).ToArray();
        return arms.Length > 0 && UnitHoisting.Substitution(choice) is null && arms.All(isSelectable);

        bool isSelectable(SwitchArm arm)
        {
            var result = (operand ?? LocationOperand)(arm.Result);
            return (operand is not null || SameLocationType(Operands.Unwrapped(result).Type, choice.Type))
                && BindingsOutliveSelection(choice, arm)
                && (result is SwitchExpression nested ? Selectable(nested, acceptsLeaf, operand)
                    : acceptsLeaf?.Invoke(result) ?? (ForwardedBorrow(result) is null && RepeatableLocation(result)));
        }
    }

    private static bool BindingsOutliveSelection(SwitchExpression choice, SwitchArm arm, bool located = false)
    {
        var bound = BodyWalker.DescendantsAndSelf(arm.Pattern).OfType<Pattern>().Select(pattern => pattern.Binding).OfType<LocalVariable>().ToHashSet();
        if(bound.Count == 0)
        {
            return true;
        }

        if(located || RepeatableLocation(choice.Scrutinee))
        {
            bound.ExceptWith(LocationBindings(arm.Pattern, choice.Scrutinee, arm, held: false).Select(binding => binding.Local));
        }

        return !BodyWalker.DescendantsAndSelf(arm.Result).OfType<LocalReferenceExpression>().Any(reference => bound.Contains(reference.Local));
    }
}