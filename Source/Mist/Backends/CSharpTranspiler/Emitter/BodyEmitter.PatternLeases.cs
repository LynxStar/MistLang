using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static IEnumerable<LocalVariable> WholeBindings(Pattern pattern)
    {
        if(pattern.Binding is { } binding)
        {
            yield return binding;
        }

        IEnumerable<Pattern> parts = pattern switch
        {
            NegatedPattern negated => [negated.Operand],
            ConjunctionPattern conjunction => conjunction.Operands,
            DisjunctionPattern disjunction => disjunction.Operands,
            _ => [],
        };
        foreach(var part in parts.SelectMany(WholeBindings))
        {
            yield return part;
        }
    }

    private static void BindPatternLocations(Pattern pattern, Expression source, object test, DiagnosticBag diagnostics, bool held = false)
    {
        foreach(var binding in LocationBindings(pattern, source, test, held))
        {
            if(held && LifetimeLowering.LentAt(source) is { } holder)
            {
                LocalNames.BindPatternLocation(binding, holder.Temp);
            }
            else if(RepeatableLocation(source))
            {
                LocalNames.BindPatternLocation(binding, RenderDirectLocation(source, diagnostics));
            }
        }
    }

    private static IEnumerable<LocalVariable> LocationBindings(Pattern pattern, Expression source, object test, bool held)
    {
        var plan = LifetimeLowering.Active;
        return WholeBindings(pattern).Where(binding => !ReferenceEquals(plan.Taken(test)?.Site.Binding, binding)
            && StructLeases.PatternUsesLocation(binding, plan.Tiers, held) && SameLocationType(source.Type, binding.Type));
    }

    private static string EmitSwitchStorage(SwitchExpression choice, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var held = LifetimeLowering.Active.HoldsScrutinee(choice);
        var borrows = choice.Arms.Any(arm => LocationBindings(arm.Pattern, choice.Scrutinee, arm, held).Any());
        var stored = LifetimeLowering.LentAt(choice.Scrutinee)?.Temp;
        if(borrows && stored is null && RepeatableLocation(choice.Scrutinee))
        {
            return RenderDirectLocation(choice.Scrutinee, diagnostics);
        }

        var reuse = borrows && stored is not null;
        var subject = reuse ? stored! : TemporaryName();
        writer.Write(reuse ? "_ = " : $"var {subject} = ");
        EmitScrutinee(choice.Scrutinee, 0, writer, diagnostics);
        writer.Append(";");
        writer.AppendLine();
        return subject;
    }

    private static bool RetestsLocation(SwitchExpression choice)
    {
        var laterTest = false;
        foreach(var arm in choice.Arms.Reverse())
        {
            if(laterTest && arm.Guard is not null && LocationBindings(arm.Pattern, choice.Scrutinee, arm, held: false).Any())
            {
                return RepeatableLocation(choice.Scrutinee);
            }

            laterTest |= arm.Pattern is not CatchAllPattern { Binding: null };
        }

        return false;
    }

    internal static bool EmitSwitchSubject(SwitchExpression choice, int precedence, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var live = RetestsLocation(choice);
        if(live)
        {
            writer.Append("true");
        }
        else
        {
            EmitScrutinee(choice.Scrutinee, precedence, writer, diagnostics);
        }

        return live;
    }

    internal static void EmitArmTest(SwitchArm arm, SwitchExpression choice, CSharpWriter writer, DiagnosticBag diagnostics,
        bool live = false, string guardLead = " when ", bool includeGuard = true)
    {
        if(live)
        {
            writer.Append("var _ when ");
            EmitScrutinee(choice.Scrutinee, RelationalPrecedence, writer, diagnostics);
            writer.Append(" is ");
            guardLead = " && ";
        }

        BindPatternLocations(arm.Pattern, choice.Scrutinee, arm, diagnostics, LifetimeLowering.Active.HoldsScrutinee(choice));
        EmitArmHead(arm, NarrowedUnion(choice), writer, diagnostics, guardLead, includeGuard);
    }

    private static bool RepeatableLocation(Expression source, bool writable = true)
    {
        return source switch
        {
            LocalReferenceExpression { IsNarrowed: false } or ThisExpression or BackingFieldReferenceExpression or TypeReferenceExpression => true,
            FieldReferenceExpression field => !writable || WritableField(field.Field),
            MemberAccessExpression { IsConditional: false, Member: FieldResult field, Receiver: var receiver } =>
                (!writable || WritableField(field.Field)) && RepeatableLocation(receiver, writable && !TypeNameEmitter.IsReferenceKind(receiver.Type)),
            _ => false,
        };
    }

    private static bool WritableField(Field field)
    {
        return !field.Modifiers.IsReadonly && field.DeclaringType?.Modifiers.IsReadonly != true;
    }

    private static void EmitMatchedBlock(Expression condition, Block body, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(condition is not IsPatternExpression { Pattern.Binding: { } binding }
            || LocalNames.PatternLocation(binding) is not { } location
            || awaitsCleanup || blockingAwaits || ContainsAwait(body) || BodyWalker.DescendantsAndSelf(body).Any(node => node is LambdaExpression or LocalFunctionStatement
                or AsyncExpression { IsLift: true } or AsyncBlockExpression))
        {
            EmitBlock(body, writer, diagnostics);
            return;
        }

        var name = LocalNames.Identifier(binding);
        writer.WriteLine($"ref {TypeNameEmitter.EmitInferable(binding.Type)} {name} = ref {location};");
        LocalNames.BindPatternLocation(binding, name);
        try
        {
            EmitBlock(body, writer, diagnostics);
        }
        finally
        {
            LocalNames.BindPatternLocation(binding, location);
        }
    }
}