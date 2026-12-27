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
    private Operand Value(StepScope frame, Expression expression)
    {
        return Hold(Lower(frame, expression));
    }

    private Operation Entering(StepScope frame, Expression expression, IMistType slot)
    {
        var operation = Lower(frame, expression);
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

        if(ProgramFacts.WidensStorage(type, slot))
        {
            return WidenStorage(expression, Hold(operation), slot);
        }

        if(ProgramFacts.AdaptsDelegate(type, slot))
        {
            return new Construct(expression, slot, null, [new LoweredArgument(Hold(operation), ArgumentPassing.Value, null)]);
        }

        if(ProgramFacts.ToSource(type, slot) is { } copy)
        {
            return CopyCall(copy, Hold(operation), slot, expression);
        }

        if(ProgramFacts.Backing(type) is { } backing && TypeClasses.IsNumber(slot))
        {
            operation = CopyCall(UnwrapKey(type, backing.Type), Hold(operation), backing.Type, expression);
            type = backing.Type;
        }

        if(ConversionFacts.Route(facts.Clones, type, slot) is not { } route)
        {
            return new Copy(expression, MapPresent(expression, Hold(operation), type, slot));
        }

        return new Convert(expression, route[^1].Kind, Along(route[..^1], Hold(operation), expression), slot);
    }

    private Operand Converted(Operand value, IMistType from, IMistType to, object? origin)
    {
        if(Same(from, to))
        {
            return value;
        }

        if(origin is not null && ProgramFacts.WidensStorage(from, to))
        {
            return Hold(WidenStorage(origin, value, to));
        }

        if(ProgramFacts.AdaptsDelegate(from, to))
        {
            return Hold(new Construct(origin, to, null, [new LoweredArgument(value, ArgumentPassing.Value, null)]));
        }

        if(ProgramFacts.ToSource(from, to) is { } copy)
        {
            return Hold(CopyCall(copy, value, to, origin));
        }

        if(ProgramFacts.Backing(from) is { } backing && TypeClasses.IsNumber(to))
        {
            value = Unwrapped(value, origin);
            from = backing.Type;
        }

        if(ConversionFacts.Route(facts.Clones, from, to) is not { } route)
        {
            return MapPresent(origin, value, from, to);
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

    private Operation Lower(StepScope frame, Expression expression)
    {
        return refusals is null ? LowerValue(frame, expression) : InspectExpression(frame, expression);
    }

    private Operation LowerValue(StepScope frame, Expression expression)
    {
        if(expression is MemberAccessExpression access && facts.Content.PackLength(access) is { } length)
        {
            return new Copy(access, new Constant(access, length, facts.Integer));
        }

        var type = TypeOf(expression);
        if(!OptionalUnionIsUnit(type))
        {
            _ = Supported(type, "value");
        }

        var operation = LowerOperation(frame, expression, type);
        return AfterEvaluation(frame, expression, operation);
    }

    private Operation LowerOperation(StepScope frame, Expression expression, IMistType type)
    {
        return expression switch
        {
            ResultConstructionExpression or ResultIdentityExpression or ResultPropagationExpression or TypeLiteralExpression or AsExpression =>
                LowerAction(frame, expression, type),
            LiteralExpression { Value: not null } literal => new Copy(literal, new Constant(literal, literal.Value, type)),
            SpreadExpression spread when facts.Content.Of(spread).Source is { } source && Same(type, TypeOf(source)) => Lower(frame, source),
            SpreadSourceExpression source => SaveSpread(frame, source),
            SpreadSourceReadExpression read when locals.TryGetValue(read.Source, out var saved) => new Copy(read, new LocalValue(read, saved)),
            ElementReadExpression element when locals.TryGetValue(element, out var projected) => new Copy(element, new LocalValue(element, projected)),
            LocalReferenceExpression { IsNarrowed: true } narrowed => LowerNarrowed(narrowed),
            LocalReferenceExpression local => new Copy(local, new LocalValue(local, LocalOf(local.Local))),
            VoidLiteralExpression { Reading: VoidReading.Absence } =>
                new Copy(expression, new Constant(expression, null, type, ConstantKind.Absent)),
            VoidLiteralExpression { Reading: VoidReading.Singleton } when OptionalUnionIsUnit(type) =>
                new Copy(expression, new Constant(expression, null, type, ConstantKind.Unit)),
            CloneExpression { CopiesOwnedFields: false } clone when facts.Content.Of(clone).Runs is [{ Kind: RunKind.Clone, Conditional: false }] =>
                CopyValue(clone, Snapshot(Value(frame, clone.Source))),
            CoalesceExpression coalesce => LowerCoalesce(frame, coalesce),
            MemberAccessExpression { Member: EnumMemberResult variant } => EnumRead(expression, type, variant.Member),
            DefaultExpression when TypeClasses.Declaration(type) is EnumType => StorageInitial(expression, type),
            MemberAccessExpression { IsConditional: true } conditional => LowerConditionalRead(frame, conditional),
            InvocationExpression { Receiver: MemberAccessExpression { IsConditional: true } } conditional => LowerConditionalCall(frame, conditional),
            ThisExpression when Self is not null => new Copy(expression, new LocalValue(expression, Self)),
            TypeReferenceExpression { ReferencedType: TypeParameter { IsDependent: true, IsPack: false } slot } =>
                ReadParameter(expression, slot),
            MemberAccessExpression { IsConditional: false, Member: TypeResult found } access
                when(found.Slot ?? found.Type) is TypeParameter { IsDependent: true } slot =>
                ReadSlot(access, Value(frame, access.Receiver), slot),
            MemberAccessExpression length when IsSequenceLength(length) =>
                new ArrayLength(length, Value(frame, length.Receiver), type),
            MemberAccessExpression access when ResultTypes.IsPayload(access.Member) =>
                new Convert(access, ConvertKind.ResultValue, Value(frame, access.Receiver), type),
            MemberAccessExpression access when ResultTypes.IsTag(access.Member) =>
                new Convert(access, ConvertKind.ResultTag, Value(frame, access.Receiver), type),
            BackingFieldReferenceExpression or FieldReferenceExpression or PropertyReferenceExpression or MemberAccessExpression when PlaceOf(frame, expression) is { } place =>
                new Read(expression, place),
            PropertyReferenceExpression or MemberAccessExpression when Getter(expression) is var (property, receiver) =>
                LowerGetter(frame, expression, property, receiver),
            RangeExpression range => LowerRange(frame, range, type),
            UnaryExpression { OperatorKind: UnaryOperatorKind.FromEnd, Operator: null } end => IndexValue(end, Value(frame, end.Operand), true, type),
            ExtensionPropertyAccessExpression extension => ExtensionGetter(frame, extension, type),
            UnaryExpression unary => LowerUnary(frame, unary),
            BinaryExpression binary => LowerBinary(frame, binary),
            ReplaceExpression or AssignmentExpression or CompoundAssignmentExpression => LowerWrite(frame, expression),
            InvocationExpression invocation => LowerInvocation(frame, invocation),
            FunctionReferenceExpression { Method: { DeclaringType: null, DeclaringBlock: null, Body: not null } } local =>
                new Copy(local, FunctionTarget(local, local.Method)),
            FunctionReferenceExpression { Method.Modifiers.IsStatic: true } reference => LowerReference(frame, reference),
            FunctionReferenceExpression group => LowerGroup(frame, group),
            StackallocExpression stack when TypeClasses.SpanElement(type) is { } element =>
                LowerAllocation(frame, stack, type, element),
            TupleLiteralExpression { UnionEntry: null } tuple when type is ITupleType shape => LowerTuple(frame, tuple, shape),
            LambdaExpression lambda => LowerLambda(frame, lambda),
            AsyncExpression started => LowerAsync(frame, started),
            ArrayCreationExpression array when TypeClasses.ArrayElement(type) is { } element =>
                LowerAllocation(frame, array, type, element),
            ArrayLiteralExpression literal when TypeClasses.ArrayElement(type) is { } element => LowerArray(frame, literal, type, element),
            DefaultExpression initial when facts.Content.Of(initial).Absent =>
                new Copy(initial, new Constant(initial, null, type, ConstantKind.Absent)),
            DefaultExpression initial when type is ConstructedType && ValueClosings.Fields(type).Any() =>
                InitializeSlots(frame, initial, type),
            IndexExpression { Indexer: null, Slice: null, FromEnd: null } index
                when facts.Content.Location(index) is { Slice: true } slice && TypeClasses.SequenceElement(TypeOf(index.Receiver)) is not null =>
                new Read(index, IndexedPlace(frame, slice, type)),
            IndexExpression { Indexer: null, Slice: null, FromEnd: null } index when TypeClasses.Is(TypeOf(index.Receiver), WellKnownTypes.String) =>
                new Read(index, IndexedPlace(frame, facts.Content.Location(index), type)),
            IndexExpression index when PlaceOf(frame, index) is { } elementPlace => new Read(index, elementPlace),
            IndexExpression { Slice: null } index when facts.Content.Location(index) is { Member: Indexer } plan =>
                AccessorRead(frame, plan, type),
            DefaultExpression { Captures.Count: 0 } initial => Default(frame, initial, ProgramFacts.Default(type)),
            NewExpression creation => LowerNew(frame, creation),
            InterpolatedStringExpression interpolated => LowerInterpolation(frame, interpolated),
            CastExpression { Operator: null, IsConditional: false, AmbiguousOperators.Count: 0, Captures.Count: 0 } cast
                when TypeClasses.Unaliased(Close(cast.TargetType)) is EnumType target => EnumCast(frame, cast, target, type),
            CastExpression { Operator: null, IsConditional: false, AmbiguousOperators.Count: 0, Captures.Count: 0 } cast
                when TypeClasses.Unaliased(TypeOf(cast.Operand)) is EnumType => EnumConversion(frame, cast, type),
            CastExpression { Operator: not null, ParameterType: { } slot, IsConditional: false, Captures.Count: 0 } cast =>
                ConversionCall(frame, cast, slot),
            ImplicitConversionExpression unit when OptionalUnionIsUnit(TypeOf(unit.Operand)) && TypeClasses.Is(type, WellKnownTypes.Type) =>
                Entering(frame, unit.Operand, type),
            ImplicitConversionExpression { Operator: not null, ParameterType: { } slot } conversion =>
                ConversionCall(frame, conversion, slot),
            ImplicitConversionExpression { Operator: null, AmbiguousOperators.Count: 0 } widened => Entering(frame, widened.Operand, type),
            CastExpression { Operator: null, IsConditional: false, Captures.Count: 0, AmbiguousOperators.Count: 0 } cast
                when NumericCast(TypeOf(cast.Operand)) && NumericCast(type) && Same(type, Close(cast.TargetType)) =>
                Same(TypeOf(cast.Operand), type)
                    ? Lower(frame, cast.Operand)
                    : new Convert(cast, ConvertKind.Number, Value(frame, cast.Operand), type),
            CastExpression { Operator: null, IsConditional: false, Captures.Count: 0, AmbiguousOperators.Count: 0 } cast
                when ProgramFacts.ToSource(TypeOf(cast.Operand), type) is { } copy => CopyCall(copy, Value(frame, cast.Operand), type, cast),
            CastExpression { Operator: null, IsConditional: false, Captures.Count: 0, AmbiguousOperators.Count: 0 } cast
                when ConversionFacts.Route(facts.Clones, TypeOf(cast.Operand), type) is not null => Entering(frame, cast.Operand, type),
            IsPatternExpression test => LowerIsPattern(frame, test),
            SwitchExpression selection => LowerSwitch(frame, selection),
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

    private Operation LowerUnary(StepScope frame, UnaryExpression unary)
    {
        if(unary.AmbiguousOperators.Count == 0 && facts.Content.Operator(unary) is { Member: Operator { IsSupplied: false } } plan)
        {
            return DeclaredCall(frame, unary, plan, unary.ParameterTypes);
        }

        if(!BuiltIn(unary.Operator) || unary.AmbiguousOperators.Count > 0)
        {
            throw new UnsupportedConstructException("operator: declared operator");
        }

        if(unary.OperatorKind == UnaryOperatorKind.BitwiseNot && TypeClasses.Unaliased(TypeOf(unary)) is EnumType { IsFlags: true } flags)
        {
            return Complement(frame, unary, flags);
        }

        if(unary.OperatorKind is not (UnaryOperatorKind.Negate or UnaryOperatorKind.LogicalNot or UnaryOperatorKind.BitwiseNot) || !Intrinsic(TypeOf(unary.Operand)))
        {
            throw new UnsupportedConstructException($"operator: unary {unary.OperatorKind}");
        }

        var input = Unwrapped(Value(frame, unary.Operand), unary.Operand);
        return Wrapped(unary, TypeOf(unary), result => new UnaryOperation(unary, unary.OperatorKind, input, result));
    }

    private Operation LowerBinary(StepScope frame, BinaryExpression binary)
    {
        var type = TypeOf(binary);
        if(binary.OperatorKind is BinaryOperatorKind.Equal or BinaryOperatorKind.NotEqual
            && ((OptionalUnionIsUnit(TypeOf(binary.Left)) && OptionalUnionIsUnit(TypeOf(binary.Right)))
                || (TypeClasses.Is(TypeOf(binary.Left), WellKnownTypes.Type) && TypeClasses.Is(TypeOf(binary.Right), WellKnownTypes.Type))))
        {
            return new BinaryOperation(binary, binary.OperatorKind, Snapshot(Value(frame, binary.Left)), Value(frame, binary.Right), type) { ValueEquality = true };
        }

        if(binary.AmbiguousOperators.Count == 0 && facts.Content.Operator(binary) is
            { Member: Operator { IsSupplied: false } } plan)
        {
            return DeclaredCall(frame, binary, plan, binary.ParameterTypes);
        }

        if(!BuiltIn(binary.Operator) || binary.AmbiguousOperators.Count > 0)
        {
            throw new UnsupportedConstructException("operator: declared operator");
        }

        var operands = facts.Content.Of(binary).Operands;
        var joins = operands is [{ Use: OperandUse.Format }, ..];
        if(!joins && EnumBinary(frame, binary, type) is { } operation)
        {
            return operation;
        }

        var referenceComparison = binary.OperatorKind is BinaryOperatorKind.Equal or BinaryOperatorKind.NotEqual
            && ClassOf(TypeOf(binary.Left)) == TypeClass.Reference && Same(TypeOf(binary.Left), TypeOf(binary.Right));
        if(!joins && !referenceComparison && (!Intrinsic(TypeOf(binary.Left)) || !Intrinsic(TypeOf(binary.Right))))
        {
            throw new UnsupportedConstructException("operator: built-in operator over a non-primitive");
        }

        if(facts.Content.Of(binary).Choice is { } choice)
        {
            return LowerShortCircuit(frame, binary, choice);
        }

        var evaluated = new List<Operand>(2);
        foreach(var input in operands)
        {
            var operand = (Expression)input.Source;
            var value = Value(frame, operand);
            if(input.Use == OperandUse.Format)
            {
                value = Text(value, operand, type);
            }
            else if(input.Target is { } parameter)
            {
                value = Converted(value, TypeOf(operand), facts.Values.Canonical(parameter), operand);
            }

            evaluated.Add(Snapshot(Unwrapped(value, operand)));
        }

        return Wrapped(binary, type, result => new BinaryOperation(binary, joins ? BinaryOperatorKind.Concatenate : binary.OperatorKind,
            evaluated[0], evaluated[1], result));
    }

    private Operation LowerShortCircuit(StepScope frame, BinaryExpression binary, GuardedValue choice)
    {
        var result = Temporary(TypeOf(binary), binary);
        Emit(new Declare(binary, result, null));
        var left = Value(frame, choice.Guard);
        var place = new LocalPlace(binary, result);
        var (positive, negative) = choice.Logical(
            value => Scope(binary, () => Emit(new Store(binary, place, new Constant(binary, value, result.Type)))),
            right => Scope(right, () => Emit(new Store(binary, place, Value(frame, right)))));
        Emit(new Branch(binary, left, positive, negative));
        return new Copy(binary, new LocalValue(binary, result));
    }

    private Operand Text(Operand value, Expression origin, IMistType text)
    {
        if(facts.Content.Formatting(origin) is { } choice && Opens(value) is { } payload)
        {
            return TextOfOptional(choice, value, payload, origin, text);
        }

        value = Unwrapped(value, origin);
        return TypeClasses.Is(value.Type, WellKnownTypes.String) || value is Constant { Kind: ConstantKind.SourceText }
            ? value
            : Hold(new Convert(origin, ConvertKind.Text, value, text));
    }

    private Operation LowerInterpolation(StepScope frame, InterpolatedStringExpression interpolated)
    {
        var type = TypeOf(interpolated);
        var evaluated = new List<Operand>();
        foreach(var part in facts.Content.Of(interpolated).Operands)
        {
            evaluated.Add(Snapshot(part.Source is InterpolatedStringText { Text: { } text } ? new Constant(interpolated, text, type, ConstantKind.SourceText)
                : part is { Use: OperandUse.Format, Source: Expression hole } ? Text(Value(frame, hole), hole, type)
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