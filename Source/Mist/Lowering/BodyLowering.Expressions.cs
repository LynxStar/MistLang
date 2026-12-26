using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Lowering;

internal sealed partial class BodyLowering
{
    /// <summary>
    /// An operand holding the expression's value. Whatever the expression had to run has been emitted.
    /// </summary>
    private Operand Value(Expression expression)
    {
        return Hold(Lower(expression));
    }

    /// <summary>
    /// The operation that yields the expression's value as its slot's type, with the conversion written out when the
    /// two types differ.
    /// </summary>
    private Operation Entering(Expression expression, IMistType slot)
    {
        var operation = Lower(expression);
        var type = TypeOf(expression);
        if(Same(type, slot))
        {
            return operation;
        }

        if(Route(type, slot) is not { } route)
        {
            _ = Unclassed($"conversion: {Describe(type)} to {Describe(slot)}", slot, expression, type, slot);
            return operation;
        }

        return new Convert(expression, route[^1].Kind, Along(route[..^1], Hold(operation), expression), slot);
    }

    private Operand Converted(Operand value, IMistType from, IMistType to, object? origin)
    {
        if(Same(from, to))
        {
            return value;
        }

        if(Route(from, to) is not { } route)
        {
            return Unclassed($"conversion: {Describe(from)} to {Describe(to)}", to, origin, from, to);
        }

        return Along(route, value, origin);
    }

    /// <summary>
    /// Which lossless conversion takes a value of one type to a slot of another, by Mist's rules alone.
    /// </summary>
    private ConvertKind? Conversion(IMistType from, IMistType to)
    {
        var source = TypeClasses.Unaliased(from);
        var target = TypeClasses.Unaliased(to);
        if(Same(source, target))
        {
            return ConvertKind.Retype;
        }

        if(TypeClasses.IsNumber(source) && TypeClasses.IsNumber(target)
            && source is MemberType narrow && target is MemberType wide && ConversionRelation.WidensNumerically(narrow.FullyQualifiedName, wide.FullyQualifiedName))
        {
            return ConvertKind.Widen;
        }

        if(target is UnknownType && ClassOf(source) is TypeClass.Primitive or TypeClass.Reference)
        {
            return ConvertKind.Upcast;
        }

        if(source is ClassType && target is ClassType or AbstractType && ClassOf(target) == TypeClass.Reference
            && ConversionRelation.Inherits(source, target))
        {
            return ConvertKind.Upcast;
        }

        return null;
    }

    private string Describe(IMistType type)
    {
        return TypeClasses.Unaliased(type) switch
        {
            RefinedType => "refined",
            UnionType union => OptionalUnion.InnerType(union) is null ? "union" : "optional",
            ITupleType => "tuple",
            FunctionType => "function",
            TypeParameter => "type parameter",
            UnknownType => "unknown",
            QualifiedType => "ownership-qualified",
            ConstructedType { Definition: var definition } constructed => TypeClasses.Of(constructed, facts.Clones, owned: true, facts.Copied).Refusal is null
                ? $"closed {Describe(definition)}" : "constructed generic",
            EnumType => "enum",
            Newtype => "newtype",
            AbstractType => "abstract",
            StructType => TypeClasses.IsPrimitive(type) ? "primitive" : "struct",
            ClassType => TypeClasses.IsPrimitive(type) ? "primitive" : "class",
            var other => other.GetType().Name,
        };
    }

