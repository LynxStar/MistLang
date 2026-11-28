using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// A call that lends locations to an async member's cells (<see cref="CellEmitter"/>). What names a location is evaluated
/// once, where the call evaluates the argument: each class reference it is reached through and each element index is held
/// in a variable of its own, so the write-back reaches the storage that was lent even if a variable it was named through
/// changed while the task ran.
/// </summary>
internal static partial class BodyEmitter
{
    [ThreadStatic]
    private static Dictionary<Expression, (string Name, bool Forwarded, string? Read)>? lending;

    [ThreadStatic]
    private static HashSet<InvocationExpression>? celling;

    private readonly record struct CellLend(string Name, string? WriteTo, bool Captured, bool Plain = false);

    private static bool LendsCells(InvocationExpression invocation)
    {
        return invocation.Method is { } callee && !(celling?.Contains(invocation) ?? false)
            && (PendingTasks.CellsThis(callee) || (invocation.Parameters is { } parameters && parameters.Any(PendingTasks.InCell)));
    }

    private static void EmitCelled(InvocationExpression invocation, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var callee = invocation.Method!;
        var lends = new List<CellLend>();
        var lent = new List<Expression>();
        string? receiver = null;

        if(PendingTasks.CellsThis(callee))
        {
            var self = ThisTiers.ReceiverOf(invocation)
                ?? (callee.DeclaringBlock is not null && CellEmitter.ExtensionReceiver is { } implicitly ? new LocalReferenceExpression(invocation.Node, implicitly) : null);
            receiver = ForwardedReceiver(self) ?? LendReceiver(self, lends, diagnostics);
        }

        var parameters = invocation.Parameters ?? [];
        lending ??= new(ReferenceEqualityComparer.Instance);
        for(var i = 0; i < invocation.Arguments.Count && i < parameters.Count; i++)
        {
            if(!PendingTasks.InCell(parameters[i]))
            {
                continue;
            }

            var argument = invocation.Arguments[i];
            var name = TemporaryName();
            if(OwnershipAnalyzer.Unwrapped(argument) is LocalReferenceExpression { Local: var local } && CellEmitter.Holds(local))
            {
                lending[argument] = (LocalNames.Of(local), true, null);
            }
            else if(FreshLeaves.All(argument))
            {
                var held = LifetimeLowering.LentAt(argument) is var (temp, _) ? temp : LifetimeLowering.LocatedAt(argument);
                lends.Add(new CellLend(name, held, Captured: false, Plain: true));
                lending[argument] = (name, false, null);
            }
            else
            {
                var (read, write, captured) = Pinned(SlotBorrowArguments.Location(argument), diagnostics);
                lends.Add(new CellLend(name, write, captured));
                lending[argument] = (name, false, read);
            }

            lent.Add(argument);
        }

        var settles = lends.Exists(cell => !cell.Captured);
        var waits = settles && !blockingAwaits && lends.TrueForAll(cell => cell.Captured || cell.Plain);
        var written = lends.Where(cell => cell.WriteTo is not null).ToList();
        foreach(var _ in settles ? written : lends)
        {
            writer.Append(CellEmitter.Helper(settles ? "Back(" : "WriteBack("));
        }

        if(settles)
        {
            TaskCombinators.Completes();
            writer.Append(waits ? "(await MistTasks.SettleAsync(" : "MistTasks.Settle(");
        }

        _ = (celling ??= new(ReferenceEqualityComparer.Instance)).Add(invocation);
        try
        {
            if(receiver is not null)
            {
                EmitCellReceiverCall(invocation, callee, receiver, writer, diagnostics);
            }
            else
            {
                EmitDirect(invocation, writer, diagnostics);
            }
        }
        finally
        {
            _ = celling.Remove(invocation);
            foreach(var argument in lent)
            {
                _ = lending.Remove(argument);
            }
        }

        if(settles)
        {
            writer.Append(waits ? "))" : ")");
        }

        foreach(var cell in settles ? written : lends)
        {
            var value = TemporaryName();
            writer.Append(settles ? $", {cell.Name}, ref {cell.WriteTo})" : $", {cell.Name}, {value} => {cell.WriteTo} = {value})");
        }
    }

    private static string? ForwardedReceiver(Expression? self)
    {
        return (self is null ? null : OwnershipAnalyzer.Unwrapped(self)) switch
        {
            null or ThisExpression when ReceiverSpelling.Celled => CellEmitter.Receiver,
            LocalReferenceExpression { Local: var local } when CellEmitter.Holds(local) => LocalNames.Of(local),
            _ => null,
        };
    }

