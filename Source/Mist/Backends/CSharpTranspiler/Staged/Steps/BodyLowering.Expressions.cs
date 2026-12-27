using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.ProgramModel;
using Convert = Mist.Backends.CSharpTranspiler.Staged.Data.Convert;

namespace Mist.Backends.CSharpTranspiler.Staged.Steps;

internal sealed partial class BodyLowering
{
    private Operand Value(Expression expression)
    {
        return Hold(Lower(expression));
    }

    private Operation Entering(Expression expression, IMistType slot)
    {
        var operation = Lower(expression);
        var type = TypeOf(expression);
        if(Same(type, slot))
        {
            return operation;
        }

        if(expression is LiteralExpression or UnaryExpression { OperatorKind: UnaryOperatorKind.Negate, Operand: LiteralExpression }
            && TypeClasses.IsInteger(type) && TypeClasses.IsInteger(slot))
        {
            return new Convert(expression, ConvertKind.Number, Hold(operation), slot);
        }

        if(Route(type, slot) is not { } route)
        {
            throw new UnsupportedConstructException($"conversion: {Describe(type)} to {Describe(slot)}");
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
            throw new UnsupportedConstructException($"conversion: {Describe(from)} to {Describe(to)}");
        }

        return Along(route, value, origin);
    }

    private ConvertKind? Conversion(IMistType from, IMistType to)
    {
        var source = TypeClasses.Unaliased(from);
        var target = TypeClasses.Unaliased(to);
        if(Same(source, target) || (TypeClasses.ArrayElement(source) is { } fromElement
            && TypeClasses.ArrayElement(target) is { } toElement && Same(fromElement, toElement)))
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

        if(TypeClasses.Declaration(source) is MemberType && TypeClasses.Declaration(target) is MemberType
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
            ConstructedType { Definition: var definition } constructed => TypeClasses.Of(constructed, facts.Clones, owned: true).Refusal is null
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
        return refusals is null ? LowerValue(expression) : InspectExpression(expression);
    }

    private Operation LowerValue(Expression expression)
    {
        var type = TypeOf(expression);
        if(!OptionalUnionIsUnit(type))
        {
            _ = Supported(type, "value");
        }

        var operation = LowerOperation(expression, type);
        return AfterEvaluation(expression, operation);
    }

    private Operation LowerOperation(Expression expression, IMistType type)
    {
        return expression switch
        {
            LiteralExpression { Value: not null } literal => new Copy(literal, new Constant(literal, literal.Value, type)),
            LocalReferenceExpression { IsNarrowed: true } narrowed => LowerNarrowed(narrowed),
            LocalReferenceExpression local => new Copy(local, new LocalValue(local, LocalOf(local.Local))),
            VoidLiteralExpression { Reading: VoidReading.Absence } when ClassOf(type) == TypeClass.Optional =>
                new Copy(expression, new Constant(expression, null, type, ConstantKind.Absent)),
            VoidLiteralExpression { Reading: VoidReading.Singleton } when OptionalUnionIsUnit(type) =>
                new Copy(expression, new Constant(expression, null, type, ConstantKind.Unit)),
            VoidLiteralExpression { Reading: VoidReading.Absence } =>
                throw new UnsupportedConstructException("absence: in a union wider than an optional"),
            CoalesceExpression coalesce => LowerCoalesce(coalesce),
            MemberAccessExpression { IsConditional: true } conditional => LowerConditionalRead(conditional),
            InvocationExpression { Receiver: MemberAccessExpression { IsConditional: true } } conditional => LowerConditionalCall(conditional),
            ThisExpression when self is not null => new Copy(expression, new LocalValue(expression, self)),
            TypeReferenceExpression { ReferencedType: TypeParameter { IsDependent: true, IsPack: false } slot } =>
                ReadParameter(expression, slot),
            MemberAccessExpression { IsConditional: false, Member: TypeResult found } access
                when(found.Slot ?? found.Type) is TypeParameter { IsDependent: true } slot =>
                ReadSlot(access, Value(access.Receiver), slot),
            MemberAccessExpression { MemberName: "Length" } length when TypeClasses.ArrayElement(TypeOf(length.Receiver)) is not null =>
                new ArrayLength(length, Value(length.Receiver), type),
            MemberAccessExpression access when ResultTypes.IsPayload(access.Member) =>
                new Convert(access, ConvertKind.ResultValue, Value(access.Receiver), type),
            MemberAccessExpression access when ResultTypes.IsTag(access.Member) =>
                new Convert(access, ConvertKind.ResultTag, Value(access.Receiver), type),
            FieldReferenceExpression or PropertyReferenceExpression or MemberAccessExpression when PlaceOf(expression) is { } place =>
                new Read(expression, place),
            PropertyReferenceExpression or MemberAccessExpression when Getter(expression) is var (property, receiver) =>
                LowerGetter(expression, property, receiver),
            UnaryExpression unary => LowerUnary(unary),
            BinaryExpression binary => LowerBinary(binary),
            ReplaceExpression replace => LowerReplace(replace),
            AssignmentExpression assignment => LowerAssignment(assignment),
            CompoundAssignmentExpression compound => LowerCompound(compound),
            InvocationExpression invocation => LowerInvocation(invocation),
            FunctionReferenceExpression { Method.Modifiers.IsStatic: true } reference => LowerReference(reference),
            FunctionReferenceExpression group => LowerGroup(group),
            StackallocExpression { Captures.Count: 0 } stack when TypeClasses.SpanElement(type) is { } element =>
                new AllocateArray(stack, element, Value(stack.Size), type) { OnStack = true },
            TupleLiteralExpression { UnionEntry: null } tuple when type is ITupleType shape => LowerTuple(tuple, shape),
            LambdaExpression lambda => LowerLambda(lambda),
            AsyncExpression started => LowerAsync(started),
            ArrayCreationExpression array when TypeClasses.ArrayElement(type) is { } element && (array.Captures.Count == 0
                || (array.Captures is [var length] && ReferenceEquals(length.Initializer, array.Size))) =>
                new AllocateArray(array, element, Value(array.Size), type),
            ArrayLiteralExpression literal when TypeClasses.ArrayElement(type) is { } element => LowerArray(literal, type, element),
            DefaultExpression initial when ClassOf(type) == TypeClass.Optional =>
                new Copy(initial, new Constant(initial, null, type, ConstantKind.Absent)),
            DefaultExpression initial when type is ConstructedType { Definition: StructType } && ValueClosings.Fields(type).Any() =>
                InitializeSlots(initial, new StorageDefault(initial, type)),
            IndexExpression index when PlaceOf(index) is { } elementPlace => new Read(index, elementPlace),
            IndexExpression { Indexer: { } getter, FromEnd: null, Slice: null, Captures.Count: 0 } index =>
                Indexed(index, getter, Snapshot(Value(index.Receiver)), Value(index.Index), type),
            DefaultExpression { Captures.Count: 0 } initial when ClassOf(type) == TypeClass.Reference
                && TypeClasses.Declaration(type) is ClassType { IsSupplied: false } declared
                && !declared.ConstructorsList.Exists(constructor => !constructor.Modifiers.IsStatic) => new Construct(initial, type, null, []),
            NewExpression creation => LowerNew(creation),
            InterpolatedStringExpression interpolated => LowerInterpolation(interpolated),
            CastExpression { Operator: { } op, ParameterType: { } slot, IsConditional: false, Captures.Count: 0 } cast =>
                ConversionCall(cast, cast.Operand, op, slot, cast.OperatorClosing),
            ImplicitConversionExpression { Operator: { } op, ParameterType: { } slot } conversion =>
                ConversionCall(conversion, conversion.Operand, op, slot, conversion.OperatorClosing),
            ImplicitConversionExpression { Operator: null, AmbiguousOperators.Count: 0 } widened => Entering(widened.Operand, type),
            CastExpression { Operator: null, IsConditional: false, Captures.Count: 0, AmbiguousOperators.Count: 0 } cast
                when TypeClasses.IsNumber(TypeOf(cast.Operand)) && TypeClasses.IsNumber(type) && Same(type, Close(cast.TargetType)) =>
                Same(TypeOf(cast.Operand), type)
                    ? Lower(cast.Operand)
                    : new Convert(cast, ConvertKind.Number, Value(cast.Operand), type),
            IsPatternExpression test => LowerIsPattern(test),
            SwitchExpression selection => LowerSwitch(selection),
            MemberAccessExpression access => throw new UnsupportedConstructException(DescribeAccess(access)),
            _ => throw new UnsupportedConstructException($"expression: {expression.GetType().Name}"),
        };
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
            throw new UnsupportedConstructException("operator: declared operator");
        }

        if(unary.OperatorKind is not (UnaryOperatorKind.Negate or UnaryOperatorKind.LogicalNot) || !TypeClasses.IsPrimitive(TypeOf(unary.Operand)))
        {
            throw new UnsupportedConstructException($"operator: unary {unary.OperatorKind}");
        }

        return new UnaryOperation(unary, unary.OperatorKind, Value(unary.Operand), TypeOf(unary));
    }