    private Operation Lower(Expression expression)
    {
        var type = TypeOf(expression);
        if(!OptionalUnionIsUnit(type))
        {
            _ = Supported(type, "value");
            if(Owned(type) && !(expression is LocalReferenceExpression or ThisExpression || ReferenceEquals(expression, moved)))
            {
                // Nothing here says who would release it.
                Refuse("release: an owned value that is neither a local, an initializer nor a result");
            }
        }

        switch(expression)
        {
            case LiteralExpression { Value: not null } literal:
                return new Copy(literal, new Constant(literal, literal.Value, type));

            case LocalReferenceExpression { IsNarrowed: true } narrowed:
                return LowerNarrowed(narrowed);

            case LocalReferenceExpression local:
                return new Copy(local, new LocalValue(local, LocalOf(local.Local)));

            case VoidLiteralExpression { Reading: VoidReading.Absence } when ClassOf(type) == TypeClass.Optional:
                return new Copy(expression, new Constant(expression, null, type, ConstantKind.Absent));

            case VoidLiteralExpression { Reading: VoidReading.Singleton } when OptionalUnionIsUnit(type):
                return new Copy(expression, new Constant(expression, null, type, ConstantKind.Unit));

            case VoidLiteralExpression { Reading: VoidReading.Absence }:
                return new Copy(expression, Unclassed("absence: in a union wider than an optional", type, expression, type));

            case CoalesceExpression coalesce:
                return LowerCoalesce(coalesce);

            case MemberAccessExpression { IsConditional: true } conditional:
                return LowerConditionalRead(conditional);

            case InvocationExpression { Receiver: MemberAccessExpression { IsConditional: true } } conditional:
                return LowerConditionalCall(conditional);

            case ThisExpression when self is not null:
                return new Copy(expression, new LocalValue(expression, self));

            case TypeReferenceExpression { ReferencedType: TypeParameter { IsDependent: true, IsPack: false } slot }
                when facts.Closing.Apply(slot, interner: null) is LiftedType { Value: long or ulong or bool or char } closed && TypeClasses.IsPrimitive(closed.Type):
                Decide("value: a value parameter read as the constant these type arguments give it");
                return new Copy(expression, new Constant(expression, closed.Value, closed.Type));

            case FieldReferenceExpression or PropertyReferenceExpression or MemberAccessExpression when PlaceOf(expression) is { } place:
                return new Read(expression, place);

            case PropertyReferenceExpression or MemberAccessExpression when Getter(expression) is var (property, receiver):
                return LowerGetter(expression, property, receiver);

            case UnaryExpression unary:
                return LowerUnary(unary);

            case BinaryExpression binary:
                return LowerBinary(binary);

            case AssignmentExpression assignment:
                return LowerAssignment(assignment);

            case CompoundAssignmentExpression compound:
                return LowerCompound(compound);

            case InvocationExpression invocation:
                return LowerInvocation(invocation);

            case NewExpression creation:
                return LowerNew(creation);

            case InterpolatedStringExpression interpolated:
                return LowerInterpolation(interpolated);

            case ImplicitConversionExpression { Operator: null, AmbiguousOperators.Count: 0 } widened:
                return Entering(widened.Operand, type);

            case CastExpression { Operator: null, IsConditional: false, Captures.Count: 0, AmbiguousOperators.Count: 0 } cast
                when TypeClasses.IsNumber(TypeOf(cast.Operand)) && TypeClasses.IsNumber(type) && Same(type, Close(cast.TargetType)):
                return Same(TypeOf(cast.Operand), type)
                    ? Lower(cast.Operand)
                    : new Convert(cast, ConvertKind.Number, Value(cast.Operand), type);

            case IsPatternExpression test when facts.Milestone >= 2:
                return LowerIsPattern(test);

            case SwitchExpression selection when facts.Milestone >= 2:
                return LowerSwitch(selection);

            case MemberAccessExpression access:
                return new Copy(access, Refused(DescribeAccess(access), type, access));

            default:
                return new Copy(expression, Refused($"expression: {expression.GetType().Name}", type, expression));
        }
    }

    private static string DescribeAccess(MemberAccessExpression access)
    {
        return access switch
        {
            { IsConditional: true } => "access: conditional",
            { Captures.Count: > 0 } => "access: dependent captures",
            { Member: EnumMemberResult } => "access: enum member",
            { Member: PropertyResult } => "access: property with accessor bodies or on an abstract",
            { Member: FieldResult } => "access: field outside the supported places",
            _ => $"access: {access.Member?.GetType().Name ?? "unresolved member"}",
        };
    }

    private static bool BuiltIn(Operator? declared)
    {
        return declared is null or { IsSupplied: true };
    }

    private Operation LowerUnary(UnaryExpression unary)
    {
        if(!BuiltIn(unary.Operator) || unary.AmbiguousOperators.Count > 0)
        {
            return new Copy(unary, Refused("operator: declared operator", TypeOf(unary), unary));
        }

        if(unary.OperatorKind is not (UnaryOperatorKind.Negate or UnaryOperatorKind.LogicalNot) || !TypeClasses.IsPrimitive(TypeOf(unary.Operand)))
        {
            return new Copy(unary, Refused($"operator: unary {unary.OperatorKind}", TypeOf(unary), unary));
        }

        return new UnaryOperation(unary, unary.OperatorKind, Value(unary.Operand), TypeOf(unary));
    }

