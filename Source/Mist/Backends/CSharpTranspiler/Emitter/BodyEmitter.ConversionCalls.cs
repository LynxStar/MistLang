using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// A use of a conversion <see cref="OperatorMethods"/> emits as a method. A cast's own capture is the hidden
/// argument; the operand is still evaluated before it, as a cast through a C# operator evaluates its operand before
/// its captures, so an operand that runs code is bound first when a capture runs code too. An implicit conversion's
/// target was written by another node, so the value it reads is the one that node captured, kept in a local, and not
/// the variable's value when the conversion runs.
/// </summary>
internal static partial class BodyEmitter
{
    private static string ConversionCall(CastExpression cast, DiagnosticBag diagnostics)
    {
        var conversion = cast.Operator!;
        var owner = OperatorMethods.Owner(conversion, cast.Type, cast.OperatorClosing);
        var unconsumed = cast.Captures.Where(capture => Evaluates(capture) && !ConsumedByClosing(owner, capture)).ToList();
        var consumed = cast.Captures.Any(capture => Evaluates(capture) && ConsumedByClosing(owner, capture));

        return Evaluating(unconsumed, cast, cast.Operand, () =>
        {
            var (operand, entered) = Converted(conversion, cast.Operand, cast.ParameterType, () => Render(cast.Operand, diagnostics), diagnostics);
            if(consumed && cast.Operand is not LiteralExpression && !IsPlainRead(cast.Operand) && boundParts?.ContainsKey(cast.Operand) != true)
            {
                var name = TemporaryName();
                var call = OperatorMethods.Call(conversion, owner, [CastLowering.Argument(cast, name, entered)], diagnostics);

                return $"({(entered ? $"({operand})" : RenderAt(cast.Operand, SwitchPrecedence + 1, diagnostics))} switch {{ var {name} => {call} }})";
            }

            return OperatorMethods.Call(conversion, owner, [CastLowering.Argument(cast, operand, entered)], diagnostics);
        }, diagnostics);
    }

    private static string LocationConversionCall(CastOperator conversion, CastExpression cast, DiagnosticBag diagnostics)
    {
        string call()
        {
            return CastLowering.LocationCall(conversion, cast.Operand, cast.ParameterType, cast.Type, cast.OperatorClosing, diagnostics);
        }

        if(!cast.Captures.Any(Evaluates))
        {
            return call();
        }

        var owner = OperatorMethods.Owner(conversion, cast.Type, cast.OperatorClosing);
        var sequence = new Sequence();
        Place(cast.Operand, Reading.Reference, sequence);
        sequence.Steps.AddRange(cast.Captures.Where(capture => Evaluates(capture) && !ConsumedByClosing(owner, capture)).Select(capture => new Ahead(null, capture)));
        sequence.Owners.Add(cast);

        return Evaluating(sequence, call, diagnostics);
    }

    private static bool EntersParameter(Expression operand, IMistType parameter)
    {
        return EntersSpelled(operand, parameter) || IsDecomposed(operand, parameter)
            || UnionEntry.Present(operand.Type, parameter, "") is not null
            || UnionEntry.Factory(operand.Type, parameter) is not null
            || UnionEntry.Refinements(operand, parameter).Count > 0;
    }

    private static (string Operand, bool Entered) Converted(
        CastOperator? called, Expression operand, IMistType? parameter, Func<string> render, DiagnosticBag diagnostics)
    {
        if(called is not { Modifiers.IsIntrinsic: false } || parameter is null || !EntersParameter(operand, parameter)
            || (CloneDemand.Clones is { } clones && LentCopies.ClonesOperand(called.SourceParameter, operand, clones)))
        {
            return (render(), false);
        }

        var writer = new CSharpWriter();
        EmitEntering(operand, parameter, writer, diagnostics);
        return (writer.ToString(), true);
    }

    private static string ConvertedRead(ImplicitConversionExpression conversion, string read, DiagnosticBag diagnostics)
    {
        var entering = conversion is { Operator.Modifiers.IsIntrinsic: false, ParameterType: UnionType or ITupleType }
            ? EnteringRead(conversion.Operand, conversion.Operand.Type, conversion.ParameterType, read)
            : null;
        return CastLowering.Implicit(conversion, entering ?? read, diagnostics, entered: entering is not null);
    }

    private static IEnumerable<SlotCapture> ConvertedCaptures(ImplicitConversionExpression conversion)
    {
        return conversion.Operator is { } called && OperatorMethods.Applies(called)
            ? ClosingCaptures(OperatorMethods.Owner(called, conversion.Type, conversion.OperatorClosing))
            : [];
    }
}