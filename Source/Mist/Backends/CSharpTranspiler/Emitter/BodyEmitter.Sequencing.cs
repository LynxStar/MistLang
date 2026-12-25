using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    [ThreadStatic]
    private static bool inlineArgumentClones;

    private static void EmitImmediateConditionalTask(Expression call, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var name = TemporaryName();
        EmitSequenced(call, $"var {name} = ", writer, diagnostics);
        writer.WriteLine(DropInsertion.EndChain(name, call.Type, blockingAwaits || !awaitsCleanup, dropsResult: true));
    }

    private static void EmitReturn(ReturnStatement returnStmt, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(!returnsUnit && returnStmt.Value is { } value && OptionalUnion.IsVoid(value.Type))
        {
            if(value is InvocationExpression)
            {
                EmitSequenced(value, null, writer, diagnostics);
            }
            else
            {
                using var evaluating = AtStatement(value, writer, diagnostics);
                using var hoisted = EmitHoisted(value, writer, diagnostics, discarded: true);
            }

            writer.WriteLine(BareReturn());
        }
        else if(returnStmt is { IsExitCode: true, Value: { } exitCode })
        {
            EmitSequenced(exitCode, $"{TypeNames.Of("System.Environment")}.ExitCode = ", writer, diagnostics, slot: returnStmt.TargetType);
            writer.WriteLine("return;");
        }
        else if(returnStmt.Value is { } returned && constructionCall is { } call && !returnStmt.IsRef
            && ConstructionLowering.Carries(TypeNameEmitter.Closed(returnStmt.TargetType ?? returned.Type)))
        {
            using var evaluating = AtStatement(returned, writer, diagnostics);
            using var hoisted = EmitHoisted(returned, writer, diagnostics);
            writer.Write($"return {ConstructionLowering.Runtime()}.Return({call}, ");
            EmitConstructionValue(returned, returnStmt.TargetType ?? returned.Type, writer, diagnostics);
            writer.Append(");");
            writer.AppendLine();
        }
        else if(returnStmt is { IsRef: true, Value: { } source, TargetType: { } target } && carrierScope?.ReturnsLoan == true)
        {
            using var evaluating = AtStatement(source, writer, diagnostics);
            using var hoisted = EmitHoisted(source, writer, diagnostics);
            writer.Write("return ");
            EmitGenericReadonlyLoan(source, target, writer, diagnostics);
            writer.Append(";");
            writer.AppendLine();
        }
        else if(returnStmt.Value is not null)
        {
            KeepReturnedTask(returnStmt, writer);
            EmitSequenced(returnStmt.Value, returnStmt.IsRef ? "return ref " : "return ", writer, diagnostics,
                slot: returnStmt.TargetType, lendsResult: returnStmt.IsRef);
        }
        else
        {
            writer.WriteLine(BareReturn());
        }
    }

    internal static void EmitSequenced(
        Expression value,
        string? lead,
        CSharpWriter writer,
        DiagnosticBag diagnostics,
        bool branchTaken = false,
        IMistType? slot = null,
        bool lendsResult = false,
        string? construction = null,
        string? constructionReturn = null,
        string? selectedRelease = null,
        bool constructionValue = false)
    {
        if(lead is null && value is InvocationExpression conditional && NeedsConditionalBranch(conditional))
        {
            EmitConditionalBranch(conditional, writer, diagnostics);
            return;
        }

        using var evaluating = AtStatement(value, writer, diagnostics);
        using var hoisted = EmitHoisted(value, writer, diagnostics, discarded: lead is null, branchTaken);

        if(hoisted.Consumes(value))
        {
            return;
        }

        using var bound = lead is null ? BindAtStatement(value, writer, diagnostics) : null;
        EmitStatementCall(value, () =>
        {
            writer.Write(lead ?? StatementLead(value));
            if(construction is not null)
            {
                EmitConstructedStore(value, slot ?? value.Type, construction, writer, diagnostics);
            }
            else if(constructionValue)
            {
                EmitConstructionValue(value, slot ?? value.Type, writer, diagnostics);
            }
            else if(constructionReturn is not null)
            {
                writer.Append($"{ConstructionLowering.Runtime()}.Return({constructionReturn}, ");
                EmitConstructionValue(value, slot ?? value.Type, writer, diagnostics);
                writer.Append(")");
            }
            else if(lead is null && (value is LambdaExpression || ReturnedLoanCall(value) is not null || WritesNatively(value)))
            {
                EmitDiscardedExpression(value, writer, diagnostics);
            }
            else if(!lendsResult)
            {
                EmitEntering(value, slot, writer, diagnostics);
            }
            else
            {
                EmitReturnedLocation(value, slot, writer, diagnostics);
            }

            writer.Append(";");
            writer.AppendLine();
        }, writer);

        if(selectedRelease is not null)
        {
            ConditionalLowering.AssignSelectedRelease(value, selectedRelease, writer);
        }
    }

    /// <summary>
    /// A selection lowered inside an arm of another one assigns <paramref name="selection"/>, the enclosing one's
    /// reference, itself: C# gives a scoped reference declared in the arm's block a narrower escape scope than
    /// the enclosing reference, and refuses to assign the one to the other.
    /// </summary>
    internal static void EmitSequencedLocation(
        Expression value, string lead, CSharpWriter writer, DiagnosticBag diagnostics, bool readOnly = false, SelectionTarget? selection = null)
    {
        if(selection is { Loan: null, Type: var stored } && SelectsOtherTypes(value, stored))
        {
            using var converted = EmitHoisted(value, writer, diagnostics);
            writer.Write(lead);
            EmitTemporaryLocation(value, writer, diagnostics, target: stored);
            writer.Append(";");
            writer.AppendLine();
            return;
        }

        var plan = UnitHoisting.Plan(value, location: true, readOnly: readOnly);
        var nested = selection is not null && plan.Steps is [.., { Kind: UnitHoisting.StepKind.LowerLocation } last]
            && ReferenceEquals(last.Expression, LocationOperand(value));
        using var hoisted = EmitHoisted(plan, writer, diagnostics, nested ? selection : null);
        if(nested)
        {
            return;
        }

        writer.Write(lead);
        if(selection?.Loan is { } loan)
        {
            EmitBorrowedCarrier(value, loan.Type, readOnly, [value], 0, writer, diagnostics);
        }
        else
        {
            EmitLocation(value, writer, diagnostics, readOnly);
        }

        writer.Append(";");
        writer.AppendLine();
    }

    internal static bool NeedsStatements(Expression value, bool discarded, bool inlineClones = false)
    {
        return !UnitHoisting.Plan(value, discarded, inlineClones: inlineClones).IsEmpty
            || (discarded && (EvaluatesCaptures(value)
                || (value is InvocationExpression call && (NeedsConditionalBranch(call) || BindsCallOperands(call)))));
    }

    internal static UnitHoisting.Hoisting EmitHoisted(
        Expression? root, CSharpWriter writer, DiagnosticBag diagnostics, bool discarded = false, bool branchTaken = false)
    {
        return EmitHoisted(UnitHoisting.Plan(root, discarded, branchTaken), writer, diagnostics);
    }

    internal static UnitHoisting.Hoisting EmitHoisted(
        UnitHoisting.Hoisting hoisting, CSharpWriter writer, DiagnosticBag diagnostics, SelectionTarget? selection = null)
    {
        foreach(var unplaced in hoisting.Unplaced)
        {
            diagnostics.ReportAtNodeTyped(
                BackendDiagnostics.UnhoistedUnitCall, unplaced.Call.Node, null, unplaced.Call is InvocationExpression { Method: { } called }
                    ? DiagnosticSnapshot.Symbol(called, called.Name)
                    : new SymbolValue("<value-call>", "The call"), new EnumValue(unplaced.Reason));
        }

        foreach(var late in hoisting.ReachedLate)
        {
            RefuseLateLocation(late, diagnostics);
            hoisting.BindRefused(late.Location);
        }

        foreach(var step in hoisting.Steps)
        {
            if(step.Kind == UnitHoisting.StepKind.Initialize && step.Expression is NewExpression creation)
            {
                var initialized = EmitSequencedInitializer(creation, writer, diagnostics);
                hoisting.Bind(creation, initialized.Target, construction: initialized.Construction);
                continue;
            }

            if(step.Expression is ResultPropagationExpression propagation && step.Kind == UnitHoisting.StepKind.Propagate)
            {
                var (payload, isLocation) = ResultLowering.Emit(propagation, hoisting, writer, diagnostics);
                hoisting.Bind(step.Expression, payload, isLocation);
                if((LifetimeLowering.Active.HoldsOperand(propagation) || LocalLifetimes.IsRelevant(propagation.Type)) && LifetimeLowering.LentAt(propagation) is not null)
                {
                    writer.WriteLine($"_ = {Render(propagation, diagnostics)};");
                }

                continue;
            }

            if(step.Kind == UnitHoisting.StepKind.HeldCompoundUpdate)
            {
                var updated = EmitHeldCompoundUpdate((CompoundAssignmentExpression)step.Expression, writer, diagnostics);
                hoisting.Bind(step.Expression, updated);
                continue;
            }

            if(step.Kind == UnitHoisting.StepKind.Defer)
            {
                var name = TemporaryName();
                var type = TypeNameEmitter.Emit(step.Expression.Type);
                var signature = blockingAwaits ? type : $"async {TypeNames.Of("System.Threading.Tasks.Task")}<{type}>";
                writer.WriteLine($"{signature} {name}()");
                using(writer.Block())
                {
                    EmitSequenced(step.Expression, "return ", writer, diagnostics);
                }

                hoisting.Bind(step.Expression, blockingAwaits ? $"{name}()" : $"(await {name}())", suspends: !blockingAwaits);
                continue;
            }

            if(step.Kind == UnitHoisting.StepKind.PrepareLocation)
            {
                hoisting.Bind(step.Expression, PrepareLocation(step.Expression, writer, diagnostics, step.LaterOperands), isLocation: true);
                continue;
            }

            if(step.Kind == UnitHoisting.StepKind.PrepareSelectedLocation)
            {
                var (selected, isBorrow) = PrepareSelectedLocation(step.Expression, writer, diagnostics);
                if(isBorrow)
                {
                    hoisting.BindBorrow(step.Expression, selected);
                }
                else
                {
                    hoisting.Bind(step.Expression, selected, isLocation: true);
                }

                continue;
            }

            if(step.Kind == UnitHoisting.StepKind.PrepareCarrierLoan && step.Argument is { } carrier)
            {
                var loan = PrepareCarrierSelection(step.Expression, carrier.Type, writer, diagnostics);
                hoisting.Bind(step.Expression, loan, entered: true);
                continue;
            }

            if(step.Kind == UnitHoisting.StepKind.SpillLocation)
            {
                if(step.ResumableLocation is { } root)
                {
                    hoisting.Bind(step.Expression, BindResumableLocation(step.Expression, root, step.ReadOnly, writer, diagnostics), isLocation: true);
                    continue;
                }

                if(step.ReadOnly && ReturnedLoanCall(step.Expression) is { } returned)
                {
                    hoisting.Bind(step.Expression, SpillReturnedLoan(returned, step.Expression, writer, diagnostics), isLoan: true);
                    continue;
                }

                var location = TemporaryName();
                // C# infers the alias's escape scope from its initializer when the call can return the reference.
                var scope = step.ScopedLocation ? "scoped " : "";
                writer.Write($"{scope}{RefKeywords.For(true, step.ReadOnly)}{TypeNameEmitter.EmitInferable(step.Expression.Type)} {location} = ref ");
                EmitLocation(step.Expression, writer, diagnostics, step.ReadOnly);
                writer.Append(";");
                writer.AppendLine();
                hoisting.Bind(step.Expression, location, isLocation: true);
                continue;
            }

            if(step.Kind is UnitHoisting.StepKind.Lower or UnitHoisting.StepKind.LowerLocation)
            {
                var location = step.Kind == UnitHoisting.StepKind.LowerLocation;
                var enclosing = location && ReferenceEquals(step, hoisting.Steps[^1]) ? selection : null;
                var loan = location ? step.Argument : null;
                if(ConditionalLowering.Emit(step.Expression, step.Valued, writer, diagnostics, location, step.ReadOnly, out var selectedRelease, out var construction, enclosing, loan) is { } result)
                {
                    if(loan is { Parameter: null })
                    {
                        hoisting.BindBorrow(step.Expression, result);
                        continue;
                    }

                    hoisting.Bind(step.Expression, result, isLocation: location, entered: loan is not null, selectedRelease: selectedRelease, construction: construction);
                }

                continue;
            }

            if(step.Kind is UnitHoisting.StepKind.Hoist)
            {
                using var evaluating = AtStatement(step.Expression, writer, diagnostics);

                if(step.Expression is InvocationExpression conditional && NeedsConditionalBranch(conditional))
                {
                    EmitConditionalBranch(conditional, writer, diagnostics);
                }
                else if(!EmitStaticUnitCall(step.Expression, writer, diagnostics))
                {
                    using var bound = BindAtStatement(step.Expression, writer, diagnostics);
                    EmitStatementCall(step.Expression, () => writer.WriteLine($"{Render(step.Expression, diagnostics)};"), writer);
                }

                hoisting.Bind(step.Expression, $"{TypeNames.Of("Standard.Void")}.Instance");
                continue;
            }

            var temporary = TemporaryName();
            if(step.Kind == UnitHoisting.StepKind.ReadCompoundTarget)
            {
                writer.WriteLine($"var {temporary} = {Render(step.Expression, diagnostics)};");
                hoisting.BindCompoundRead(step.Expression, temporary);
                continue;
            }

            if(step.Counted is { } counted)
            {
                writer.WriteLine($"var {temporary} = {CountedPosition(counted, diagnostics)};");
                hoisting.BindPosition(step.Expression, temporary);
                continue;
            }

            if(step.Argument is { } argument)
            {
                var type = argument.Parameter is { } parameter && UnitResultSlots.Slot(parameter.Type, argument.Type) is { } unit
                    ? unit : TypeNameEmitter.EmitInferable(argument.Type);
                writer.Write($"{type} {temporary} = ");
                EmitArgument(step.Expression, argument.Parameter, argument.Type, writer, diagnostics, argument.Method);
                writer.Append(";");
                writer.AppendLine();
            }
            else if(ConstructionLowering.CarriesValue(step.Expression) && CloneDemand.PrivateCopy(step.Expression) is null)
            {
                writer.WriteLine($"var {temporary} = {RenderConstructionValue(step.Expression, step.Expression.Type, diagnostics)};");
                hoisting.Bind(step.Expression, $"{temporary}.Value", isLocation: true, construction: temporary);
                continue;
            }
            else
            {
                var type = step.InferType ? "var" : TypeNameEmitter.EmitInferable(step.Expression.Type);
                writer.WriteLine($"{type} {temporary} = {RenderSpill(step.Expression, diagnostics)};");
            }

            hoisting.Bind(step.Expression, temporary, isLocation: true, entered: step.Argument is not null);
        }

        return hoisting;
    }

    internal static UnitHoisting.Hoisting? BindInlineArguments(UnitHoisting.InlineArguments? sequence, DiagnosticBag diagnostics)
    {
        if(sequence is null || sequence.Spills.Count == 0)
        {
            return null;
        }

        var arguments = new UnitHoisting.Hoisting([], []);
        try
        {
            var writer = new CSharpWriter();
            writer.Append("((");
            for(var i = 0; i < sequence.Spills.Count; i++)
            {
                if(i != 0)
                {
                    writer.Append(" && ");
                }

                EmitInlineSpill(sequence.Spills[i], arguments, writer, diagnostics);
            }

            // Pattern variables declared in the first clone argument remain in scope for the later arguments.
            writer.Append(") ? ");
            EmitExpression(sequence.Anchor, writer, diagnostics);
            writer.Append(" : default!)");
            arguments.Bind(sequence.Anchor, writer.ToString());
            return arguments;
        }
        catch
        {
            arguments.Dispose();
            throw;
        }
    }

    private static void EmitInlineSpill(UnitHoisting.Step step, UnitHoisting.Hoisting bindings, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var expression = step.Expression;
        var local = TemporaryName();
        if(step.Kind == UnitHoisting.StepKind.SpillLocation)
        {
            var carrier = IndexerLocations.Carrier(TypeNameEmitter.EmitInferable(expression.Type));
            writer.Append($"new {carrier}(ref ");
            if(step.ReadOnly)
            {
                writer.Append($"{TypeNames.Of("System.Runtime.CompilerServices.Unsafe")}.AsRef(in ");
            }

            EmitLocation(expression, writer, diagnostics, step.ReadOnly);
            writer.Append(step.ReadOnly ? $")) is var {local}" : $") is var {local}");
            var read = step.ReadOnly ? "ReadonlyReference" : "Reference";
            bindings.Bind(expression, $"{carrier}.{read}({local})", isLocation: true);
            return;
        }

        if(step.Counted is { } counted)
        {
            writer.Append($"({CountedPosition(counted, diagnostics)}) is var {local}");
            bindings.BindPosition(expression, local);
            return;
        }

        var type = TypeNameEmitter.EmitInferable(expression.Type);
        var value = RenderSpill(expression, diagnostics);
        var input = type == "var" ? $"({value})" : $"(({type})({value}))";
        writer.Append($"{input} is var {local}");
        bindings.Bind(expression, local, isLocation: true);
    }

    internal static void WithInlineArgumentClones(Action emit)
    {
        var previous = inlineArgumentClones;
        inlineArgumentClones = true;
        try
        {
            emit();
        }
        finally
        {
            inlineArgumentClones = previous;
        }
    }

    private static string RenderSpill(Expression expression, DiagnosticBag diagnostics)
    {
        return CloneDemand.PrivateCopy(expression) is { } copy
            ? RenderPrivateCopy(expression, copy, diagnostics)
            : Render(expression, diagnostics);
    }

    private static string PrepareLocation(Expression argument, CSharpWriter writer, DiagnosticBag diagnostics, IReadOnlyList<Expression>? later = null)
    {
        using var patterns = LocalNames.EnterPatterns();
        var source = NeedsHeldLocation(argument) ? argument : LocationOperand(argument);
        if(LifetimeLowering.LentAt(source) is { } held)
        {
            EmitSequenced(source, "_ = ", writer, diagnostics);
            return held.Temp;
        }

        if(HeldFieldOwner(source) is { } owner && LifetimeLowering.LentAt(owner) is { } holder)
        {
            EmitSequenced(owner, "_ = ", writer, diagnostics);
            using var bound = new BoundCallScope(new Dictionary<Expression, string>(ReferenceEqualityComparer.Instance) { [owner] = holder.Temp });
            return RenderDirectLocation(source, diagnostics, replayStable: true);
        }

        if((SelectedStruct(source) ?? HeldSelection(source)) is { } selected && NeedsResumableSelection(selected))
        {
            return RenderSelectedField(source, selected, PrepareSelectedLocation(selected, writer, diagnostics).Text, diagnostics);
        }

        if(ResumeSelection(source, writer, diagnostics, later) is { } selection)
        {
            return selection;
        }

        if(HasLenderSelection(source) && later?.Any(ContainsAwait) == true
            && LendingConvention.LocatedStruct(TypeNameEmitter.Closed(source.Type)) && LendingConvention.AllowsPrivateCopy(source.Type)
            && MaySelectLender(source))
        {
            RefuseSuspendedSelection(source, diagnostics, "Evaluate the selector and later arguments in their original order, then borrow the lender in the selected branch");
        }

        var name = TemporaryName();
        var lead = $"{TypeNameEmitter.EmitInferable(source.Type)} {name} = ";
        if(CloneDemand.PrivateCopy(source) is { } copy)
        {
            using var nested = EmitHoisted(source, writer, diagnostics);
            writer.WriteLine($"{lead}{RenderPrivateCopy(source, copy, diagnostics)};");
        }
        else
        {
            EmitSequenced(source, lead, writer, diagnostics);
        }

        return name;
    }

    internal static void RefuseSuspendedSelection(Expression source, DiagnosticBag diagnostics, string rewrite)
    {
        diagnostics.ReportAtNodeTyped(BackendDiagnostics.LentLocationInAsync, source.Node, null,
            new NameValue("selected argument"),
            new EnumValue($"its selected lender cannot be reacquired after suspension. {rewrite}"));
    }
}