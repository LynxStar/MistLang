using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Facts;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Convert = Mist.Backends.CSharpTranspiler.Emitter.Data.Convert;

namespace Mist.Backends.CSharpTranspiler.Emitter.Steps;

internal sealed partial class BodyLowering
{
    private Operand Value(StepScope frame, Expression expression)
    {
        return Hold(Lower(frame, expression));
    }

    private Operation Entering(StepScope frame, Expression expression, IMistType slot)
    {
        return Conversion(Lower(frame, expression), TypeOf(expression), slot, expression);
    }

    private Operand Converted(Operand value, IMistType from, IMistType to, object? origin)
    {
        return Hold(Conversion(new Copy(value.Origin, value), from, to, origin));
    }

    private Operation Conversion(Operation operation, IMistType from, IMistType to, object? origin, bool explicitCast = false)
    {
        from = facts.Values.Canonical(from);
        to = facts.Values.Canonical(to);
        if(Same(from, to) && !ConversionFacts.DifferentDelegates(from, to))
        {
            return operation;
        }

        foreach(var (kind, target) in facts.Content.Route(facts.Clones, from, to, operation.Origin, explicitCast))
        {
            var value = Hold(operation);
            operation = kind switch
            {
                ValueConversion.Storage => TransferStorage(origin, value, target),
                ValueConversion.Delegate => new Construct(origin, target, null, [new LoweredArgument(value, ArgumentPassing.Value, null)]),
                ValueConversion.Clone => CopyCall(ProgramFacts.ToSource(value.Type, target)!, value, target, origin),
                ValueConversion.Tuple => ConvertTuple(origin, value, target),
                ValueConversion.Absent => new Copy(origin, new Constant(origin, null, target, ConstantKind.Absent)),
                ValueConversion.MapPresent => MapPresent(origin, value, target),
                ValueConversion.MapUnion => MapUnion(origin, value, target),
                ValueConversion.Enter => new Convert(origin, ConvertKind.Enter, value, target) { Entry = facts.Content.Entry(origin, value.Type) },
                _ => new Convert(origin, ConversionFacts.Kind(kind), value, target),
            };
        }

        return operation;
    }

    private Construct ConvertTuple(object? origin, Operand value, IMistType target, Func<Operand, Operand>? copy = null)
    {
        var tuple = Snapshot(value);
        var arguments = new List<LoweredArgument>();
        foreach(var (index, type) in ((ITupleType)TypeClasses.Unaliased(target)).ElementTypes.Index())
        {
            var part = Hold(Projection(origin, tuple, index));
            arguments.Add(new LoweredArgument(copy?.Invoke(part) ?? Converted(part, part.Type, type, origin), ArgumentPassing.Value, null, type));
        }

        return new Construct(origin, target, null, arguments);
    }

    private Call CopyCall(MethodKey key, Operand value, IMistType result, object? origin)
    {
        var argument = new LoweredArgument(value, ArgumentPassing.Value, key.Declaration.ParametersList[0], value.Type);
        return OperatorCall(origin, key, [argument], result, null);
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

        if(duties.SelectionOf(expression) is { } selection)
        {
            var index = Temporary(facts.Integer, expression);
            locals[selection] = index;
            Emit(new Declare(expression, index, null));
            Reserve(frame, selection.Leaves.Where(leaf => duties.OfHeld(leaf).IsGuarded));
        }

        var operation = LowerOperation(frame, expression, type);
        return AfterEvaluation(frame, expression, operation);
    }

