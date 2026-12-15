using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    [ThreadStatic]
    private static Dictionary<Expression, string>? heldConversions;

    [ThreadStatic]
    private static Dictionary<Expression, List<(string Held, LentConversion Conversion)>>? heldFills;

    [ThreadStatic]
    private static Expression? statementCall;

    [ThreadStatic]
    private static Dictionary<InvocationExpression, List<string>>? restoredAfterStatement;

    [ThreadStatic]
    private static bool inlineStatement;

    [ThreadStatic]
    private static HashSet<string>? declaredCells;

    [ThreadStatic]
    private static Dictionary<Expression, string>? heldSelections;

    private static bool RestoresAfterStatement(Expression value)
    {
        return Operands.Unwrapped(value) is InvocationExpression invocation && OptionalUnion.IsVoid(invocation.Type)
            && LentConversions(invocation, statement: true).Count > 0;
    }

    private static List<LentConversion> LentConversions(InvocationExpression invocation)
    {
        return LentConversions(invocation, ReferenceEquals(statementCall, invocation));
    }

    // A member value lent to a union or optional parameter is converted into a carrier C# cannot alias, so the carrier is
    // named and its member is stored back into the lender when the call returns (ownership-v3 Requirement 7.1). The carrier
    // is filled from the lender by the last argument passed by value, so that it sees what the arguments before it write
    // to the lender, as a location lent by ref would. A `params` slot never fills: expanded, its argument is one element.
    private static List<LentConversion> LentConversions(InvocationExpression invocation, bool statement)
    {
        var method = invocation.Method;
        var parameters = method?.SourceDeclaration is not null ? AsyncPromotion.Declaration(method).ParametersList : invocation.Parameters;
        var arguments = invocation.Arguments;
        if(method is null || parameters is null || invocation.ParameterTypes is not { } targets || invocation.Type is ErrorType
            || arguments.Any(argument => argument is SpreadExpression))
        {
            return [];
        }

        var slots = Slots(arguments.Count, parameters).Where(slot => slot.Parameter < targets.Count).ToList();
        var lent = new List<LentConversion>();
        foreach(var (parameter, index) in slots)
        {
            var argument = arguments[index];
            var operand = argument is ImplicitConversionExpression { Operator: null } conversion ? conversion.Operand : argument;
            if(ArgumentKeywords.BorrowsByRef(parameters[parameter], method) && !AsyncLentLocations.TakesCell(method, parameters[parameter])
                && TypeNameEmitter.Closed(targets[parameter]) is var carrier && !SameLocationType(operand.Type, carrier)
                && LentMember(LocationOperand(operand), carrier) is { } lender
                && FillingArgument(slots, parameters, method, index) is var filling
                && !arguments.Skip((filling ?? index) + 1).Any(ContainsAwait))
            {
                lent.Add(new LentConversion(argument, lender, carrier, filling is { } at ? arguments[at] : null));
            }
        }

        return OptionalUnion.IsVoid(invocation.Type) && !statement ? [] : lent;
    }

    private static IEnumerable<(int Parameter, int Argument)> Slots(int arguments, IReadOnlyList<Parameter> parameters)
    {
        var flattened = FlattenedTupleSlot(parameters);
        var count = flattened is null ? Math.Min(arguments, parameters.Count) : parameters.Count;
        var next = 0;
        for(var parameter = 0; parameter < count; parameter++)
        {
            if(parameter == flattened)
            {
                next += arguments - count + 1;
                continue;
            }

            yield return (parameter, next++);
        }
    }

    private static int? FillingArgument(List<(int Parameter, int Argument)> slots, IReadOnlyList<Parameter> parameters, Method method, int lent)
    {
        return slots.LastOrDefault(slot => slot.Argument > lent && !parameters[slot.Parameter].IsFlattened
            && ArgumentKeywords.Prefix(parameters[slot.Parameter], method).Length == 0
            && !AsyncLentLocations.TakesCell(method, parameters[slot.Parameter])) is { Argument: > 0 } filling
                ? filling.Argument
                : null;
    }

    private static Expression? LentMember(Expression lender, IMistType carrier)
    {
        return LendingConvention.Located(lender.Type) && LendingConvention.Located(carrier)
            && !NeedsHeldLocation(lender)
            && PlanLocation(lender).KindFor(lender, readOnly: false) == LocationKind.Direct
            && LenderLocation(lender) is not null
            && RestoredValue("_", carrier, lender.Type, "_") is not null
                ? lender
                : null;
    }

    private static string? LenderLocation(Expression lender, DiagnosticBag? diagnostics = null)
    {
        if(lender is LocalReferenceExpression { IsNarrowed: true } narrowed)
        {
            return StoredLocations.Of(LocalNames.Of(narrowed.Local), narrowed.Local.Type, narrowed.Type, narrowed: true);
        }

        return diagnostics is null ? "" : RenderLocation(lender, diagnostics);
    }

    private static string? RestoredValue(string cell, IMistType carrier, IMistType lender, string current)
    {
        if(StoredLocations.Of(cell, carrier, lender) is { } stored)
        {
            return stored;
        }

        if(Requirement.Unrefined(TypeNameEmitter.Closed(carrier)) is not UnionType wide || OptionalUnion.IsOptional(wide)
            || Requirement.Unrefined(TypeNameEmitter.Closed(lender)) is not UnionType narrow || OptionalUnion.IsOptional(narrow))
        {
            return null;
        }

        var arms = new List<string>();
        foreach(var member in narrow.Constituents.Where(StoredLocations.InCarrier))
        {
            if(wide.Constituents.FirstOrDefault(constituent => SameLocationType(constituent, member)) is not { } held
                || StoredLocations.Of(cell, wide, member) is not { } payload)
            {
                return null;
            }

            arms.Add($"{cell}.{UnionCarrierNames.TagTest(held, wide)} ? {payload} : ");
        }

        return arms.Count == 0 ? null : $"({string.Concat(arms)}{current})";
    }

    private static void EmitRestoringCall(InvocationExpression invocation, Action emitCall, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var lent = LentConversions(invocation);
        if(lent.Count == 0)
        {
            emitCall();
            return;
        }

        LifetimeLowering.RequireRuntime();
        var outer = heldConversions;
        var outerFills = heldFills;
        var outerCells = declaredCells;
        var outerSelections = heldSelections;
        using var selected = new UnitHoisting.Hoisting([], []);
        heldConversions = new Dictionary<Expression, string>(ReferenceEqualityComparer.Instance);
        heldFills = new Dictionary<Expression, List<(string Held, LentConversion Conversion)>>(ReferenceEqualityComparer.Instance);
        var conditional = invocation.Receiver is MemberAccessExpression { IsConditional: true };
        declaredCells = conditional ? [] : null;
        heldSelections = new Dictionary<Expression, string>(ReferenceEqualityComparer.Instance);
        var restores = new List<(string Lender, string Value, string Cell)>();
        foreach(var conversion in lent)
        {
            var held = TemporaryName();
            heldConversions[conversion.Argument] = held;
            if(conversion.FilledBy is { } filling)
            {
                (heldFills.TryGetValue(filling, out var fills) ? fills : heldFills[filling] = []).Add((held, conversion));
            }

            if(LenderStorage.Of(conversion.Lender) is { RequiresSelection: true } storage
                && UnitHoisting.ReplacementOf(conversion.Lender) is not { IsLocation: true }
                && boundParts?.ContainsKey(conversion.Lender) != true)
            {
                if(conditional)
                {
                    EmissionDiagnostics.Report(diagnostics, "conditional call lending a selected member to a union or optional parameter", invocation.Method!.Name, invocation.Node);
                }

                heldSelections[conversion.Argument] = Selection(storage, selected, diagnostics);
            }

            var location = LenderLocation(conversion.Lender, diagnostics)!;
            var value = RestoredValue($"{held}[0]", conversion.Carrier, conversion.Lender.Type, location)!;
            restores.Add((location, conditional ? $"{held} is null ? {location} : {value}" : value, $"{TypeNames.Of("MistOwnership")}.Unheld(out {TypeNameEmitter.EmitInferable(conversion.Carrier)}[]? {held})"));
            _ = declaredCells?.Add(held);
        }

        var returnsValue = !OptionalUnion.IsVoid(invocation.Type);
        var restored = invocation.Method!.Modifiers.IsRef ? "RestoredLocation(ref " : "Restored(";
        try
        {
            if(returnsValue)
            {
                writer.Append(string.Concat(Enumerable.Reverse(restores).Select(restore
                    => $"{TypeNames.Of("MistOwnership")}.{restored}{(conditional ? $"{restore.Cell}, " : "")}")));
            }
            else if(conditional)
            {
                writer.Append(string.Concat(restores.Select(restore => $"{restore.Cell}{(inlineStatement ? ", " : "; ")}")));
            }

            emitCall();
        }
        finally
        {
            heldConversions = outer;
            heldFills = outerFills;
            declaredCells = outerCells;
            heldSelections = outerSelections;
        }

        if(returnsValue)
        {
            writer.Append(string.Concat(restores.Select(restore => $", ref {restore.Lender}, {restore.Value})")));
            return;
        }

        (restoredAfterStatement ??= new(ReferenceEqualityComparer.Instance))[invocation] = [.. restores.Select(restore => $"{restore.Lender} = {restore.Value}")];
    }

    private static string Selection(LenderStorage storage, UnitHoisting.Hoisting selected, DiagnosticBag diagnostics)
    {
        var name = TemporaryName();
        if(storage.Element is { } item)
        {
            var selection = $"({Render(item.Receiver, diagnostics)}, {Render(item.Index, diagnostics)}) is var {name}";
            selected.Bind(item, $"{name}.Item1[{name}.Item2]", isLocation: true);
            return selection;
        }

        var receiver = $"{RenderAt(storage.Receiver!, RelationalPrecedence, diagnostics)} is var {name}";
        selected.Bind(storage.Receiver!, name, isLocation: true);
        return receiver;
    }

    private static bool EmitHeldConversion(Expression argument, IMistType? target, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(heldConversions is null || !heldConversions.TryGetValue(argument, out var held) || target is null)
        {
            return false;
        }

        var cell = TypeNameEmitter.EmitInferable(target);
        var declared = declaredCells?.Contains(held) == true ? held : $"var {held}";
        var (open, close) = heldSelections!.TryGetValue(argument, out var selection) ? ($"({selection} ? ", " : null!)") : ("", "");
        if(heldFills!.Values.Any(fills => fills.Exists(fill => ReferenceEquals(fill.Conversion.Argument, argument))))
        {
            writer.Append($"{TypeNames.Of("MistOwnership")}.Held({open}new {cell}[1]{close}, out {declared})[0]");
            return true;
        }

        writer.Append($"{TypeNames.Of("MistOwnership")}.Held({open}new {cell}[] {{ ");
        EmitCoerced(argument, target, writer, diagnostics);
        writer.Append($" }}{close}, out {declared})[0]");
        return true;
    }

    private static void EmitFilling(Expression argument, IMistType target, Action emit, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(heldFills is null || !heldFills.TryGetValue(argument, out var fills))
        {
            emit();
            return;
        }

        var value = TypeNameEmitter.EmitInferable(target);
        writer.Append(string.Concat(Enumerable.Reverse(fills).Select(fill
            => $"{TypeNames.Of("MistOwnership")}.Filled<{value}, {TypeNameEmitter.EmitInferable(fill.Conversion.Carrier)}>(")));
        emit();
        foreach(var (held, conversion) in fills)
        {
            writer.Append($", {held}[0] = ");
            EmitCoerced(conversion.Argument, conversion.Carrier, writer, diagnostics);
            writer.Append(")");
        }
    }

    private static void EmitStatementCall(Expression expression, Action emit, CSharpWriter writer, bool inline = false)
    {
        var outerCall = statementCall;
        var outerRestores = restoredAfterStatement;
        var outerInline = inlineStatement;
        statementCall = Operands.Unwrapped(expression) as InvocationExpression;
        restoredAfterStatement = null;
        inlineStatement = inline;
        try
        {
            emit();
            foreach(var restore in restoredAfterStatement?.Values.SelectMany(restores => restores) ?? [])
            {
                if(inline)
                {
                    writer.Append($", {restore}");
                }
                else
                {
                    writer.WriteLine($"{restore};");
                }
            }
        }
        finally
        {
            statementCall = outerCall;
            restoredAfterStatement = outerRestores;
            inlineStatement = outerInline;
        }
    }

    private readonly record struct LentConversion(Expression Argument, Expression Lender, IMistType Carrier, Expression? FilledBy);
}