    private static string LendReceiver(Expression? self, List<CellLend> lends, DiagnosticBag diagnostics)
    {
        var name = TemporaryName();
        if(self is not null && FreshLeaves.All(self))
        {
            var made = new CSharpWriter();
            if(!EmitLentReceiver(self, made, diagnostics))
            {
                EmitExpression(self, made, diagnostics);
            }

            lends.Add(new CellLend(name, LifetimeLowering.LentAt(self)?.Temp, Captured: false, Plain: true));
            return $"{CellEmitter.Helper("Lend(")}{made}, out var {name})";
        }

        var (read, write, captured) = self is null ? (ReceiverSpelling.This, ReceiverSpelling.This, false) : Pinned(self, diagnostics);
        lends.Add(new CellLend(name, write, captured));
        return $"{CellEmitter.Helper("Lend(")}{read}, out var {name})";
    }

    private static (string Read, string Write, bool Captured) Pinned(Expression location, DiagnosticBag diagnostics)
    {
        var pins = new List<(string Name, Expression Value)>();
        var replaced = Pin(OwnershipAnalyzer.Unwrapped(location), pins);
        var write = Render(replaced, diagnostics);
        var read = write;

        for(var i = pins.Count - 1; i >= 0; i--)
        {
            read = $"{CellEmitter.Helper("Then(")}{CellEmitter.Helper("Hold(")}{Render(pins[i].Value, diagnostics)}, out var {pins[i].Name}), {read})";
        }

        return (read, write, CellEmitter.Capturable(replaced));
    }

    private static Expression Pin(Expression location, List<(string Name, Expression Value)> pins)
    {
        switch(location)
        {
            case MemberAccessExpression { Member: FieldResult found, IsConditional: false, Receiver: var holder } access when !found.Field.Modifiers.IsStatic:
                var pinned = ThisTiers.IsValue(Requirement.Unrefined(holder.Type)) ? Pin(OwnershipAnalyzer.Unwrapped(holder), pins) : PinValue(holder, pins);
                return ReferenceEquals(pinned, holder)
                    ? access
                    : new MemberAccessExpression(access.Node, pinned, access.MemberName, access.Type, access.TypeArguments, isConditional: false, access.Member);
            case IndexExpression { Indexer: null, FromEnd: null, Slice: null } element:
                return new IndexExpression(element.Node, PinValue(element.Receiver, pins), PinValue(element.Index, pins), element.Type) { ParameterType = element.ParameterType };
            default:
                return location;
        }
    }

    private static Expression PinValue(Expression value, List<(string Name, Expression Value)> pins)
    {
        if(OwnershipAnalyzer.Unwrapped(value) is LiteralExpression or ThisExpression or TypeReferenceExpression)
        {
            return value;
        }

        var held = new LocalVariable(TemporaryName(), value.Type);
        pins.Add((LocalNames.Of(held), value));
        return new LocalReferenceExpression(value.Node, held);
    }

    private static bool EmitCell(Expression argument, Parameter? parameter, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(parameter is null || !PendingTasks.InCell(parameter))
        {
            return false;
        }

        if(lending is null || !lending.TryGetValue(argument, out var cell))
        {
            writer.Append($"new {CellEmitter.Type(parameter.Type)}(");
            EmitExpression(argument, writer, diagnostics);
            writer.Append(")");
            return true;
        }

        if(cell.Forwarded)
        {
            writer.Append(cell.Name);
            return true;
        }

        writer.Append(CellEmitter.Helper("Lend("));
        if(cell.Read is { } read)
        {
            writer.Append(read);
        }
        else
        {
            EmitLocation(argument, writer, diagnostics, keyword: false);
        }

        writer.Append($", out var {cell.Name})");
        return true;
    }

    private static void EmitCellReceiverCall(InvocationExpression invocation, Method callee, string receiver, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var written = invocation.Receiver switch
        {
            MemberAccessExpression access => access.TypeArguments,
            MethodReferenceExpression reference => reference.TypeArguments,
            _ => [],
        };

        var (arguments, parameters) = ExtensionBlockEmitter.CallTypeArguments(callee, written);
        var name = CalleeName(callee.Name, arguments, parameters) + (written.Count > 0 ? EmitTypeArguments(arguments, parameters) : "");
        var rest = new CSharpWriter();
        EmitWitnesses(invocation, rest, diagnostics);
        EmitArguments(invocation.Arguments, invocation.Parameters, invocation.ParameterTypes, rest, diagnostics, callee);
        var tail = rest.ToString();

        if(callee.DeclaringBlock is not null || callee.ClosedBlock is not null)
        {
            writer.Append($"{receiver}.{name}({tail})");
            return;
        }

        var owner = ThisTiers.ReceiverOf(invocation)?.Type ?? enclosingType ?? callee.DeclaringType!;
        writer.Append($"{TypeNameEmitter.Emit(Requirement.Unrefined(owner))}.{name}({receiver}{(tail.Length > 0 ? ", " : "")}{tail})");
    }
}