    private Operation LowerOperation(StepScope frame, Expression expression, IMistType type)
    {
        return expression switch
        {
            InvocationExpression when facts.Content.Of(expression).Value is ValueAction.Wrap => LowerAction(frame, expression, type),
            ResultConstructionExpression or ResultIdentityExpression or ResultPropagationExpression or TypeLiteralExpression or AsExpression =>
                LowerAction(frame, expression, type),
            RegexLiteralExpression regex => new Convert(regex, ConvertKind.CompileRegex,
                new Constant(regex, regex.Pattern, facts.Text!, ConstantKind.SourceText), type),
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
            CloneExpression { CopiesOwnedFields: false } clone when facts.Content.Of(clone).Runs is [{ Kind: RunKind.Clone }] =>
                CopyValue(clone, Snapshot(Value(frame, clone.Source))),
            CoalesceExpression coalesce => LowerCoalesce(frame, coalesce),
            MemberAccessExpression { Member: EnumMemberResult variant } => EnumRead(expression, type, variant.Member),
            DefaultExpression when TypeClasses.Declaration(type) is EnumType => StorageInitial(expression, type),
            MemberAccessExpression { IsConditional: true } conditional => LowerConditionalRead(frame, conditional),
            InvocationExpression { Receiver: MemberAccessExpression { IsConditional: true } } conditional => LowerConditionalCall(frame, conditional),
            ThisExpression when Self is not null => new Copy(expression, new LocalValue(expression, Self)),
            TypeReferenceExpression reference when TypeClasses.ArrayElement(type) is { } item
                && facts.Content.Of(reference).Operands is [{ Use: OperandUse.Allocate }, ..] => LowerArray(frame, reference, type, item),
            TypeReferenceExpression { ReferencedType: LiftedType literal } =>
                new Copy(expression, SlotValue(expression, literal)),
            MemberAccessExpression or PropertyReferenceExpression when facts.Content.ProjectedValue(expression) is { } projected =>
                ReadProjection(frame, expression, projected),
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
                Conversion(new Read(expression, place), place.Type, type, expression),
            PropertyReferenceExpression or MemberAccessExpression when Getter(expression) is var (property, receiver) =>
                LowerGetter(frame, expression, property, receiver),
            RangeExpression range => LowerRange(frame, range, type),
            UnaryExpression { OperatorKind: UnaryOperatorKind.FromEnd, Operator: null } end => IndexValue(end, Value(frame, end.Operand), true, type),
            ExtensionPropertyAccessExpression extension => ExtensionGetter(frame, extension, type),
            UnaryExpression unary => LowerUnary(frame, unary),
            BinaryExpression binary => LowerBinary(frame, binary),
            ReplaceExpression or AssignmentExpression or CompoundAssignmentExpression => LowerWrite(frame, expression),
            InvocationExpression invocation => LowerInvocation(frame, invocation),
            FunctionReferenceExpression reference when IsLocalFunction(reference.Method) || reference.Method.Modifiers.IsStatic =>
                LowerReference(frame, reference),
            FunctionReferenceExpression group => LowerGroup(frame, group),
            StackallocExpression stack when TypeClasses.SpanElement(type) is { } element =>
                LowerAllocation(frame, stack, type, element),
            AnonymousObjectExpression anonymous => LowerAggregate(frame, anonymous, type),
            TupleLiteralExpression { UnionEntry: null } tuple when type is ITupleType shape => LowerAggregate(frame, tuple, shape),
            LambdaExpression lambda => LowerLambda(frame, lambda),
            AsyncBlockExpression block => LowerAsync(frame, block),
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
            IndexExpression index when facts.Content.Of(index).Runs.LastOrDefault() is { Kind: RunKind.Call, Member: Method } slice =>
                LowerSlice(frame, index, slice, type),
            IndexExpression index when PlaceOf(frame, index) is { } elementPlace => new Read(index, elementPlace),
            IndexExpression { Slice: null } index when facts.Content.Location(index) is { Member: Indexer } plan =>
                AccessorRead(frame, plan, type),
            DefaultExpression initial => LowerDefault(frame, initial),
            NewExpression creation => LowerNew(frame, creation),
            InterpolatedStringExpression interpolated => LowerInterpolation(frame, interpolated),
            CastExpression { Operator: null, IsConditional: false, AmbiguousOperators.Count: 0, Captures.Count: 0 } cast
                when TypeClasses.Unaliased(Close(cast.TargetType)) is EnumType target => EnumCast(frame, cast, target, type),
            CastExpression { Operator: not null, ParameterType: { } slot } cast =>
                ConversionCall(frame, cast, slot),
            ImplicitConversionExpression unit when OptionalUnionIsUnit(TypeOf(unit.Operand)) && TypeClasses.Is(type, WellKnownTypes.Type) =>
                Entering(frame, unit.Operand, type),
            ImplicitConversionExpression { Operator: not null, ParameterType: { } slot } conversion =>
                ConversionCall(frame, conversion, slot),
            ImplicitConversionExpression { Operator: null, AmbiguousOperators.Count: 0 } widened => Entering(frame, widened.Operand, type),
            CastExpression { Operator: null, IsConditional: false, Captures.Count: 0, AmbiguousOperators.Count: 0 } cast =>
                Conversion(Lower(frame, cast.Operand), TypeOf(cast.Operand), type, cast, explicitCast: true),
            CastExpression => throw new UnsupportedConstructException("conversion: conditional or captured cast"),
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
            && (ProgramFacts.AnonymousEquality(binary) || PackedFacts.Equality(binary) || (OptionalUnionIsUnit(TypeOf(binary.Left)) && OptionalUnionIsUnit(TypeOf(binary.Right)))
                || (TypeClasses.Is(TypeOf(binary.Left), WellKnownTypes.Type) && TypeClasses.Is(TypeOf(binary.Right), WellKnownTypes.Type))))
        {
            return new BinaryOperation(binary, binary.OperatorKind, Snapshot(Value(frame, binary.Left)), Value(frame, binary.Right), type) { ValueEquality = true };
        }

        if(binary.Operator is { DeclaringType.Assembly.Kind: MistAssemblyKind.Ambient, Modifiers.IsStatic: true, ParametersList: [var left, var right] }
            && binary.AmbiguousOperators.Count == 0 && binary.Operator.DeclaringType is ConcreteType)
        {
            var first = Snapshot(Hold(Entering(frame, binary.Left, left.Type)));
            var second = Hold(Entering(frame, binary.Right, right.Type));
            return new BinaryOperation(binary, binary.OperatorKind, first, second, type);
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

        if(facts.Content.Of(binary).Value is ValueAction.CheckedClone action)
        {
            return CheckedClone(binary, type, action, evaluated);
        }

        if(ResultTypes.Of(type) is not null)
        {
            throw new UnsupportedConstructException("fallible primitive operator without a checked implementation");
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

    private static Convert Format(Expression origin, Operand value, IMistType text)
    {
        return new Convert(origin, TypeClasses.IsRegex(value.Type) ? ConvertKind.RegexText : ConvertKind.Text, value, text);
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
            : Hold(Format(origin, value, text));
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