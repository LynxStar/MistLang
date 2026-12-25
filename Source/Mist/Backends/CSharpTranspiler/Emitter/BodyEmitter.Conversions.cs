using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    /// <summary>
    /// The operand is emitted ONCE in every form, which is what makes a side-effecting one safe: <c>as</c> answers the
    /// value or null, and an <c>is</c> pattern binds it.
    /// <para>
    /// C#'s <c>as</c> demands a reference or nullable target, so a value target goes through a pattern instead.
    /// <see cref="TypeNameEmitter.IsValueKind"/> decides, being the same authority that spells the optional this
    /// produces. A target whose spelling drops a length takes the pattern too, <c>as</c> being able to test only the
    /// spelling; see <see cref="ErasedShape"/>.
    /// </para>
    /// </summary>
    private static void EmitAs(
        AsExpression asExpression, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var owned = asExpression.Captures.Where(Evaluates).ToList();
        var reencodes = asExpression.Constituent is not null
            && Unaliased(TypeNameEmitter.Closed(asExpression.TargetType)) is ITupleType or FunctionType
            && TypeNameEmitter.ErasesDifferently(asExpression.TargetType);
        var checkedAtRuntime = reencodes || CheckedAtRuntime(asExpression);

        if(owned.Count > 0 && sequenced?.Contains(asExpression) != true && !checkedAtRuntime)
        {
            writer.Append(Evaluating(owned, asExpression, asExpression.Operand, () => Render(asExpression, diagnostics), diagnostics));
            return;
        }

        if(asExpression.Kind is AsConversionKind.Identity)
        {
            EmitExpression(asExpression.Operand, writer, diagnostics);
            return;
        }

        if(asExpression.Kind is AsConversionKind.Widening
            && UnknownUnions.Widens(asExpression.Operand.Type, asExpression.TargetType))
        {
            writer.Append(UnknownUnions.Widening(asExpression.Operand.Type, asExpression.TargetType, Render(asExpression.Operand, diagnostics))!);
            return;
        }

        if(asExpression.Kind is AsConversionKind.Widening
            && (HasErasedUnionEntry(asExpression.Operand, asExpression.TargetType) || EntersSpelled(asExpression.Operand, asExpression.TargetType)))
        {
            writer.Append(RenderExplicitUnionEntry(asExpression.Operand, asExpression.TargetType, diagnostics));
            return;
        }

        if(asExpression.Kind is AsConversionKind.Widening
            && TrackedBoxTarget(asExpression.Operand, asExpression.TargetType) is { } boxed)
        {
            writer.Append(RenderTrackedBox(asExpression.Operand, boxed, diagnostics));
            return;
        }

        var target = SlotBases.Answered(asExpression.TargetType) is { } based ? SlotBases.Spelled(based) : TypeNameEmitter.EmitUnannotated(asExpression.TargetType);

        if(asExpression.Kind is AsConversionKind.Widening && EnteringBase(asExpression.Operand.Type, asExpression.TargetType) is var (opening, closing))
        {
            writer.Append(opening);
            EmitSubExpression(asExpression.Operand, PrefixPrecedence, writer, diagnostics);
            writer.Append(closing);
            return;
        }

        if(asExpression.Kind is AsConversionKind.Widening && IsDecomposed(asExpression.Operand, asExpression.TargetType))
        {
            writer.Append($"(({target}){RenderDecomposed(asExpression.Operand, asExpression.TargetType, diagnostics)})");
            return;
        }

        if(asExpression.Kind is AsConversionKind.Widening && UnionEntry.Factory(asExpression.Operand.Type, asExpression.TargetType) is { } entry)
        {
            writer.Append($"{entry}({Render(asExpression.Operand, diagnostics)})");
            return;
        }

        if(asExpression.Kind is AsConversionKind.Widening)
        {
            writer.Append($"(({target})");
            EmitSubExpression(asExpression.Operand, PrefixPrecedence, writer, diagnostics);
            writer.Append(")");
            return;
        }

        if(asExpression.Kind is AsConversionKind.UnionExtraction)
        {
            ReportUnboundRefinement(asExpression.TargetType, asExpression.Refinement, asExpression.Node, diagnostics);
        }

        if(asExpression.Kind is AsConversionKind.Narrowing && UnknownUnions.Carrier(asExpression.TargetType) is { } rebuilt)
        {
            writer.Append(RenderRebuilt(asExpression, rebuilt, diagnostics));
            return;
        }

        if(asExpression is { Kind: AsConversionKind.Narrowing, Refinement: null } && OpenedTuple(asExpression.TargetType, asExpression.Operand.Type) is not null)
        {
            using var operand = Subject(asExpression.Operand.Type);
            writer.Append(RenderRebuilt(asExpression, asExpression.TargetType, diagnostics));
            return;
        }

        var accessor = Accessor(asExpression);

        if(checkedAtRuntime)
        {
            writer.Append("(");
        }

        var view = UnknownUnions.ReadingView(asExpression.Operand);
        writer.Append(view?.Opening ?? "");
        EmitSubExpression(
            asExpression.Operand,
            accessor is null ? RelationalPrecedence : PrefixPrecedence,
            writer,
            diagnostics);
        writer.Append(view?.Closing ?? "");

        if(accessor is not null && owned.Count == 0)
        {
            writer.Append(accessor);
        }

        if(!checkedAtRuntime)
        {
            return;
        }

        var held = AsksObject(asExpression) ? UnknownType.Instance : asExpression.Operand.Type;
        using var subjectType = Subject(held);
        using var entrySubject = asExpression.Constituent is { } constituent && TypeNameEmitter.Closed(held) is UnionType union
            ? EntrySubject(TypeNameEmitter.Closed(constituent), union) : null;
        string tested;
        using(reencodes ? TypeNameEmitter.Erasing() : null)
        {
            tested = TestedType(asExpression.TargetType, asExpression.Node, diagnostics);
        }

        var bound = $"__as{asExpression.Node.Span.Start}";
        var subject = owned.Count > 0 ? TemporaryName() : null;

        if(subject is not null)
        {
            writer.Append($" is var {subject}");
        }

        using var prelude = subject is null ? null : EmitPrelude(owned, " && ", writer, diagnostics);
        var compared = SlotSensitivity.AdmitsOnly(held, asExpression.TargetType)
            && !SharesUnionEntry(held, asExpression.TargetType)
            ? new List<string>()
            : RuntimeComparisons(asExpression.TargetType, bound, diagnostics);
        if(asExpression.Refinement is { } refinement)
        {
            compared.Add(RenderPatternCondition(refinement, bound, diagnostics));
        }

        var narrowed = subject is null ? "" : $" && {subject}{accessor}";

        if(!reencodes && !TypeNameEmitter.IsValueKind(TypeNameEmitter.Closed(asExpression.TargetType))
            && ErasedShape.Members(asExpression.TargetType).Count == 0
            && compared.Count == 0)
        {
            writer.Append(subject is null
                ? $" as {target})"
                : $" ? {subject}{accessor} as {target} : default({TypeNameEmitter.EmitOptional(asExpression.TargetType)}))");
            return;
        }

        var answer = SlotBases.Answered(asExpression.TargetType) is { } copiedBase && SlotBases.IsCopied(copiedBase) ? $"{bound}.{SlotBases.Copy}" : bound;
        if(UnknownClosings.Of(asExpression.TargetType) is not null)
        {
            var shared = ViewedStructs.Is(asExpression.TargetType) && Viewing(asExpression.TargetType, held) is null;
            answer = shared ? ViewedStructs.Copy(bound) : $"({TypeNameEmitter.Dynamic}){bound}";
        }

        if(reencodes)
        {
            answer = Reencoded(bound, asExpression.TargetType, erasing: false) ?? answer;
        }

        writer.Append($"{narrowed} is {ViewedAs(asExpression.TargetType, held, bound) ?? $"{tested} {bound}"}{string.Concat(compared.Select(test => $" && {test}"))} ? {answer} : default({TypeNameEmitter.EmitOptional(asExpression.TargetType)}))");
    }

    private static string RenderRebuilt(AsExpression asExpression, IMistType rebuilt, DiagnosticBag diagnostics)
    {
        var bound = new LocalVariable($"__as{asExpression.Node.Span.Start}", rebuilt);
        var operand = Render(asExpression.Operand, diagnostics);
        var held = UnknownUnions.Entering(asExpression.Operand, UnknownType.Instance, operand) ?? operand;
        var test = RenderPatternCondition(new TypeTestPattern(asExpression.Node, rebuilt, bound), held, diagnostics);

        return $"({test} ? ({TypeNameEmitter.Emit(asExpression.Type)}){bound.Name} : {DefaultSynthesis.Expression(asExpression.Type)})";
    }

    private static bool IsWidened(Expression value)
    {
        return value is ImplicitConversionExpression { Operator: not null } conversion && UnknownUnions.Carrier(conversion.TargetType) is not null;
    }

    private static string? Accessor(AsExpression asExpression)
    {
        return asExpression.Constituent is { } constituent && TypeNameEmitter.Closed(asExpression.Operand.Type) is UnionType carrier
            ? $".{TestedEntry(AsksObject(asExpression) ? asExpression.TargetType : constituent, carrier)}"
            : null
            ;
    }

    private static bool AsksObject(AsExpression asExpression)
    {
        return asExpression.Constituent is not null && TypeNameEmitter.Closed(asExpression.Operand.Type) is UnionType union
            && UnionStorage.AsksObject(union, asExpression.TargetType);
    }

    private static bool HasErasedUnionEntry(Expression value, IMistType target)
    {
        return Unaliased(TypeNameEmitter.Closed(target)) is UnionType union && !OptionalUnion.IsOptional(union)
            && TypeNameEmitter.ErasesDifferently(value.Type) && UnionEntry.Entered(TypeNameEmitter.Closed(value.Type), union) is not null;
    }

    private static bool EntersSpelled(Expression value, IMistType target)
    {
        return PlainConstituent.Present(value, Unaliased(TypeNameEmitter.Closed(target))) is var (optional, payload)
            ? SlotPredicates.EnteringPresent(optional, payload, "") is not null || UnionEntry.Present(optional.Type, target, "") is not null
            : SlotPredicates.EnteringTuple(value, target) is not null;
    }

    private static string RenderExplicitUnionEntry(Expression value, IMistType target, DiagnosticBag diagnostics)
    {
        var writer = new CSharpWriter();
        writer.Append($"(({TypeNameEmitter.Emit(target)})(");
        EmitEntering(value, target, writer, diagnostics);
        writer.Append("))");
        return writer.ToString();
    }

    private static void EmitArmResult(SwitchArm arm, SwitchExpression choice, bool isWidened, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var type = choice.Type;
        if(arm.Result is LambdaExpression && IsTypeless(choice))
        {
            using var spelled = SpellingSlots(arm.Result);
            var (opening, closing) = Typed(arm.Result, type)!.Value;
            writer.Append(opening);
            EmitEntering(arm.Result, type, writer, diagnostics);
            writer.Append(closing);
            return;
        }

        if(!isWidened && !SlotPredicates.IsCast(arm.Result) && ClosedOperands.CastAt(arm.Result.Type, type) is null && SlotPredicates.EnteringTuple(arm.Result, type) is null)
        {
            EmitEntering(arm.Result, type, writer, diagnostics);
            return;
        }

        writer.Append(RenderExplicitUnionEntry(arm.Result, type, diagnostics));
    }

    private static bool CheckedAtRuntime(AsExpression asExpression)
    {
        if(asExpression.Kind is AsConversionKind.Identity or AsConversionKind.Widening)
        {
            return false;
        }

        return Accessor(asExpression) is null || asExpression.Refinement is not null || AsksObject(asExpression)
            || (asExpression.Constituent is { } constituent && TypeNameEmitter.Closed(asExpression.Operand.Type) is UnionType union
                && UnionStorage.Shared(union, TypeNameEmitter.Closed(constituent)))
            || (asExpression.Constituent is { } narrowedTo ? TypeNameEmitter.Closed(narrowedTo).FullyQualifiedName : null)
                != TypeNameEmitter.Closed(asExpression.TargetType).FullyQualifiedName
            ;
    }

    private static void ReportUnboundRefinement(IMistType target, Pattern? predicate, SyntaxNode node, DiagnosticBag diagnostics)
    {
        if(target is RefinedType refined && predicate is null)
        {
            diagnostics.ReportAtNodeTyped(
                BackendDiagnostics.UnboundRefinementPredicate, node, null,
                DiagnosticSnapshot.Type(refined, refined.Name), DiagnosticSnapshot.Type(refined.BaseType, refined.BaseType.Name));
        }
    }

    private static bool EmitClrDelegate(Expression value, IMistType? target, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(DelegateLowering.ClrDelegate(value, target) is not { } nominal)
        {
            return false;
        }

        writer.Append($"new {TypeNameEmitter.Emit(nominal)}({RenderAt(value, PostfixPrecedence, diagnostics)}.Invoke)");
        return true;
    }

    private static bool EmitDelegateEntry(
        Expression value, IMistType? slot, CSharpWriter writer, DiagnosticBag diagnostics, Action<CSharpWriter>? held = null)
    {
        if(DelegateLowering.Entered(value, slot) is not { } entered)
        {
            return false;
        }

        var factory = UnionEntry.Factory(entered, slot);
        writer.Append($"{(factory is null ? "" : $"{factory}(")}new {TypeNameEmitter.EmitUnannotated(entered)}(");
        if(held is null)
        {
            writer.Append(RenderAt(value, PostfixPrecedence, diagnostics));
        }
        else
        {
            writer.Append("(");
            held(writer);
            writer.Append(")");
        }

        writer.Append(factory is null ? ".Invoke)" : ".Invoke))");
        return true;
    }

    internal static void EmitCoerced(
        Expression expression, IMistType? target, CSharpWriter writer, DiagnosticBag diagnostics, IMistType? entered = null)
    {
        if(!DelegateLowering.IsAlready(expression, target) && DelegateLowering.NeedsConstruction(expression.Type, target))
        {
            var source = Render(expression, diagnostics);
            var bare = expression is LambdaExpression { UnionCarrierDelegateType: null }
                || (expression is FunctionReferenceExpression reference && (CapturedMethodGroup(reference) is not null || !RespelledGroups.Applies(reference)));
            writer.Append($"new {TypeNameEmitter.Emit(target!)}({(bare ? source : $"({source}).Invoke")})");
            return;
        }

        EmitEntering(expression, entered ?? target, writer, diagnostics, keepsDelegate: entered is IFunctionType);
    }

    private static void EmitPinnedArgument(
        Expression argument, IMistType target, string pinned, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        writer.Append($"(({pinned})");

        switch(argument)
        {
            case TupleLiteralExpression:
                EmitCoerced(argument, target, writer, diagnostics);
                break;

            case var _ when OverloadPinning.IntegralSwitch(argument) is not null:
                writer.Append("(");
                EmitCoerced(argument, target, writer, diagnostics);
                writer.Append(")");
                break;

            default:
                EmitSubExpression(argument, PrefixPrecedence, writer, diagnostics);
                break;
        }

        writer.Append(")");
    }

    [ThreadStatic]
    private static (TupleLiteralExpression Literal, IReadOnlyList<IMistType> Slots)? enteringTuple;

    [ThreadStatic]
    private static IReadOnlySet<TypeParameter>? released;

    internal static IDisposable Releasing(IReadOnlySet<TypeParameter> parameters)
    {
        var outer = released;
        released = parameters;
        return new ReleasingScope(outer);
    }

    private static string? ReleasedEntering(Expression value, IMistType? slot)
    {
        return slot is not null && value.Type is TypeParameter parameter && released is { Count: > 0 } set
            && Bounds(parameter, set) is var bounds && bounds.Overlaps(set) && !(slot is TypeParameter bound && bounds.Contains(bound))
            && Entered(slot) is { } spelled && spelled != "object" && spelled != TypeNameEmitter.Emit(parameter)
                ? spelled
                : null;
    }

    /// <summary>
    /// A type parameter and every type parameter its stated constraints reach, which C# converts it to without a cast.
    /// A released parameter's constraints are not followed, since its copy does not state the refused one. A parameter
    /// bounded by a released one (<c>where U : T</c>, with <c>T</c>'s refused constraint dropped) reaches the closed
    /// type no better than that parameter does, so it enters it through <c>object</c> too.
    /// </summary>
    private static HashSet<TypeParameter> Bounds(TypeParameter parameter, IReadOnlySet<TypeParameter> released)
    {
        var reached = new HashSet<TypeParameter>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<TypeParameter>([parameter]);

        while(pending.TryPop(out var each))
        {
            if(!reached.Add(each) || released.Contains(each))
            {
                continue;
            }

            foreach(var constraint in each.ConstraintsList.OfType<TypeConstraint>())
            {
                if(constraint.ConstraintType is TypeParameter bound)
                {
                    pending.Push(bound);
                }
            }
        }

        return reached;
    }

    internal static void EmitEntering(
        Expression value, IMistType? slot, CSharpWriter writer, DiagnosticBag diagnostics, bool keepsDelegate = false)
    {
        using var viewed = ThroughAncestor(value, slot);
        using var copied = CopyingView(value);

        if(value is TupleLiteralExpression { UnionEntry: not null } || SlotPredicates.Entering(value, value.Type) is not null)
        {
            EmitExpression(value, writer, diagnostics);
            return;
        }

        if(!keepsDelegate && EmitDelegateEntry(value, slot, writer, diagnostics))
        {
            return;
        }

        if(TrackedBoxTarget(value, slot) is { } boxed)
        {
            writer.Append(RenderTrackedBox(value, boxed, diagnostics));
            return;
        }

        if(EmitReencoded(value, slot, writer, diagnostics))
        {
            return;
        }

        if(EmitOptionalUnionEntry(value, slot, writer, diagnostics))
        {
            return;
        }

        if(EmitAbsentEntry(value, slot, writer, diagnostics))
        {
            return;
        }

        if(EmitNullableCarrierEntry(value, slot, writer, diagnostics))
        {
            return;
        }

        if(UnknownUnions.Reading(value, slot) is { } payload)
        {
            writer.Append($"{payload.Opening}{Render(value, diagnostics)}{payload.Closing}");
            return;
        }

        if(EmitSelectedRefinement(value, slot, writer, diagnostics))
        {
            return;
        }

        if(SlotPredicates.EnteringTuple(value, slot) is var (constituent, before, after))
        {
            writer.Append(before);
            EmitEntering(value, constituent, writer, diagnostics);
            writer.Append(after);
            return;
        }

        if(EnteringChain(value.Type, slot) is var (stepped, ended))
        {
            writer.Append(stepped);
            EmitSubExpression(value, PrefixPrecedence, writer, diagnostics);
            writer.Append(ended);
            return;
        }

        if(EmitRebuilt(value, slot, writer, diagnostics))
        {
            return;
        }

        if(IsDecomposed(value, slot))
        {
            writer.Append(RenderDecomposed(value, slot, diagnostics));
            return;
        }

        if(UnionEntry.Factory(value.Type, slot) is { } factory && EnteringBase(value.Type, slot) is null && !IsWidened(value))
        {
            writer.Append($"{factory}(");
            EmitExpression(value, writer, diagnostics);
            writer.Append(")");
            return;
        }

        if(EnteringBase(value.Type, slot) is var (opening, closing))
        {
            writer.Append(opening);
            EmitSubExpression(value, PrefixPrecedence, writer, diagnostics);
            writer.Append(closing);
            return;
        }

        if(ReleasedEntering(value, slot) is { } entering)
        {
            writer.Append($"(({entering})(object)");
            EmitSubExpression(value, PrefixPrecedence, writer, diagnostics);
            writer.Append(")");
            return;
        }

        if(value is not TupleLiteralExpression tuple
            || TypeNameEmitter.TupleSlots(slot) is not { } elements || elements.Count != tuple.Elements.Count)
        {
            if(ReadsTupleAtRunTime(value, slot))
            {
                writer.Append(UnknownEntries.Read(RenderAt(value, PrefixPrecedence, diagnostics), slot!));
                return;
            }

            EmitExpression(value, writer, diagnostics);
            return;
        }

        writer.Append(RenderAtSlots(tuple, elements, diagnostics));
    }

    private static string RenderAtSlots(TupleLiteralExpression tuple, IReadOnlyList<IMistType> slots, DiagnosticBag diagnostics)
    {
        var enclosing = enteringTuple;
        enteringTuple = (tuple, slots);

        try
        {
            return Render(tuple, diagnostics);
        }
        finally
        {
            enteringTuple = enclosing;
        }
    }

    private static bool IsDecomposed(Expression value, IMistType? slot)
    {
        return value is not TupleLiteralExpression { UnionEntry: not null } && UnionEntry.Decomposed(value.Type, slot, "", value is TupleLiteralExpression) is not null;
    }

    private static string RenderDecomposed(Expression value, IMistType? slot, DiagnosticBag diagnostics)
    {
        if(value is TupleLiteralExpression literal)
        {
            var (tuple, entry) = UnionEntry.Literal(value.Type, slot!);
            var entering = RenderAtSlots(literal, TypeNameEmitter.TupleSlots(tuple)!, diagnostics);
            return entry.Length == 0 ? entering : $"{entry}({entering})";
        }

        var bound = TemporaryName();
        return $"({RenderAt(value, RelationalPrecedence, diagnostics)} is var {bound} ? {UnionEntry.Decomposed(value.Type, slot, bound)} : default)";
    }

    private static string? EnteringRead(object position, IMistType from, IMistType slot, string read)
    {
        return (SlotPredicates.Entering(position, from) ?? EnteringChain(from, slot) ?? EnteringBase(from, slot) ?? UnknownUnions.Reading(from, slot)) is var (opening, closing)
            ? $"{opening}{read}{closing}"
            : UnionEntry.Element(from, slot, read);
    }

    private static bool EmitNumberComparison(BinaryExpression binary, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(!ClrEnumNumber.ComparesNumber(binary))
        {
            return false;
        }

        var precedence = GetPrecedence(binary.OperatorKind);
        emit(binary.Left, precedence);
        writer.Append($" {MapBinaryOperator(binary.OperatorKind)} ");
        emit(binary.Right, precedence + 1);
        return true;

        void emit(Expression operand, int bare)
        {
            var number = operand is LiteralExpression ? null : ClrEnumNumber.Compared(operand.Type);
            writer.Append(number is null ? "" : $"(({number})");
            EmitSubExpression(operand, number is null ? bare : PrefixPrecedence, writer, diagnostics);
            writer.Append(number is null ? "" : ")");
        }
    }

    private static bool EmitAbsentEntry(Expression value, IMistType? target, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(target is null || !OptionalUnion.IsVoid(TypeNameEmitter.Closed(value.Type))
            || !OptionalUnion.IsOptional(Unaliased(TypeNameEmitter.Closed(target))))
        {
            return false;
        }

        var absent = $"default({TypeNameEmitter.Emit(target)})";
        if(value is LocalReferenceExpression or VoidLiteralExpression)
        {
            writer.Append(absent);
            return true;
        }

        writer.Append("(");
        EmitSubExpression(value, RelationalPrecedence, writer, diagnostics);
        writer.Append($" is var _ ? {absent} : {absent})");
        return true;
    }

    private static bool EmitOptionalUnionEntry(Expression value, IMistType? target, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var operand = value is ImplicitConversionExpression { Operator: null } conversion ? conversion.Operand : value;
        if(target is null || UnknownUnions.Carrier(target) is not { } carrier
            || carrier.Constituents.FirstOrDefault(OptionalUnion.IsVoid) is not { } absent
            || OptionalUnion.InnerType(TypeNameEmitter.Closed(operand.Type)) is not { } payload
            || (SlotPredicates.EnteringPresent(operand, payload, "") ?? UnionEntry.Entering(payload, carrier, "")) is null)
        {
            return false;
        }

        var absence = new VoidLiteralExpression(value.Node, VoidReading.Singleton, absent);
        if(operand is VoidLiteralExpression)
        {
            EmitEntering(absence, carrier, writer, diagnostics);
            return true;
        }

        var present = TemporaryName();
        writer.Append("(");
        EmitSubExpression(operand, RelationalPrecedence, writer, diagnostics);
        writer.Append($" is {{ }} {present} ? {SlotPredicates.EnteringPresent(operand, payload, present) ?? UnionEntry.Entering(payload, carrier, present)} : ");
        EmitEntering(absence, carrier, writer, diagnostics);
        writer.Append(")");
        return true;
    }

    private static bool EmitNullableCarrierEntry(Expression value, IMistType? target, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var read = value is ImplicitConversionExpression { Operator: null } conversion ? conversion.Operand : value;
        if(target is null || UnknownUnions.Carrier(target) is not { } carrier
            || carrier.Constituents.FirstOrDefault(OptionalUnion.IsVoid) is not { } absent
            || NullableCarriers.Of(read) is not { } selected)
        {
            return false;
        }

        var present = TemporaryName();
        var entered = EnteringBase(selected, carrier) is var (opening, closing) ? $"{opening}{present}{closing}" : present;
        writer.Append("(");
        EmitSubExpression(read, RelationalPrecedence, writer, diagnostics);
        writer.Append($" is {{ }} {present} ? ({TypeNameEmitter.Emit(carrier)}){entered} : ");
        EmitEntering(new VoidLiteralExpression(value.Node, VoidReading.Singleton, absent), carrier, writer, diagnostics);
        writer.Append(")");
        return true;
    }

    private sealed class ReleasingScope(IReadOnlySet<TypeParameter>? outer) : IDisposable
    {
        public void Dispose()
        {
            released = outer;
        }
    }

    private static void EmitTupleLiteral(
        TupleLiteralExpression tupleLiteral,
        CSharpWriter writer,
        DiagnosticBag diagnostics,
        IReadOnlyList<IMistType>? slots)
    {
        if(tupleLiteral.UnionEntry is { } entry)
        {
            var factory = UnionEntry.Factory(entry.Constituent, entry.Target);
            writer.Append(factory is not null ? $"{factory}(" : $"(({TypeNameEmitter.Emit(entry.Constituent)})");
        }

        writer.Append(tupleLiteral.Elements.Count > 1 ? "(" : $"new {TypeNameEmitter.Emit(tupleLiteral.Type)}(");
        var inferred = IsInferredElement(tupleLiteral);
        var typeless = inferred || IsUntargeted(tupleLiteral);

        for(var i = 0; i < tupleLiteral.Elements.Count; i++)
        {
            if(i > 0)
            {
                writer.Append(", ");
            }

            if(tupleLiteral.ElementNames.Count > i && tupleLiteral.ElementNames[i] is { } name)
            {
                writer.Append($"{IdentifierSpelling.Of(name)}: ");
            }

            var (element, slot) = (tupleLiteral.Elements[i], slots?[i] ?? Retyped(tupleLiteral, i));
            using var viewed = ThroughElement(element, slot);
            using var spelled = inferred ? SpellingSlots(element) : typeless ? WithoutTarget(element) : null;
            var cast = (typeless ? Typed(element, slot ?? element.Type) : null) ?? (inferred ? SlotCast(element, slot) : null)
                ?? (DynamicOperands.TypeInGeneric(element) is { } typed ? ($"({typed})(", ")")
                    : slot is not null && RefStructs.Is(element.Type) && UnionEntry.CopiesBase(element.Type, OptionalUnion.InnerType(slot) ?? slot)
                    ? ($"(({TypeNameEmitter.Emit(slot)})", ")") : null);
            writer.Append(cast?.Opening ?? "");
            EmitArgumentHandoff(element, slot, "", () => EmitCoerced(element, slot, writer, diagnostics), writer);
            writer.Append(cast?.Closing ?? "");
        }

        writer.Append(")");

        if(tupleLiteral.UnionEntry is not null)
        {
            writer.Append(")");
        }
    }
}