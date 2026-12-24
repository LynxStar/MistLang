using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// Which expressions C# types <c>dynamic</c>: one whose own type is spelled so, and one computed from such a value, whatever
/// type Mist gives it. C# binds the operation holding one at run time, and the emitter has to restore what that costs it.
/// </summary>
internal static class DynamicOperands
{
    public static bool Is(Expression expression)
    {
        return Spells(expression.Type) || Reshapes(expression) || expression switch
        {
            MemberAccessExpression access => Is(access.Receiver),
            ExtensionPropertyAccessExpression access => Is(access.Receiver),
            IndexExpression index => Is(index.Receiver) || Is(index.Index),
            InvocationExpression call => !NamesReceiver(call) && (ExtendedNamed(call) is { } named ? Is(named) : Dispatches(call)),
            BinaryExpression { OperatorKind: BinaryOperatorKind.LogicalAnd or BinaryOperatorKind.LogicalOr } => false,
            BinaryExpression binary => Is(binary.Left) || Is(binary.Right),
            UnaryExpression unary => Is(unary.Operand),
            CoalesceExpression coalesce => Is(coalesce.Left) || Is(coalesce.Right),
            SwitchExpression selection => selection.Arms.Any(arm => Is(arm.Result)),
            AsyncExpression awaited => Is(awaited.Operand),
            ImplicitConversionExpression conversion => Is(conversion.Operand),
            ResultIdentityExpression identity => Is(identity.Operand),
            CloneExpression clone => Is(clone.Source),
            FunctionReferenceExpression { Receiver: { } view, Method.Modifiers.IsStatic: false } => Spells(view.Type),
            _ => false,
        };
    }

    private static bool Reshapes(Expression expression)
    {
        return BaseMembers.Of(expression) is { } reach && SlotBases.Erases(reach.Closing) && BaseMembers.Owner(reach) is null && TypeNameEmitter.IsReshaped(expression.Type);
    }

    public static bool Dispatches(InvocationExpression call)
    {
        return Is(call.Receiver) || call.Arguments.Any(Is);
    }

    public static IMistType? ExtendedAs(Method? method, Expression receiver)
    {
        return method is { ClrReceiver.IsRef: false } && Is(receiver) && !Spells(receiver.Type) ? receiver.Type : null;
    }

    /// <summary>
    /// Whether a .NET method called in a copy names the class of a receiver spelled <c>dynamic</c>, which is the class a creation
    /// over the parameter makes there. C# finds no extension method on <c>dynamic</c> and gives a lambda handed to it no type.
    /// </summary>
    public static bool NamesReceiver(InvocationExpression call)
    {
        return call is { Receiver: MemberAccessExpression { Receiver.Type: { } viewed and not TypeParameter }, Method: { ClrReceiver: null or { IsRef: false }, Modifiers: { IsRef: false } and ({ IsClrProjected: true } or { IsIntrinsic: true }) } }
            && call.Arguments.Any(OverloadPinning.LacksType) && TypeParameterReach.Carried(viewed).Count > 0 && Spells(viewed);
    }

    private static Expression? ExtendedNamed(InvocationExpression call)
    {
        return call is { Method.ClrReceiver: not null, Receiver: MemberAccessExpression { Receiver: var extended } } && IsNamedClosing(extended) ? extended : null;
    }

    public static bool NamesArgument(Expression argument, Expression? receiver)
    {
        return argument.Type is not TypeParameter && TypeParameterReach.Carried(argument.Type).Count > 0 && Spells(argument.Type) && IsNamedClosing(receiver);
    }

    public static bool IsNamedClosing(Expression? expression)
    {
        return expression is LocalReferenceExpression held ? LocalNames.TakesInitializerType(held.Local)
            : expression is InvocationExpression call && (NamesReceiver(call) || (call.Receiver is MemberAccessExpression access && IsNamedClosing(access.Receiver)));
    }

    public static bool Spells(IMistType type)
    {
        using var quiet = EmissionDiagnostics.Enter(new DiagnosticBag());
        return TypeNameEmitter.Emit(type).TrimEnd('?') == TypeNameEmitter.Dynamic;
    }

    public static bool NamesOwner(IMistType declared)
    {
        return TypeParameterReach.Carried(declared).Any(parameter => TypeParameterReach.Source(parameter).DeclaringMethod is null);
    }

    public static bool TakesNominal(IMistType declared)
    {
        using var open = TypeNameEmitter.Unsubstituted();
        return NamesOwner(declared) && !Spells(declared);
    }

    public static bool Respells(IMistType type)
    {
        return Respells(type, TypeNameEmitter.EmitNominal);
    }

    public static bool Respells(IMistType declared, IMistType closed)
    {
        return Respells(closed, type => TypeNameEmitter.EmitDeclared(declared, type));
    }

    private static bool Respells(IMistType type, Func<IMistType, string> spell)
    {
        using var quiet = EmissionDiagnostics.Enter(new DiagnosticBag());
        return rooted(TypeNameEmitter.Emit(type)) != rooted(spell(type));

        static string rooted(string spelled)
        {
            return spelled.Replace(TypeNameEmitter.Dynamic, "object", StringComparison.Ordinal);
        }
    }

