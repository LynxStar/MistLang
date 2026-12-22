using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static void EmitSwitchGuardScopes(SwitchArm arm, Action<List<Expression>, Action> emitTest,
        Action<Action> selected, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var owners = LifetimeLowering.Active.Bound(arm);
        if(arm.Guard is not { } guard)
        {
            using var scope = EnterPatternOwners(owners, writer);
            selected(() => scope?.Complete());
            return;
        }

        var stack = owners.Where(lifetime => RefStructs.Is(lifetime.Site.Binding.Type)).Select(lifetime => lifetime.Site.Test)
            .OfType<IsPatternExpression>().ToHashSet<object>(ReferenceEqualityComparer.Instance);
        var groups = GuardChain.Split(guard, startsScope: stack.Count == 0 ? null : startsScope);
        var remaining = owners.ToList();
        emitGroup(0, () => { });

        bool startsScope(Expression link)
        {
            return BodyWalker.DescendantsAndSelf(link).Any(stack.Contains);
        }

        void emitGroup(int index, Action completeOuter)
        {
            if(index == groups.Count)
            {
                using var resultScope = EnterPatternOwners(remaining, writer);
                selected(() =>
                {
                    resultScope?.Complete();
                    completeOuter();
                });
                return;
            }

            var group = groups[index];
            var sites = group.SelectMany(BodyWalker.DescendantsAndSelf).ToHashSet(ReferenceEqualityComparer.Instance);
            var starting = remaining.FindAll(lifetime => sites.Contains(lifetime.Site.Test));
            _ = remaining.RemoveAll(starting.Contains);
            using var prepared = new UnitHoisting.Hoisting([], []);
            if(starting.Any(lifetime => stack.Contains(lifetime.Site.Test)) &&
                GuardPrefixBeforeBinding(group[0], stack) is { } prefix)
            {
                EmitGuardPrefix(prefix, prepared, writer, diagnostics);
            }

            using var scope = EnterPatternOwners(starting, writer);
            emitTest(group, () => emitGroup(index + 1, () =>
            {
                scope?.Complete();
                completeOuter();
            }));
        }
    }

    private static GuardPrefix? GuardPrefixBeforeBinding(Expression test, HashSet<object> bindings, bool conditional = false)
    {
        if(!conditional && test is IsPatternExpression match && bindings.Contains(match) && ContainsAwait(match.Scrutinee))
        {
            return new GuardPrefix(match.Scrutinee, null, false);
        }

        if(test is BinaryExpression { OperatorKind: BinaryOperatorKind.LogicalAnd or BinaryOperatorKind.LogicalOr } binary)
        {
            var left = BodyWalker.DescendantsAndSelf(binary.Left).ToList();
            if(left.Any(bindings.Contains))
            {
                return GuardPrefixBeforeBinding(binary.Left, bindings, conditional);
            }

            if(!left.Any(node => node is Pattern { Binding: not null }))
            {
                var next = GuardPrefixBeforeBinding(binary.Right, bindings, conditional: true);
                if(next is not null || ContainsAwait(binary.Left))
                {
                    return new GuardPrefix(binary.Left, next, binary.OperatorKind == BinaryOperatorKind.LogicalAnd);
                }
            }
        }

        return null;
    }

    private static void EmitGuardPrefix(GuardPrefix prefix, UnitHoisting.Hoisting prepared, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var tests = new List<string>();
        for(var step = prefix; step is not null; step = step.Next)
        {
            var value = TemporaryName();
            if(tests.Count == 0)
            {
                EmitSequenced(step.Value, $"var {value} = ", writer, diagnostics);
            }
            else
            {
                writer.WriteLine($"bool {value} = false;");
                writer.WriteLine($"if ({string.Join(" && ", tests)})");
                using(writer.Block())
                {
                    EmitSequenced(step.Value, $"{value} = ", writer, diagnostics);
                }
            }

            prepared.Bind(step.Value, value);
            tests.Add(step.ContinuesWhenTrue ? value : $"!{value}");
        }
    }

    private sealed record GuardPrefix(Expression Value, GuardPrefix? Next, bool ContinuesWhenTrue);
}