using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Facts;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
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

        if(ProgramFacts.ToSource(type, slot) is { } copy)
        {
            return CopyCall(copy, Hold(operation), slot, expression);
        }

        if(ConversionFacts.Route(facts.Clones, type, slot) is not { } route)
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

        if(ProgramFacts.ToSource(from, to) is { } copy)
        {
            return Hold(CopyCall(copy, value, to, origin));
        }

        if(ConversionFacts.Route(facts.Clones, from, to) is not { } route)
        {
            throw new UnsupportedConstructException($"conversion: {Describe(from)} to {Describe(to)}");
        }

        return Along(route, value, origin);
    }

    private static Call CopyCall(MethodKey key, Operand value, IMistType result, object? origin)
    {
        var argument = new LoweredArgument(value, ArgumentPassing.Value, key.Declaration.ParametersList[0], value.Type);
        return new Call(origin, key, null, [argument], result);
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
            ResultConstructionExpression or ResultIdentityExpression or ResultPropagationExpression or TypeLiteralExpression or AsExpression =>
                LowerAction(expression, type),
            LiteralExpression { Value: not null } literal => new Copy(literal, new Constant(literal, literal.Value, type)),
            ElementReadExpression element when locals.TryGetValue(element, out var projected) => new Copy(element, new LocalValue(element, projected)),
            LocalReferenceExpression { IsNarrowed: true } narrowed => LowerNarrowed(narrowed),
            LocalReferenceExpression local => new Copy(local, new LocalValue(local, LocalOf(local.Local))),
            VoidLiteralExpression { Reading: VoidReading.Absence } =>
                new Copy(expression, new Constant(expression, null, type, ConstantKind.Absent)),
            VoidLiteralExpression { Reading: VoidReading.Singleton } when OptionalUnionIsUnit(type) =>
                new Copy(expression, new Constant(expression, null, type, ConstantKind.Unit)),
            CoalesceExpression coalesce => LowerCoalesce(coalesce),
            MemberAccessExpression { Member: EnumMemberResult variant } => EnumRead(expression, type, variant.Member),
            DefaultExpression when TypeClasses.Unaliased(type) is EnumType => StorageInitial(expression, type),
            MemberAccessExpression { IsConditional: true } conditional => LowerConditionalRead(conditional),
            InvocationExpression { Receiver: MemberAccessExpression { IsConditional: true } } conditional => LowerConditionalCall(conditional),
            ThisExpression when self is not null => new Copy(expression, new LocalValue(expression, self)),
            TypeReferenceExpression { ReferencedType: TypeParameter { IsDependent: true, IsPack: false } slot } =>
                ReadParameter(expression, slot),
            MemberAccessExpression { IsConditional: false, Member: TypeResult found } access
                when(found.Slot ?? found.Type) is TypeParameter { IsDependent: true } slot =>
                ReadSlot(access, Value(access.Receiver), slot),
            MemberAccessExpression { MemberName: "Length" } length when TypeClasses.SequenceElement(TypeOf(length.Receiver)) is not null =>
                new ArrayLength(length, Value(length.Receiver), type),
            MemberAccessExpression access when ResultTypes.IsPayload(access.Member) =>
                new Convert(access, ConvertKind.ResultValue, Value(access.Receiver), type),
            MemberAccessExpression access when ResultTypes.IsTag(access.Member) =>
                new Convert(access, ConvertKind.ResultTag, Value(access.Receiver), type),
            BackingFieldReferenceExpression or FieldReferenceExpression or PropertyReferenceExpression or MemberAccessExpression when PlaceOf(expression) is { } place =>
                new Read(expression, place),
            PropertyReferenceExpression or MemberAccessExpression when Getter(expression) is var (property, receiver) =>
                LowerGetter(expression, property, receiver),
            RangeExpression range => LowerRange(range, type),
            UnaryExpression { OperatorKind: UnaryOperatorKind.FromEnd, Operator: null } end => IndexValue(end, Value(end.Operand), true, type),
            ExtensionPropertyAccessExpression extension => ExtensionGetter(extension, type),
            UnaryExpression unary => LowerUnary(unary),
            BinaryExpression binary => LowerBinary(binary),
            ReplaceExpression or AssignmentExpression or CompoundAssignmentExpression => LowerWrite(expression),
            InvocationExpression invocation => LowerInvocation(invocation),
            FunctionReferenceExpression { Method.Modifiers.IsStatic: true } reference => LowerReference(reference),
            FunctionReferenceExpression group => LowerGroup(group),
            StackallocExpression stack when TypeClasses.SpanElement(type) is { } element =>
                LowerAllocation(stack, type, element),
            TupleLiteralExpression { UnionEntry: null } tuple when type is ITupleType shape => LowerTuple(tuple, shape),
            LambdaExpression lambda => LowerLambda(lambda),
            AsyncExpression started => LowerAsync(started),
            ArrayCreationExpression array when TypeClasses.ArrayElement(type) is { } element =>
                LowerAllocation(array, type, element),
            ArrayLiteralExpression literal when TypeClasses.ArrayElement(type) is { } element => LowerArray(literal, type, element),
            DefaultExpression initial when facts.Content.Of(initial).Absent =>
                new Copy(initial, new Constant(initial, null, type, ConstantKind.Absent)),
            DefaultExpression initial when facts.Content.Of(initial).Zero && type is ConstructedType && ValueClosings.Fields(type).Any() =>
                InitializeSlots(initial, new StorageDefault(initial, type)),
            IndexExpression { Indexer: null, Slice: null, FromEnd: null } index
                when facts.Content.Location(index) is { Slice: true } slice && TypeClasses.SequenceElement(TypeOf(index.Receiver)) is not null =>
                new Read(index, IndexedPlace(slice, type)),
            IndexExpression index when PlaceOf(index) is { } elementPlace => new Read(index, elementPlace),
            IndexExpression { Slice: null, Captures.Count: 0 } index when facts.Content.Location(index) is { Member: Indexer } plan =>
                AccessorRead(plan, type),
            DefaultExpression { Captures.Count: 0 } initial when !facts.Content.Of(initial).Zero && ClassOf(type) == TypeClass.Reference
                && TypeClasses.Declaration(type) is ClassType { IsSupplied: false } declared
                && !declared.ConstructorsList.Exists(constructor => !constructor.Modifiers.IsStatic) => new Construct(initial, type, null, []),
            NewExpression creation => LowerNew(creation),
            InterpolatedStringExpression interpolated => LowerInterpolation(interpolated),
            CastExpression { Operator: null, IsConditional: false, AmbiguousOperators.Count: 0, Captures.Count: 0 } cast
                when TypeClasses.Unaliased(Close(cast.TargetType)) is EnumType target => EnumCast(cast, target, type),
            CastExpression { Operator: null, IsConditional: false, AmbiguousOperators.Count: 0, Captures.Count: 0 } cast
                when TypeClasses.Unaliased(TypeOf(cast.Operand)) is EnumType => EnumConversion(cast, type),
            CastExpression { Operator: not null, ParameterType: { } slot, IsConditional: false, Captures.Count: 0 } cast =>
                ConversionCall(cast, slot),
            ImplicitConversionExpression unit when OptionalUnionIsUnit(TypeOf(unit.Operand)) && TypeClasses.Is(type, WellKnownTypes.Type) =>
                Entering(unit.Operand, type),
            ImplicitConversionExpression { Operator: not null, ParameterType: { } slot } conversion =>
                ConversionCall(conversion, slot),
            ImplicitConversionExpression { Operator: null, AmbiguousOperators.Count: 0 } widened => Entering(widened.Operand, type),
            CastExpression { Operator: null, IsConditional: false, Captures.Count: 0, AmbiguousOperators.Count: 0 } cast
                when TypeClasses.IsNumber(TypeOf(cast.Operand)) && TypeClasses.IsNumber(type) && Same(type, Close(cast.TargetType)) =>
                Same(TypeOf(cast.Operand), type)
                    ? Lower(cast.Operand)
                    : new Convert(cast, ConvertKind.Number, Value(cast.Operand), type),
            CastExpression { Operator: null, IsConditional: false, Captures.Count: 0, AmbiguousOperators.Count: 0 } cast
                when ProgramFacts.ToSource(TypeOf(cast.Operand), type) is { } copy => CopyCall(copy, Value(cast.Operand), type, cast),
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
        if(unary.AmbiguousOperators.Count == 0 && facts.Content.Operator(unary) is { Member: Operator { IsSupplied: false } } plan)
        {
            return DeclaredCall(unary, plan, unary.ParameterTypes);
        }

        if(!BuiltIn(unary.Operator) || unary.AmbiguousOperators.Count > 0)
        {
            throw new UnsupportedConstructException("operator: declared operator");
        }

        if(unary.OperatorKind == UnaryOperatorKind.BitwiseNot && TypeClasses.Unaliased(TypeOf(unary)) is EnumType { IsFlags: true } flags)
        {
            return Complement(unary, flags);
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
        if(binary.OperatorKind is BinaryOperatorKind.Equal or BinaryOperatorKind.NotEqual
            && ((OptionalUnionIsUnit(TypeOf(binary.Left)) && OptionalUnionIsUnit(TypeOf(binary.Right)))
                || (TypeClasses.Is(TypeOf(binary.Left), WellKnownTypes.Type) && TypeClasses.Is(TypeOf(binary.Right), WellKnownTypes.Type))))
        {
            return new BinaryOperation(binary, binary.OperatorKind, Snapshot(Value(binary.Left)), Value(binary.Right), type) { ValueEquality = true };
        }

        if(binary.AmbiguousOperators.Count == 0 && facts.Content.Operator(binary) is
            { Member: Operator { IsSupplied: false } } plan)
        {
            return DeclaredCall(binary, plan, binary.ParameterTypes);
        }

        if(!BuiltIn(binary.Operator) || binary.AmbiguousOperators.Count > 0)
        {
            throw new UnsupportedConstructException("operator: declared operator");
        }

        var operands = facts.Content.Of(binary).Operands;
        var joins = operands is [{ Use: OperandUse.Format }, ..];
        if(!joins && EnumBinary(binary, type) is { } operation)
        {
            return operation;
        }

        if(!joins && (!TypeClasses.IsPrimitive(TypeOf(binary.Left)) || !TypeClasses.IsPrimitive(TypeOf(binary.Right))))
        {
            throw new UnsupportedConstructException("operator: built-in operator over a non-primitive");
        }

        if(facts.Content.Of(binary).Choice is { } choice)
        {
            return LowerShortCircuit(binary, choice);
        }

        switch(binary.OperatorKind)
        {
            case BinaryOperatorKind.BitwiseAnd or BinaryOperatorKind.BitwiseOr or BinaryOperatorKind.ExclusiveOr
                or BinaryOperatorKind.LeftShift or BinaryOperatorKind.RightShift or BinaryOperatorKind.SetFlags:
                throw new UnsupportedConstructException("operator: bitwise");
        }

        var evaluated = new List<Operand>(2);
        foreach(var input in operands)
        {
            var operand = (Expression)input.Source;
            var value = Value(operand);
            if(input.Use == OperandUse.Format)
            {
                value = Text(value, operand, type);
            }
            else if(input.Target is { } parameter)
            {
                value = Converted(value, TypeOf(operand), facts.Values.Canonical(parameter), operand);
            }

            evaluated.Add(Snapshot(value));
        }

        return new BinaryOperation(binary, joins ? BinaryOperatorKind.Concatenate : binary.OperatorKind, evaluated[0], evaluated[1], type);
    }

    private Operation LowerShortCircuit(BinaryExpression binary, GuardedValue choice)
    {
        var result = Temporary(TypeOf(binary), binary);
        Emit(new Declare(binary, result, null));
        var left = Value(choice.Guard);
        var place = new LocalPlace(binary, result);
        var (positive, negative) = choice.Logical(
            value => Scope(binary, () => Emit(new Store(binary, place, new Constant(binary, value, result.Type)))),
            right => Scope(right, () => Emit(new Store(binary, place, Value(right)))));
        Emit(new Branch(binary, left, positive, negative));
        return new Copy(binary, new LocalValue(binary, result));
    }

    private Operand Text(Operand value, Expression origin, IMistType text)
    {
        if(facts.Content.Formatting(origin) is { } choice && Opens(value) is { } payload)
        {
            return TextOfOptional(choice, value, payload, origin, text);
        }

        return TypeClasses.Is(TypeOf(origin), WellKnownTypes.String) || value is Constant { Kind: ConstantKind.SourceText }
            ? value
            : Hold(new Convert(origin, ConvertKind.Text, value, text));
    }

    private Operation LowerInterpolation(InterpolatedStringExpression interpolated)
    {
        var type = TypeOf(interpolated);
        var evaluated = new List<Operand>();
        foreach(var part in facts.Content.Of(interpolated).Operands)
        {
            evaluated.Add(Snapshot(part.Source is InterpolatedStringText { Text: { } text } ? new Constant(interpolated, text, type, ConstantKind.SourceText)
                : part is { Use: OperandUse.Format, Source: Expression hole } ? Text(Value(hole), hole, type)
                : throw new UnsupportedConstructException("interpolation: unknown part")));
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