    private Operation LowerBinary(BinaryExpression binary)
    {
        var type = TypeOf(binary);
        if(binary is { Operator: { IsSupplied: false, Modifiers.IsStatic: true, DeclaringType: ConcreteType owner } op, AmbiguousOperators.Count: 0 })
        {
            var holder = binary.OperatorClosing.EnclosingInstantiation(owner, interner: null);
            var key = new MethodKey(op, holder is null ? owner : Close(holder), []);
            var arguments = new List<Operand>();
            LowerArguments([binary.Left, binary.Right], op.ParametersList, binary.ParameterTypes, [], arguments, Parameterized(op));
            return new Call(binary, key, null, Passed(arguments, 0, op.ParametersList, binary.ParameterTypes), type);
        }

        if(!BuiltIn(binary.Operator) || binary.AmbiguousOperators.Count > 0)
        {
            throw new UnsupportedConstructException("operator: declared operator");
        }

        var joins = TypeClasses.Is(type, WellKnownTypes.String)
            && binary.OperatorKind is BinaryOperatorKind.Add or BinaryOperatorKind.Concatenate;
        if(!joins && (!TypeClasses.IsPrimitive(TypeOf(binary.Left)) || !TypeClasses.IsPrimitive(TypeOf(binary.Right))))
        {
            throw new UnsupportedConstructException("operator: built-in operator over a non-primitive");
        }

        switch(binary.OperatorKind)
        {
            case BinaryOperatorKind.LogicalAnd or BinaryOperatorKind.LogicalOr:
                return LowerShortCircuit(binary);

            case BinaryOperatorKind.BitwiseAnd or BinaryOperatorKind.BitwiseOr or BinaryOperatorKind.ExclusiveOr
                or BinaryOperatorKind.LeftShift or BinaryOperatorKind.RightShift or BinaryOperatorKind.SetFlags:
                throw new UnsupportedConstructException("operator: bitwise");
        }

        var evaluated = new List<Operand>(2);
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

            evaluated.Add(Snapshot(value));
        }

        return new BinaryOperation(binary, joins ? BinaryOperatorKind.Concatenate : binary.OperatorKind, evaluated[0], evaluated[1], type);
    }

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

    private Operation LowerInterpolation(InterpolatedStringExpression interpolated)
    {
        var type = TypeOf(interpolated);
        var evaluated = new List<Operand>();
        foreach(var part in interpolated.Parts)
        {
            evaluated.Add(Snapshot(part switch
            {
                InterpolatedStringText text => new Constant(interpolated, text.Text, type, ConstantKind.SourceText),
                InterpolatedStringHole hole => Text(Value(hole.Expression), hole.Expression, type),
                _ => throw new UnsupportedConstructException("interpolation: unknown part"),
            }));
        }

        Operand? joined = null;
        foreach(var next in evaluated)
        {
            joined = joined is null
                ? next
                : Hold(new BinaryOperation(interpolated, BinaryOperatorKind.Concatenate, joined, next, type));
        }

        return new Copy(interpolated, joined ?? new Constant(interpolated, "", type, ConstantKind.SourceText));
    }
}