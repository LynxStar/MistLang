using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    /// <summary>
    /// The expressions of a suspending statement to evaluate in a region of their own, each with the stack-only
    /// temporaries it owes an end. C# cannot keep one across the suspension, and the expression that made it
    /// owns it only until it has been evaluated, so it ends there and the statement goes on with the result.
    /// </summary>
    internal static IEnumerable<(Expression Root, List<Expression> Owed)> RegionsApart(Statement statement)
    {
        var roots = statement switch
        {
            IfStatement branch => ConditionsApart(branch),
            _ when LifetimeLowering.Active.Bound(statement).Count > 0 => [],
            WhileStatement { ConditionBinds: false } loop => [loop.Condition],
            ForStatement { Condition: { } condition } when Bindings(condition).Count == 0 => [condition],
            WithBlockStatement scope => [scope.Value],
            ForEachStatement loop => [loop.Collection],
            TupleDeconstructionStatement { Initializer: var initializer } when !DeconstructsInPlace(initializer) => [initializer],
            _ => [],
        };

        return roots.Where(root => !RefStructs.Is(root.Type) && AnonymousReach.HasDefaultWitness(root.Type))
            .Select(root => (Root: root, Owed: StackOnlyWithin(root, statement is IfStatement or WhileStatement or ForStatement))).Where(apart => apart.Owed.Count > 0);
    }

    internal static IEnumerable<Expression> StackOnlyOperands(Expression root)
    {
        return ContainsAwait(root) ? [] : LentValues.HeldWithin([root])
            .Where(operand => RefStructs.Is(operand.Type) && LifetimeLowering.Active.HoldsOperand(operand));
    }

    private static List<Expression> StackOnlyWithin(Expression root, bool isCondition)
    {
        var receivers = (isCondition ? LentValues.Receivers(root) : LentValues.InitializerReceivers(root))
            .Where(receiver => RefStructs.Is(receiver.Type) && !SuspendsOnceMade(root, receiver));
        return [.. receivers.Concat(StackOnlyOperands(root)).Distinct<Expression>(ReferenceEqualityComparer.Instance)];
    }

    private static bool SuspendsOnceMade(object node, Expression made)
    {
        if(ReferenceEquals(node, made))
        {
            return false;
        }

        var children = BodyWalker.ChildrenOf(node).ToList();
        var holder = children.FindIndex(child => BodyWalker.DescendantsAndSelf(child).Contains(made));
        return Suspends(node) || children.Skip(holder + 1).Any(ContainsAwait) || SuspendsOnceMade(children[holder], made);
    }

    private static IEnumerable<Expression> ConditionsApart(IfStatement chain)
    {
        for(var branch = chain; branch is not null; branch = branch.ElseBranch as IfStatement)
        {
            if(LifetimeLowering.Active.Bound(branch).Count == 0
                && (!branch.ConditionBinds || (!ContainsAwait(branch.Condition) && Bindings(branch.Condition).All(binding => Outlives(binding, branch)))))
            {
                yield return branch.Condition;
            }
        }
    }

    private static List<LocalVariable> Bindings(Expression condition)
    {
        return [.. BodyWalker.DescendantsAndSelf(condition).OfType<Pattern>().Select(pattern => pattern.Binding).OfType<LocalVariable>().Distinct()];
    }

    private static bool Outlives(LocalVariable binding, IfStatement branch)
    {
        return !RefStructs.Is(binding.Type) && !LendingConvention.Located(binding.Type) && TypeNameEmitter.EmitInferable(binding.Type) != "var"
            && !LocalNames.HasCell(binding) && !HasSuspendedStorage(binding) && CapturedReceivers.Box(binding) is null && !CapturedReceivers.TracksAlias(binding)
            && (branch.ElseBranch is not { } otherwise || !Reads(otherwise, binding));
    }

    private static bool DeconstructsInPlace(Expression initializer)
    {
        return initializer is TupleLiteralExpression literal
            && (literal.ContextualSlots is not null || literal.Elements.Any(element => RefStructs.Is(element.Type)));
    }

    internal static void EmitLoopTest(Expression condition, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        using var apart = EvaluateApart(condition, writer, diagnostics);
        GuardChain.EmitBreaks(apart is null ? GuardChain.Split(condition) : [[condition]], writer, diagnostics);
    }

    private static UnitHoisting.Hoisting? EvaluateApart(Expression root, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(LifetimeLowering.OwedApart(root) is not { } owed)
        {
            return null;
        }

        var result = TemporaryName();
        var bindings = Bindings(root);
        var type = TypeNameEmitter.EmitInferable(root.Type);
        writer.WriteLine($"{type} {result} = {(type == "var" ? AnonymousReach.DefaultWitness(root.Type) : "default!")};");
        foreach(var binding in bindings)
        {
            writer.WriteLine($"{TypeNameEmitter.EmitInferable(binding.Type)} {LocalNames.Of(binding)} = default!;");
        }

        EmitWithInitializerReceivers([], root, owed, () =>
        {
            if(bindings.Count == 0)
            {
                EmitSequenced(root, $"{result} = ", writer, diagnostics);
                return;
            }

            var outer = bindings.ConvertAll(binding => (Binding: binding, Name: LocalNames.Of(binding)));
            using var inner = LocalNames.RenamePatternBindings(bindings.ConvertAll(binding => (binding, TemporaryName())));
            GuardChain.EmitNested(GuardChain.Split(root), BinaryOperatorKind.LogicalAnd, writer, diagnostics, () =>
            {
                writer.WriteLine($"{result} = true;");
                outer.ForEach(carried => writer.WriteLine($"{carried.Name} = {LocalNames.Of(carried.Binding)};"));
            });
        }, writer, diagnostics);

        var evaluated = new UnitHoisting.Hoisting([], []);
        evaluated.Bind(root, result);
        return evaluated;
    }
}