using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    [ThreadStatic]
    private static Dictionary<Expression, AsyncLoan>? asyncLoans;

    private static bool EmitAsyncRestoringCall(InvocationExpression call, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(call.Method is not { } method || AsyncLentLocations.AsyncBody(method) is not { } declaration
            || call.ParameterTypes is not { } targets)
        {
            return false;
        }

        var parameters = declaration.ParametersList;
        var loans = new Dictionary<Expression, AsyncLoan>(ReferenceEqualityComparer.Instance);
        var slots = Slots(call.Arguments.Count, parameters).Where(slot => slot.Parameter < targets.Count).ToList();
        foreach(var (slot, index) in slots)
        {
            var argument = call.Arguments[index];
            if(AsyncLentLocations.TakesCell(method, parameters[slot])
                && AsyncLoanProjection.Of(declaration, parameters[slot], targets[slot]) is null
                && ProjectedUnionLoan(argument, TypeNameEmitter.Closed(targets[slot]), parameters[slot]) is null
                && FindAsyncLoan(argument, TypeNameEmitter.Closed(targets[slot])) is { } loan)
            {
                loans.Add(argument, loan with { FillAt = AsyncFillingArgument(call.Arguments, parameters, method, index) });
            }
        }

        if(loans.Count == 0)
        {
            return false;
        }

        if(call.Receiver is MemberAccessExpression { IsConditional: true })
        {
            EmitConditionalValue(call, writer, diagnostics);
            return true;
        }

        LifetimeLowering.RequireRuntime();
        writer.Append($"{TypeNames.Of("MistOwnership")}.Restoring(");
        var outer = asyncLoans;
        asyncLoans = loans;
        try
        {
            EmitDirectValue(call, writer, diagnostics);
        }
        finally
        {
            asyncLoans = outer;
        }

        // A task can suspend or fault before the lender can be used again, so the carrier is restored by the returned task.
        writer.Append(", () => { ");
        foreach(var loan in loans.Values)
        {
            var value = $"{loan.Cell}.Value";
            if(loan.SelectedLender is not null)
            {
                writer.Append($"{loan.Cell}.Restore(); ");
            }
            else if(loan.Coalesce is null)
            {
                writer.Append($"{loan.Lender} = {RestoredValue(value, loan.Carrier, loan.Source.Type, loan.Lender)}; ");
            }
            else
            {
                writer.Append($"if ({loan.Cell} is not null) {loan.Lender} = {value}; ");
            }
        }

        writer.Append("})");
        return true;
    }

    private static Expression? AsyncFillingArgument(IReadOnlyList<Expression> arguments, IReadOnlyList<Parameter> parameters, Method method, int lent)
    {
        var packed = FlattenedTupleSlot(parameters);
        for(var i = arguments.Count - 1; i > lent; i--)
        {
            var slot = ValuePack.SlotOf(parameters, arguments.Count, i);
            if(slot < parameters.Count && ArgumentKeywords.For(parameters[slot], method).Length == 0
                && (slot == packed || arguments[i] is not SpreadExpression))
            {
                return arguments[i];
            }
        }

        return null;
    }

    private static AsyncLoan? FindAsyncLoan(Expression argument, IMistType carrier)
    {
        var operand = AsyncLoanOperand(argument);
        if(operand is CoalesceExpression coalesce)
        {
            return FindAsyncCoalesceLoan(coalesce, carrier) ?? FindMixedAsyncSelectionLoan(coalesce, carrier);
        }

        if(operand is SwitchExpression choice)
        {
            return FindAsyncSelectionLoan(choice, carrier) ?? FindMixedAsyncSelectionLoan(choice, carrier);
        }

        if(AsyncLenderLocation(operand) is not { } lender)
        {
            return null;
        }

        var needsCarrier = SameLocationType(operand.Type, carrier)
            ? CanRestoreAsyncPayload(carrier) && !CanSupplyAsyncCell(operand, carrier)
            : LentMember(operand, carrier) is not null;
        return needsCarrier ? new AsyncLoan(operand, lender, carrier, TemporaryName()) : null;
    }

    private static AsyncLoan? FindAsyncCoalesceLoan(CoalesceExpression choice, IMistType carrier)
    {
        var type = TypeNameEmitter.Closed(choice.Type);
        var fallback = AsyncLoanOperand(choice.Right);
        if(!LendingConvention.LocatedStruct(type) || !CanSelectAsyncCoalesceLocation(choice, type)
            || RestoredValue("_", carrier, type, "_") is null)
        {
            return null;
        }

        if(SameLocationType(type, carrier) && AsyncLenderLocation(choice.Left) is { } optional
            && CanSupplyAsyncCell(fallback, type))
        {
            return new AsyncLoan(choice.Left, optional, carrier, TemporaryName()) { Coalesce = choice };
        }

        return CanRestoreAsyncPayload(type)
            ? ProjectAsyncSelection(choice, carrier, wholeCells: false,
                (writer, diagnostics) => EmitAsyncCoalesceLocation(choice, type, writer, diagnostics))
            : null;
    }

    private static AsyncLoan? FindAsyncSelectionLoan(SwitchExpression choice, IMistType carrier)
    {
        if(FirstAsyncSwitchResult(choice) is not { } result)
        {
            return null;
        }

        var type = TypeNameEmitter.Closed(result.Type);
        if(!LendingConvention.LocatedStruct(type) || RestoredValue("_", carrier, type, "_") is null)
        {
            return null;
        }

        var wholeCells = CanSelectAsyncCell(choice, type, AsyncLoanOperand);
        if(SameLocationType(type, carrier) && (wholeCells || !CanRestoreAsyncPayload(type)))
        {
            return null;
        }

        if(!wholeCells && !Selectable(choice, leaf => CanSupplyAsyncLocation(leaf, type), AsyncLoanOperand))
        {
            return null;
        }

        return ProjectAsyncSelection(result, carrier, wholeCells, (writer, diagnostics) =>
        {
            if(wholeCells)
            {
                EmitAsyncCellSelection(choice, type, writer, diagnostics, AsyncLoanOperand);
            }
            else
            {
                EmitSelectedArms(choice, writer, diagnostics,
                    leaf => EmitAsyncLocationOperand(leaf, type, writer, diagnostics), AsyncLoanOperand);
            }
        });
    }

    private static Expression? FirstAsyncSwitchResult(SwitchExpression choice)
    {
        if(choice.Arms.FirstOrDefault() is not { } arm)
        {
            return null;
        }

        // A coalesce arm lends its result type even when its left operand holds an optional.
        var result = AsyncLoanOperand(arm.Result);
        return result is SwitchExpression nested ? FirstAsyncSwitchResult(nested) : result;
    }

    private static AsyncLoan ProjectAsyncSelection(Expression member, IMistType carrier, bool wholeCells, Action<CSharpWriter, DiagnosticBag> emitSource)
    {
        var selected = TemporaryName();
        var lender = wholeCells ? $"{selected}.Value" : $"{selected}()";
        return new AsyncLoan(member, lender, carrier, TemporaryName()) { Selection = (selected, wholeCells, emitSource) };
    }

    private static bool CanRestoreAsyncPayload(IMistType type)
    {
        return LendingConvention.LocatedStruct(type) && LendingConvention.AllowsPrivateCopy(type) && !TypeNameEmitter.IsReferenceKind(type);
    }

    internal static Expression AsyncLoanOperand(Expression argument)
    {
        var source = LocationOperand(argument);
        return source switch
        {
            ImplicitConversionExpression { Operator: null } conversion => AsyncLoanOperand(conversion.Operand),
            AsExpression { Kind: AsConversionKind.Widening, Operand: var operand }
                when IsOptionalInjection(operand, source.Type) || IsUnionLenderInjection(operand.Type, source.Type)
                => AsyncLoanOperand(operand),
            CastExpression { Operator: null, IsConditional: false, Operand: var operand }
                when IsOptionalInjection(operand, source.Type) || IsUnionLenderInjection(operand.Type, source.Type)
                => AsyncLoanOperand(operand),
            _ => source,
        };
    }

    private static bool IsOptionalInjection(Expression operand, IMistType target)
    {
        return OptionalUnion.InnerType(TypeNameEmitter.Closed(target)) is { } payload && SameLocationType(operand.Type, payload);
    }

    private static string? AsyncLenderLocation(Expression operand)
    {
        if(operand is ThisExpression && ReceiverSpelling.CellOwner is not null)
        {
            return $"{ReceiverSpelling.Carrier}.Value";
        }

        if(AsyncLentLocations.NamedLocal(operand) is not { Local: var local } reference)
        {
            return null;
        }

        if(AsyncOptionalLoanName(local) is { } optional)
        {
            return AsyncOptionalPayload(reference) ? $"{optional}.Member" : null;
        }

        if(LocalNames.StablePatternLocation(local) is { } pattern)
        {
            return StoredLocations.Of(pattern, local.Type, reference.Type, reference.IsNarrowed);
        }

        return LocalNames.HasCell(local)
            ? StoredLocations.Of(LocalNames.Of(local), local.Type, reference.Type, reference.IsNarrowed)
            : null;
    }

    internal static bool EmitAsyncLoanArgument(Expression argument, IMistType? target, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(asyncLoans?.TryGetValue(argument, out var loan) == true)
        {
            EmitAsyncLoan(loan, writer, diagnostics);
            return true;
        }

        if(LocationOperand(argument) is SwitchExpression choice && LendingConvention.LocatedStruct(TypeNameEmitter.Closed(choice.Type))
            && (target is null || SameLocationType(choice.Type, target))
            && CanSelectAsyncCell(choice, choice.Type))
        {
            EmitAsyncCellSelection(choice, choice.Type, writer, diagnostics);
            return true;
        }

        return false;
    }

    internal static bool LendsAsyncSelection(Expression argument)
    {
        var source = LocationOperand(argument);
        return source is SwitchExpression or CoalesceExpression
            && LendingConvention.LocatedStruct(TypeNameEmitter.Closed(source.Type))
            && PlanLocation(source).MayHoldSource;
    }

    internal static bool LendsAsyncField(Expression argument)
    {
        return AsyncLoanOperand(argument) switch
        {
            SwitchExpression choice => PackTuplePatterns.Reached(choice.Arms).Any(arm => LendsAsyncField(arm.Result)),
            CoalesceExpression choice => (ReachedField(choice, readOnly: false) is { } field
                    && LendingConvention.Located(TypeNameEmitter.Closed(field.Type)))
                || LendsAsyncField(choice.Left) || LendsAsyncField(choice.Right),
            var operand => LendingConvention.Located(TypeNameEmitter.Closed(operand.Type)) && LendsFieldStorage(operand),
        };
    }

    private static bool CanSelectAsyncCell(SwitchExpression choice, IMistType target, Func<Expression, Expression>? operand = null)
    {
        return Selectable(choice, leaf => CanSupplyAsyncCell(leaf, target), operand);
    }

    private static bool CanSupplyAsyncLocation(Expression source, IMistType target)
    {
        if(!SameLocationType(source.Type, target))
        {
            return false;
        }

        return source switch
        {
            CoalesceExpression coalesce => CanSelectAsyncCoalesceLocation(coalesce, target),
            SwitchExpression choice => Selectable(choice, leaf => CanSupplyAsyncLocation(leaf, target), AsyncLoanOperand),
            _ => CanSupplyAsyncCell(source, target) || AsyncLenderLocation(source) is not null,
        };
    }

    private static bool CanSelectAsyncCoalesceLocation(CoalesceExpression choice, IMistType target)
    {
        var optional = TypeNameEmitter.Closed(choice.Left.Type);
        return OptionalUnion.InnerType(optional) is { } payload && TypeNameEmitter.IsValueKind(payload)
            && (SameLocationType(optional, target) || SameLocationType(payload, target))
            && CanSupplyAsyncLocation(AsyncLoanOperand(choice.Left), optional)
            && CanSupplyAsyncLocation(AsyncLoanOperand(choice.Right), target);
    }

    private static bool CanSupplyAsyncCell(Expression source, IMistType target)
    {
        if(!SameLocationType(source.Type, target))
        {
            return false;
        }

        if(LocationOperand(source) is SwitchExpression choice)
        {
            return CanSelectAsyncCell(choice, target);
        }

        if(AsyncLentLocations.Lender(source) is { } local)
        {
            return LocalNames.HasCell(local) && SameLocationType(local.Type, target)
                && (local.Parameter is not { } parameter || carrierScope?.AsyncProjection(parameter) is null);
        }

        return !PlanLocation(source).MayHoldSource && LentCopies.Fresh(source, CloneDemand.Clones ?? FlowGraphs.Shared.Clones);
    }

    private static void EmitAsyncCellSelection(SwitchExpression choice, IMistType target, CSharpWriter writer, DiagnosticBag diagnostics,
        Func<Expression, Expression>? operand = null)
    {
        EmitSelectedArms(choice, writer, diagnostics, leaf => EmitAsyncCellOperand(leaf, target, writer, diagnostics), operand);
    }

    private static void EmitAsyncCellOperand(Expression source, IMistType target, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(LocationOperand(source) is SwitchExpression choice)
        {
            EmitAsyncCellSelection(choice, target, writer, diagnostics);
        }
        else if(AsyncLentLocations.EmitCell(source, target, writer) is not null)
        {
            writer.Append($"new {AsyncLentLocations.CellType(TypeNameEmitter.EmitInferable(target))}(");
            EmitCoerced(source, target, writer, diagnostics);
            writer.Append(")");
        }
    }

    private static void EmitAsyncLoanFilling(Expression argument, IMistType target, bool cell, Action emit, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(asyncLoans?.Values.Where(loan => ReferenceEquals(loan.FillAt, argument)).ToArray() is not { Length: > 0 } fills)
        {
            emit();
            return;
        }

        var valueType = TypeNameEmitter.EmitInferable(target);
        var type = cell ? AsyncLentLocations.CellType(valueType) : valueType;
        foreach(var loan in fills)
        {
            writer.Append($"{TypeNames.Of("MistOwnership")}.Filled<{type}, {TypeNameEmitter.EmitInferable(loan.Carrier)}>(");
        }

        emit();
        foreach(var loan in fills.Reverse())
        {
            if(loan.SelectedLender is not null)
            {
                writer.Append($", {loan.Cell}.Fill())");
            }
            else if(loan.Coalesce is not null)
            {
                writer.Append($", {loan.Cell} is null ? default : ({loan.Cell}.Value = {TypeNames.Of("MistOwnership")}.NarrowedPayload(in {loan.Lender})))");
            }
            else
            {
                writer.Append($", {loan.Cell}.Value = ");
                EmitAsyncCarrierValue(loan.Source, loan.Carrier, loan.Lender, writer, diagnostics);
                writer.Append(")");
            }
        }
    }

    private static void EmitAsyncLoan(AsyncLoan loan, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var cellType = AsyncLentLocations.CellType(TypeNameEmitter.EmitInferable(loan.Carrier));
        if(loan.Coalesce is { } coalesce)
        {
            var present = TemporaryName();
            writer.Append($"({TypeNames.Of("MistOwnership")}.HoldCell(");
            EmitSubExpression(coalesce.Left, RelationalPrecedence, writer, diagnostics);
            writer.Append($" is {{ }} {present} ? new {cellType}({(loan.FillAt is null ? present : "")}) : null!, out var {loan.Cell}) ?? ");
            EmitAsyncCellOperand(AsyncLoanOperand(coalesce.Right), loan.Carrier, writer, diagnostics);
            writer.Append(")");
        }
        else if(loan.SelectedLender is { } selectedLender)
        {
            EmitMixedAsyncSelection(loan, selectedLender, requirePresent: false, writer, diagnostics);
            writer.Append($".Hold(out var {loan.Cell})");
        }
        else if(loan.Selection is var (selected, wholeCells, emitSource))
        {
            var parameter = TemporaryName();
            var helper = wholeCells ? "ProjectCell" : "ProjectLocation";
            writer.Append($"{TypeNames.Of("MistOwnership")}.{helper}<{TypeNameEmitter.EmitInferable(loan.Source.Type)}, {TypeNameEmitter.EmitInferable(loan.Carrier)}>(");
            emitSource(writer, diagnostics);
            if(loan.FillAt is null)
            {
                writer.Append($", static {parameter} => ");
                EmitAsyncCarrierValue(loan.Source, loan.Carrier, parameter, writer, diagnostics);
            }
            else
            {
                writer.Append(", null!");
            }

            writer.Append($", out var {selected}, out var {loan.Cell})");
        }
        else
        {
            writer.Append($"{TypeNames.Of("MistOwnership")}.HoldCell(new {cellType}(");
            if(loan.FillAt is null)
            {
                EmitAsyncCarrierValue(loan.Source, loan.Carrier, loan.Lender, writer, diagnostics);
            }

            writer.Append($"), out var {loan.Cell})");
        }
    }

    private static void EmitAsyncLocationOperand(Expression leaf, IMistType type, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(leaf is CoalesceExpression coalesce)
        {
            EmitAsyncCoalesceLocation(coalesce, type, writer, diagnostics);
            return;
        }

        if(leaf is SwitchExpression choice && !CanSelectAsyncCell(choice, type))
        {
            EmitSelectedArms(choice, writer, diagnostics,
                arm => EmitAsyncLocationOperand(arm, type, writer, diagnostics), AsyncLoanOperand);
            return;
        }

        if(AsyncLenderLocation(leaf) is { } location)
        {
            writer.Append($"(() => ref {location})");
            return;
        }

        writer.Append($"{TypeNames.Of("MistOwnership")}.CellLocation(");
        EmitAsyncCellOperand(leaf, type, writer, diagnostics);
        writer.Append(")");
    }

    private static void EmitAsyncCoalesceLocation(CoalesceExpression choice, IMistType type, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var left = AsyncLoanOperand(choice.Left);
        var optional = AsyncLenderLocation(left);
        var ownership = TypeNames.Of("MistOwnership");
        if(optional is null)
        {
            // The presence test and the loan must use the same selected optional even if a later argument suspends.
            var selected = TemporaryName();
            writer.Append($"(({ownership}.LoanLocation<{TypeNameEmitter.EmitInferable(left.Type)}>)(");
            EmitAsyncLocationOperand(left, TypeNameEmitter.Closed(left.Type), writer, diagnostics);
            writer.Append($") is var {selected}) && ");
            optional = $"{selected}()";
        }

        var present = SameLocationType(left.Type, type) ? optional : $"{ownership}.NarrowedPayload(in {optional})";
        writer.Append($"{optional} is not null ? (() => ref {present}) : ");
        EmitAsyncLocationOperand(AsyncLoanOperand(choice.Right), type, writer, diagnostics);
    }

    private static void EmitAsyncCarrierValue(Expression source, IMistType carrier, string value, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        using var substitutions = new UnitHoisting.Hoisting([], []);
        substitutions.Bind(source, value);
        EmitCoerced(source, carrier, writer, diagnostics);
    }

    private sealed record AsyncLoan(Expression Source, string Lender, IMistType Carrier, string Cell)
    {
        public CoalesceExpression? Coalesce { get; init; }
        public LenderPlan? SelectedLender { get; init; }
        public (string Lender, bool WholeCells, Action<CSharpWriter, DiagnosticBag> EmitSource)? Selection { get; init; }
        public Expression? FillAt { get; init; }
    }
}