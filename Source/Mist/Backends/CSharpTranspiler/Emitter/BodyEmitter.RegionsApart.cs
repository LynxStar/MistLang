using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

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
        var awaits = ContainsAwait(statement);
        var roots = statement switch
        {
            IfStatement branch => ConditionsApart(branch),
            _ when LifetimeLowering.Active.Bound(statement).Count > 0 => [],
            WhileStatement loop => EndsApart(loop.Condition, awaits) ? [loop.Condition] : [],
            ForStatement { Condition: { } condition } => EndsApart(condition, awaits) ? [condition] : [],
            WithBlockStatement scope => [scope.Value],
            ForEachStatement loop => [loop.Collection],
            TupleDeconstructionStatement { Initializer: var initializer } when !DeconstructsInPlace(initializer) => [initializer],
            _ => [],
        };

        var evaluated = roots.Where(root => !RefStructs.Is(root.Type) && AnonymousReach.HasDefaultWitness(EvaluatedType(root)))
            .Select(root => (Root: root, Owed: StackOnlyWithin(root, statement is IfStatement or WhileStatement or ForStatement, awaits, LoopClauses(statement).Contains(root))));
        var whole = statement switch
        {
            ExpressionStatement { Expression: var expression } => RegionsApart(expression, DropInsertion.IsDiscardedTask(expression)),
            ReturnStatement { Value: { } value } => RegionsApart(value),
            ForStatement { Iterator: { } step } when awaits && LifetimeLowering.Active.Bound(step).Count == 0
                => [(step, StackOnlyWithin(step, isCondition: true, awaits, isClause: true))],
            _ => [],
        };

        return evaluated.Concat(whole).Where(apart => apart.Owed.Count > 0);
    }

    internal static IEnumerable<(Expression Root, List<Expression> Owed)> RegionsApart(Expression root, bool isDiscardedTask = false)
    {
        var evaluated = isDiscardedTask ? EndedValues.Owed(EmissionFlow.Graphs, root) : root;
        if(isDiscardedTask ? EndedValues.Discard(EmissionFlow.Graphs, root) is DiscardedLifetime.Scope : ContainsAwait(root))
        {
            var switchOwners = LifetimeLowering.SwitchFieldOwners(evaluated);
            yield return (evaluated, [.. LentValues.Within(EmissionFlow.Graphs, evaluated).Where(value => RefStructs.Is(value.Type) && !switchOwners.Contains(Operands.Unwrapped(value)))]);
        }
    }

    internal static IEnumerable<Expression> HeldAroundLoop(Statement loop)
    {
        return loop is WhileStatement or ForStatement && ContainsAwait(loop)
            ? LentValues.Repeated(EmissionFlow.Graphs, loop).Concat(LoopClauses(loop).SelectMany(root => FreshReceivers.Within(EmissionFlow.Graphs, root))).Where(value => RefStructs.Is(value.Type)).Except(RegionsApart(loop).SelectMany(apart => apart.Owed))
            : [];
    }

    private static IEnumerable<Expression> LoopClauses(Statement loop)
    {
        return (loop switch
        {
            WhileStatement repeated => [repeated.Condition],
            ForStatement counted => [counted.Condition, counted.Iterator],
            _ => (Expression?[])[],
        }).OfType<Expression>();
    }

    private static bool EndsApart(Expression condition, bool awaits)
    {
        var bindings = Bindings(condition);
        return bindings.Count == 0 || (awaits && bindings.TrueForAll(binding => Outlives(binding, otherwise: null)));
    }

    internal static IEnumerable<Expression> StackOnlyOperands(Expression root)
    {
        return ContainsAwait(root) ? [] : LentValues.HeldWithin(EmissionFlow.Graphs, [root])
            .Where(operand => RefStructs.Is(operand.Type) && LifetimeLowering.Active.HoldsOperand(operand));
    }

    internal static IEnumerable<Expression> StackOnlyArguments(LocalDeclarationStatement declaration, bool kept = false)
    {
        return declaration.Initializer is not { } initializer || blockingAwaits || !ContainsAwait(initializer)
            ? [] : LentValues.ArgumentTemporaries(EmissionFlow.Graphs, initializer)
                .Where(lent => RefStructs.Is(lent.Value.Type) && KeepsLoan(declaration.Local, lent.Taker) == kept).Select(lent => lent.Value);
    }

    private static bool KeepsLoan(LocalVariable local, Expression taker)
    {
        return local.IsRef || LifetimeLowering.Active.Tiers.IsLoan(local) || local.Ownership is OwnershipKind.Borrowed or OwnershipKind.Frozen
            || (RefStructs.Is(local.Type) && RefStructs.Is(taker.Type));
    }

    private static List<Expression> StackOnlyWithin(Expression root, bool isCondition, bool awaits, bool isClause)
    {
        var receivers = (isCondition ? LentValues.Receivers(EmissionFlow.Graphs, root).Concat(awaits ? LentValues.Arguments(EmissionFlow.Graphs, root) : []) : LentValues.InitializerReceivers(EmissionFlow.Graphs, root))
            .Where(receiver => RefStructs.Is(receiver.Type));
        return [.. (isClause ? FreshReceivers.Within(EmissionFlow.Graphs, root) : []).Where(receiver => RefStructs.Is(receiver.Type)).Concat(receivers).Concat(StackOnlyOperands(root)).Distinct<Expression>(ReferenceEqualityComparer.Instance)];
    }

    private static IEnumerable<Expression> ConditionsApart(IfStatement chain)
    {
        for(var branch = chain; branch is not null; branch = branch.ElseBranch as IfStatement)
        {
            if(Bindings(branch.Condition).TrueForAll(binding => IsDeclaredAhead(binding, branch)
                || Outlives(binding, branch.ElseBranch, NamesTemporary(binding, branch.Condition))))
            {
                yield return branch.Condition;
            }
        }
    }

    private static List<LocalVariable> Bindings(object tested)
    {
        return [.. BodyWalker.DescendantsAndSelf(tested).OfType<Pattern>().Select(pattern => pattern.Binding).OfType<LocalVariable>().Distinct()];
    }

    private static bool IsDeclaredAhead(LocalVariable binding, object scope)
    {
        return !RefStructs.Is(binding.Type) && LifetimeLowering.Active.Bound(scope).Any(lifetime => ReferenceEquals(lifetime.Site.Binding, binding));
    }

    private static bool NamesTemporary(LocalVariable binding, Expression condition)
    {
        return BodyWalker.DescendantsAndSelf(condition).OfType<IsPatternExpression>()
            .Any(test => ReferenceEquals(test.Pattern.Binding, binding) && Operands.Selected(test.Scrutinee).All(EndedValues.IsTemporary));
    }

    private static bool Outlives(LocalVariable binding, object? otherwise, bool namesTemporary = false)
    {
        return !RefStructs.Is(binding.Type) && (!LendingConvention.Located(binding.Type) || namesTemporary) && TypeNameEmitter.EmitInferable(binding.Type) != "var"
            && !LocalNames.HasCell(binding) && !HasSuspendedStorage(binding) && CapturedReceivers.Box(binding) is null && !CapturedReceivers.TracksAlias(binding)
            && (otherwise is null || !Reads(otherwise, binding));
    }

    private static bool DeconstructsInPlace(Expression initializer)
    {
        return initializer is TupleLiteralExpression literal
            && literal.Elements.Select(element => element.Type).Concat(literal.ContextualSlots ?? []).Any(RefStructs.Is);
    }

    private static IMistType EvaluatedType(Expression root)
    {
        return root is TupleLiteralExpression { ContextualSlots: { } slots } ? new TupleType(slots) : root.Type;
    }

    private static void EmitApart(Expression root, Action emit, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        EmitWithInitializerReceivers([], root, LifetimeLowering.OwedApart(root) ?? [], emit, writer, diagnostics);
    }

    internal static void EmitLoopTest(Expression condition, Block body, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        using var apart = EvaluateApart(condition, writer, diagnostics, body);
        GuardChain.EmitBreaks(apart is null ? GuardChain.Split(condition) : [[condition]], writer, diagnostics);
    }

    private static UnitHoisting.Hoisting? EvaluateApart(Expression root, CSharpWriter writer, DiagnosticBag diagnostics, Block? guarded = null, object? scope = null)
    {
        if(LifetimeLowering.OwedApart(root) is not { } owed)
        {
            return null;
        }

        var result = TemporaryName();
        var bindings = guarded is null ? [] : Bindings(root).FindAll(binding => scope is null || !IsDeclaredAhead(binding, scope));
        var named = bindings.FindAll(binding => Reads(guarded!, binding));
        var assigned = named.Count == 0 ? null : HeldAssignments.Of(root);
        var carried = named.ConvertAll(binding => (Binding: binding, Name: LocalNames.Of(binding), IsAssigned: assigned?.Contains(binding) != false));
        var evaluatedType = EvaluatedType(root);
        var type = TypeNameEmitter.EmitInferable(evaluatedType);
        writer.WriteLine($"{type} {result} = {(type == "var" ? AnonymousReach.DefaultWitness(evaluatedType) : "default!")};");
        foreach(var (binding, name, isAssigned) in carried)
        {
            writer.WriteLine($"{TypeNameEmitter.EmitInferable(binding.Type)} {name}{(isAssigned ? " = default!" : "")};");
        }

        using(LocalNames.RenamePatternBindings(bindings.ConvertAll(binding => (binding, TemporaryName()))))
        {
            EmitWithInitializerReceivers([], root, owed, () =>
            {
                if(bindings.Count == 0)
                {
                    EmitSequenced(root, $"{result} = ", writer, diagnostics);
                    return;
                }

                if(UnitHoisting.Substitution(root) is { } settled)
                {
                    if(settled != "false")
                    {
                        writer.WriteLine($"{result} = {settled};");
                        keep();
                    }

                    return;
                }

                GuardChain.EmitNested(GuardChain.Split(root), BinaryOperatorKind.LogicalAnd, writer, diagnostics, () =>
                {
                    writer.WriteLine($"{result} = true;");
                    keep();
                });
            }, writer, diagnostics);
        }

        var evaluated = new UnitHoisting.Hoisting([], []);
        evaluated.Bind(root, result);
        return evaluated;

        void keep()
        {
            foreach(var (binding, name, _) in carried.Where(kept => kept.IsAssigned))
            {
                writer.WriteLine($"{name} = {LocalNames.Of(binding)};");
            }
        }
    }
}