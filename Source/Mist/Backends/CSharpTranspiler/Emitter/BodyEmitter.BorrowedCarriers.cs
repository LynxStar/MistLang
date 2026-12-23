using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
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

    [ThreadStatic]
    private static Dictionary<LocalVariable, string>? asyncOptionalAliases;

    internal static IDisposable EnterBorrowedCarriers(Method? method)
    {
        return new BorrowedCarrierScope(method);
    }

    private sealed class BorrowedCarrierScope : IDisposable
    {
        private readonly BorrowedCarrierScope? outer = carrierScope;
        private readonly Dictionary<LocalVariable, string>? outerAliases = borrowerAliases;
        private readonly Dictionary<LocalVariable, string>? outerAsyncOptionals = asyncOptionalAliases;
        private readonly Method? method;

        public BorrowedCarrierScope(Method? method)
        {
            this.method = method;
            carrierScope = this;
            borrowerAliases ??= new Dictionary<LocalVariable, string>(ReferenceEqualityComparer.Instance);
            asyncOptionalAliases ??= new Dictionary<LocalVariable, string>(ReferenceEqualityComparer.Instance);
        }

        public bool ReturnsReadonlyReference => method?.Modifiers.ReturnsReadonlyRef == true;

        public bool ReturnsLoan => GenericReadonlyLoan.ReturnsLoan(method);

        public bool Holds(Parameter parameter)
        {
            return method?.ParametersList.Contains(parameter) == true ? BorrowedCarrier.PassesLoan(parameter, method) : outer?.Holds(parameter) == true;
        }

        public AsyncLoanProjection? AsyncProjection(Parameter parameter)
        {
            return method?.ParametersList.Contains(parameter) == true ? AsyncLoanProjection.Of(method, parameter) : outer?.AsyncProjection(parameter);
        }

        public void Dispose()
        {
            carrierScope = outer;
            borrowerAliases = outerAliases;
            asyncOptionalAliases = outerAsyncOptionals;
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
            : UnitHoisting.BorrowOf(argument) ?? UnitHoisting.BorrowOf(LocationOperand(argument));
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
        if(LocationOperand(argument) is LocalReferenceExpression { IsNarrowed: false } local
            && SameLocationType(argument.Type, target) && AsyncOptionalLoanName(local.Local) is { } optional)
        {
            writer.Append(StackOptionalLoan(optional, target, readOnly));
            return;
        }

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

        if(HasLenderSelection(argument)
            && !arguments.Skip(index + 1).Any(ContainsAwait) && !ContainsAwait(argument)
            && PlanLender(argument, stack: true) is { } plan)
        {
            if(OptionalUnion.InnerType(TypeNameEmitter.Closed(target)) is { } payload && AcceptsOptionalLender(plan, payload))
            {
                EmitStackOptionalLocation(plan, target, readOnly, writer, diagnostics);
                return;
            }

            if(SelectedUnionCarrier(argument, target) is { } union && AcceptsStackUnionLoan(plan, union))
            {
                new UnionBorrow(union, readOnly, deferred: false, writer, diagnostics).Emit(plan);
                return;
            }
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

    /// <summary>
    /// A managed reference has one type, so a selection whose leaves are stored as another type than its own can be
    /// lent only by a carrier that each leaf fills.
    /// </summary>
    internal static bool SelectsOtherTypes(Expression selection, IMistType type)
    {
        return LocationOperand(selection) switch
        {
            SwitchExpression choice => PackTuplePatterns.Reached(choice.Arms).Any(arm => SelectsOtherTypes(arm.Result, type)),
            CoalesceExpression coalesce => SelectsOtherTypes(coalesce.Right, type) || (!SameLocationType(coalesce.Left.Type, type)
                && (OptionalUnion.InnerType(TypeNameEmitter.Closed(coalesce.Left.Type)) is not { } present || !SameLocationType(present, type))),
            var leaf => !SameLocationType(leaf.Type, type),
        };
    }

    internal static string StackOptionalLoan(string optional, IMistType target, bool readOnly)
    {
        var carrier = BorrowedCarrier.Type(target, readOnly);
        var direction = readOnly ? "in" : "ref";
        return $"({optional}.IsStandalone ? new {carrier}({direction} {optional}.Member) : new {carrier}({direction} {optional}.Native))";
    }

    private static bool EmitWidenedBorrow(Expression argument, IMistType source, IMistType target, string loan, bool readOnly,
        CSharpWriter writer, DiagnosticBag diagnostics)
    {
        return EmitWidenedBorrow(source, target, loan, readOnly, writer,
            () => EmitTemporaryLocation(argument, writer, diagnostics, target: target));
    }

    private static bool EmitWidenedBorrow(IMistType source, IMistType target, string loan, bool readOnly, CSharpWriter writer, Action emitFallback)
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
        emitFallback();
        writer.Append(") })");
        return true;
    }
}