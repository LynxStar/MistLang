using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    [ThreadStatic]
    private static BorrowedCarrierScope? carrierScope;

    [ThreadStatic]
    private static Dictionary<LocalVariable, string>? borrowerAliases;

    internal static IDisposable EnterBorrowedCarriers(Method? method)
    {
        return new BorrowedCarrierScope(method);
    }

    private sealed class BorrowedCarrierScope : IDisposable
    {
        private readonly BorrowedCarrierScope? outer = carrierScope;
        private readonly Dictionary<LocalVariable, string>? outerAliases = borrowerAliases;
        private readonly Method? method;

        public BorrowedCarrierScope(Method? method)
        {
            this.method = method;
            carrierScope = this;
            borrowerAliases ??= new Dictionary<LocalVariable, string>(ReferenceEqualityComparer.Instance);
        }

        public bool ReturnsLoan => GenericReadonlyLoan.ReturnsLoan(method);

        public bool Holds(Parameter parameter)
        {
            return method?.ParametersList.Contains(parameter) == true ? BorrowedCarrier.PassesLoan(parameter, method) : outer?.Holds(parameter) == true;
        }

        public void Dispose()
        {
            carrierScope = outer;
            borrowerAliases = outerAliases;
        }
    }

    private static string? BorrowedCarrierName(LocalVariable local)
    {
        return borrowerAliases?.GetValueOrDefault(local)
            ?? (local.Parameter is { } parameter && carrierScope?.Holds(parameter) == true ? LocalNames.Identifier(local) : null);
    }

    private static string? BorrowedCarrierRead(LocalReferenceExpression reference)
    {
        var local = reference.Local;
        return BorrowedCarrierName(local) is { } loan
            ? reference.IsNarrowed && BorrowedCarrier.Member(local.Type, reference.Type) is { } member
                ? $"{loan}.{member}" : $"{loan}.Value"
            : null;
    }

    private static string? BorrowedCarrierLocation(LocalReferenceExpression reference, bool readOnly)
    {
        return BorrowedCarrierName(reference.Local) is { } loan
            ? reference.IsNarrowed ? BorrowedCarrierRead(reference) : $"{loan}.{(readOnly ? "ReadonlyNative" : "Native")}"
            : null;
    }

    private static string? ForwardedBorrow(Expression argument)
    {
        return LocationOperand(argument) is LocalReferenceExpression { IsNarrowed: false } local
            ? BorrowedCarrierName(local.Local)
            : null;
    }

    private static void EmitGenericReadonlyLoan(Expression argument, IMistType target, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(SameLocationType(argument.Type, target) && ForwardedBorrow(argument) is { } loan)
        {
            writer.Append(BorrowedCarrier.Supports(argument.Type) ? $"{loan}.AsGenericLoan()" : loan);
            return;
        }

        if(SameLocationType(argument.Type, target) && ReturnedLoanCall(argument) is { } call)
        {
            EmitReturnedLoan(call, writer, diagnostics, argument);
            return;
        }

        writer.Append($"new {GenericReadonlyLoan.Type(target)}(in ");
        if(SameLocationType(argument.Type, target))
        {
            EmitLocation(argument, writer, diagnostics, readOnly: true);
        }
        else
        {
            EmitTemporaryLocation(argument, writer, diagnostics, target: target);
        }

        writer.Append(")");
    }

    private static void EmitBorrowedCarrier(Expression argument, IMistType target, bool readOnly,
        IReadOnlyList<Expression> arguments, int index, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(SameLocationType(argument.Type, target) && ForwardedBorrow(argument) is { } forwarded)
        {
            writer.Append(forwarded);
            return;
        }

        if(readOnly && SameLocationType(argument.Type, target) && ReturnedLoanCall(argument) is { } call)
        {
            writer.Append($"{BorrowedCarrier.Type(target, readOnly: true)}.FromGenericLoan(");
            EmitReturnedLoan(call, writer, diagnostics, argument);
            writer.Append(")");
            return;
        }

        var operand = argument is ImplicitConversionExpression { Operator: null } conversion ? conversion.Operand : argument;
        var source = LocationOperand(operand);
        if(ForwardedBorrow(source) is { } loan && EmitWidenedBorrow(argument, source.Type, target, loan, readOnly, writer, diagnostics))
        {
            return;
        }

        var member = BorrowedCarrier.Member(target, source.Type);
        writer.Append($"new {BorrowedCarrier.Type(target, readOnly)}({(readOnly ? "in" : "ref")} ");
        if(member is not null && !SpillsAsTemporary(source))
        {
            EmitLocation(source, writer, diagnostics, readOnly);
        }
        else if(!EmitHeldConversion(argument, target, writer, diagnostics))
        {
            using var throughBase = readOnly ? LocatingThroughBase(argument) : null;
            EmitLocation(argument, PlanArgument(arguments, index, target), writer, diagnostics, readOnly);
        }

        writer.Append(")");
    }

    private static bool EmitWidenedBorrow(Expression argument, IMistType source, IMistType target, string loan, bool readOnly,
        CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var members = BorrowedCarrier.WidenedMembers(source, target).ToArray();
        if(members.Length == 0)
        {
            return false;
        }

        var union = (UnionType)Requirement.Unrefined(TypeNameEmitter.Closed(source));
        var type = BorrowedCarrier.Type(target, readOnly);
        var parameter = readOnly ? "in" : "ref";
        writer.Append($"({loan}.Value switch {{ ");
        foreach(var member in members)
        {
            var test = UnionCarrierNames.TagTest(member, union);
            writer.Append($"{{ {test}: true }} => new {type}({parameter} {loan}.{BorrowedCarrier.Member(source, member)}), ");
        }

        writer.Append($"_ => new {type}({parameter} ");
        EmitTemporaryLocation(argument, writer, diagnostics, target: target);
        writer.Append(") })");
        return true;
    }
}