    public static string? StaticType(Expression argument, Parameter parameter, IMistType? closed, Method? callee)
    {
        if(!Is(argument) || TakesLocation(parameter, callee, closed))
        {
            return null;
        }

        return closed is not null && (TakesNominalClosing(parameter, callee) || (Spells(closed) && ClosesParameter(parameter.Type))) ? TypeNameEmitter.EmitNominal(closed) : StaticType(closed ?? parameter.Type);
    }

    public static string? StaticType(Expression receiver, IMistType extended)
    {
        return Is(receiver) ? StaticType(extended) : null;
    }

    /// <summary>
    /// The type an argument is written in where a copy made for a view spells <c>dynamic</c> what the one generic gives a type.
    /// The copy is made only where an object picks the overload its type would, but <c>null</c> has no class for the runtime binder to pick by.
    /// </summary>
    public static string? TypeInGeneric(Expression argument, Parameter parameter, IMistType? closed, Method? callee)
    {
        if(!UnionSpecialization.IsRespelledForView(argument) || Unconverted(argument).Type is UnknownType)
        {
            return null;
        }

        var target = BodyEmitter.Unaliased(TypeNameEmitter.Closed(closed ?? parameter.Type));
        var isNamed = Spells(target)
            ? TypeParameterReach.Carried(parameter.Type).Count == 0 || (callee?.DeclaringType is { } declaring && UnionSpecialization.Specializes(declaring))
            : !Respells(target);
        return HoldsNull(target) && isNamed && !TakesLocation(parameter, callee, closed) ? StaticType(target) : null;
    }

    public static string? TypeInGeneric(Expression value)
    {
        return UnionSpecialization.IsRespelledForView(value) && !OptionalUnion.IsVoid(value.Type) && HoldsNull(value.Type) && !Spells(value.Type) && !Respells(value.Type)
            ? TypeNameEmitter.Emit(value.Type) : null;
    }

    private static bool HoldsNull(IMistType type)
    {
        var closed = BodyEmitter.Unaliased(TypeNameEmitter.Closed(type));
        return OptionalUnion.IsOptional(closed) || !EmittedType.IsValue(closed);
    }

    private static Expression Unconverted(Expression value)
    {
        return value is ImplicitConversionExpression { Operator: null } conversion ? Unconverted(conversion.Operand) : value;
    }

    /// <summary>
    /// The lambdas a constructor of a generic emitted once is handed that spell a parameter <c>dynamic</c>, where C# asks a lambda for the delegate's own types.
    /// </summary>
    public static IEnumerable<LambdaExpression> NominalLambdas(Expression argument, IMistType? declared)
    {
        var written = declared is null ? null : UnionSpecialization.Present(declared);
        return Operands.Selected(argument).SelectMany(each => each switch
        {
            LambdaExpression { UnionCarrierDelegateType: null, Type: IFunctionType function } lambda when !DelegateShape.UsesReferences(function)
                && function.ParameterTypes.Index().Any(taken => written is IFunctionType slot && slot.ParameterTypes.Count == function.ParameterTypes.Count
                    ? Respells(slot.ParameterTypes[taken.Index], taken.Item) : Respells(taken.Item)) => [lambda],
            TupleLiteralExpression tuple => tuple.Elements.Index().SelectMany(element
                => NominalLambdas(element.Item, written is ITupleType slot && slot.ElementTypes.Count == tuple.Elements.Count ? slot.ElementTypes[element.Index] : null)),
            _ => Enumerable.Empty<LambdaExpression>(),
        });
    }

    private static bool TakesLocation(Parameter parameter, Method? callee, IMistType? closed)
    {
        return ArgumentKeywords.Prefix(parameter, callee, closed).Length > 0
            || BorrowedCarrier.PassesLoan(parameter, callee, closed) || AsyncLentLocations.TakesCell(callee, parameter);
    }

    public static bool TakesNominalClosing(Parameter parameter, Method? callee)
    {
        return callee is Constructor { DeclaringType: { } declaring } && !UnionSpecialization.Specializes(declaring) && !UnionSpecialization.Opens(declaring)
            && TypeParameterReach.Carried(parameter.Type).Count > 0;
    }

    public static bool TakesInheritedClosing(Parameter parameter, Method? callee, Expression? receiver)
    {
        return callee is { DeclaringType: { } declaring, ReceiverBlock: null } and not Constructor && !UnionSpecialization.Specializes(declaring)
            && NamesOwner(parameter.Type)
            && (receiver is null || !Is(receiver));
    }

    private static bool ClosesParameter(IMistType declared)
    {
        return (OptionalUnion.InnerType(declared) ?? declared) is ConstructedType closing && !Spells(closing) && TypeParameterReach.Carried(closing).Count > 0;
    }

    public static string Forwarded(Parameter parameter, Method method)
    {
        var name = ArgumentKeywords.Prefix(parameter, method) + IdentifierSpelling.Of(parameter.Name);
        return Spells(parameter.Type) && !TakesLocation(parameter, method, closed: null) ? $"({StaticType(parameter.Type)}){name}" : name;
    }

    private static string StaticType(IMistType type)
    {
        return Spells(type) ? "object" : TypeNameEmitter.Emit(type);
    }
}