    private Operation LowerBinary(BinaryExpression binary)
    {
        var type = TypeOf(binary);
        if(!BuiltIn(binary.Operator) || binary.AmbiguousOperators.Count > 0)
        {
            return new Copy(binary, Refused("operator: declared operator", type, binary));
        }

        if(!TypeClasses.IsPrimitive(TypeOf(binary.Left)) || !TypeClasses.IsPrimitive(TypeOf(binary.Right)))
        {
            return new Copy(binary, Refused("operator: built-in operator over a non-primitive", type, binary));
        }

        switch(binary.OperatorKind)
        {
            case BinaryOperatorKind.LogicalAnd or BinaryOperatorKind.LogicalOr:
                return LowerShortCircuit(binary);

            case BinaryOperatorKind.BitwiseAnd or BinaryOperatorKind.BitwiseOr or BinaryOperatorKind.ExclusiveOr
                or BinaryOperatorKind.LeftShift or BinaryOperatorKind.RightShift or BinaryOperatorKind.SetFlags:
                return new Copy(binary, Refused("operator: bitwise", type, binary));
        }

        var joins = TypeClasses.Is(type, WellKnownTypes.String)
            && binary.OperatorKind is BinaryOperatorKind.Add or BinaryOperatorKind.Concatenate;
        var evaluated = new List<Evaluated>(2);
        foreach(var (operand, index) in new[] { (binary.Left, 0), (binary.Right, 1) })
        {
            var value = Value(operand);
            if(joins)
            {
                value = Text(value, operand, type);
            }
            else if(binary.ParameterTypes?.ElementAtOrDefault(index) is { } parameter)
            {
                value = Converted(value, TypeOf(operand), Close(parameter), operand);
            }

            evaluated.Add(Mark(value));
        }

        var operands = Settle(evaluated);
        return new BinaryOperation(binary, joins ? BinaryOperatorKind.Concatenate : binary.OperatorKind, operands[0], operands[1], type);
    }

    /// <summary>
    /// <c>a and b</c> and <c>a or b</c> run their right side only when the left did not decide. That is a branch, with
    /// the answer in a temporary each arm assigns once.
    /// </summary>
    private Operation LowerShortCircuit(BinaryExpression binary)
    {
        var result = Temporary(TypeOf(binary), binary);
        Emit(new Declare(binary, result, null));
        var left = Value(binary.Left);
        var conjunction = binary.OperatorKind == BinaryOperatorKind.LogicalAnd;
        var decided = Scope(binary, () => Emit(new Store(binary, new LocalPlace(binary, result), new Constant(binary, !conjunction, result.Type))));
        var undecided = Scope(binary.Right, () =>
        {
            var right = Value(binary.Right);
            Emit(new Store(binary, new LocalPlace(binary, result), right));
        });
        Emit(new Branch(binary, left, conjunction ? undecided : decided, conjunction ? decided : undecided));
        return new Copy(binary, new LocalValue(binary, result));
    }

    private Operand Text(Operand value, Expression origin, IMistType text)
    {
        if(Opens(value) is { } payload)
        {
            return TextOfOptional(value, payload, origin, text);
        }

        return TypeClasses.Is(TypeOf(origin), WellKnownTypes.String) || value is Constant { Kind: ConstantKind.SourceText }
            ? value
            : Hold(new Convert(origin, ConvertKind.Text, value, text));
    }

    /// <summary>
    /// An interpolation is its parts joined left to right, each hole first turned into the text it shows.
    /// </summary>
    private Operation LowerInterpolation(InterpolatedStringExpression interpolated)
    {
        var type = TypeOf(interpolated);
        var evaluated = new List<Evaluated>();
        foreach(var part in interpolated.Parts)
        {
            evaluated.Add(Mark(part switch
            {
                InterpolatedStringText text => new Constant(interpolated, text.Text, type, ConstantKind.SourceText),
                InterpolatedStringHole hole => Text(Value(hole.Expression), hole.Expression, type),
                _ => Refused("interpolation: unknown part", type, interpolated),
            }));
        }

        Operand? joined = null;
        foreach(var next in Settle(evaluated))
        {
            joined = joined is null
                ? next
                : Hold(new BinaryOperation(interpolated, BinaryOperatorKind.Concatenate, joined, next, type));
        }

        return new Copy(interpolated, joined ?? new Constant(interpolated, "", type, ConstantKind.SourceText));
    }
}