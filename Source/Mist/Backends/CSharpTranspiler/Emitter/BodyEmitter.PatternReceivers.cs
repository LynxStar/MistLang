using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    [ThreadStatic]
    private static BindingCopies? bindingCopies;

    internal static (bool ReadReceiver, bool CopyBindings, bool CopyOptional, bool RetainOptional) SwitchPatternReceiver(SwitchExpression selection)
    {
        var subject = selection.Scrutinee.Type;
        if(IsOptionalBoxedStruct(subject))
        {
            var copy = selection.Arms.Any(arm => ReadsPatternMembers(arm.Pattern));
            return (false, copy, copy, copy && selection.Arms.Any(arm => RetainsOptionalSubject(arm.Pattern, subject)));
        }

        if(!IsBoxedStruct(subject) || !selection.Arms.Any(arm => ReadsPatternMembers(arm.Pattern)))
        {
            return (false, false, false, false);
        }

        var snapshots = selection.Arms.Any(arm => (arm.Guard is { } guard && !IsCSharpConstant(guard))
            || BooleanPatternConditions.ContainsCondition(arm.Pattern, subject, subject)
            || EnumVariantTested(arm.Pattern) is not null || Evaluated(arm.Pattern).Count > 0);
        return (!snapshots && PatternReceiver(selection.Scrutinee) is not null, true, false, false);
    }

    private static void EmitSwitchGuard(Expression guard, string guardLead, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        writer.Append(guardLead);
        if(guardLead == " when ")
        {
            // A C# constant-true guard subsumes later patterns; Mist checks them as guarded arms.
            writer.Append("new bool?(true).GetValueOrDefault() && ");
        }

        EmitCondition(guard, GetPrecedence(BinaryOperatorKind.LogicalAnd), writer, diagnostics);
    }

    internal static bool IsCSharpConstant(Expression expression)
    {
        return expression switch
        {
            LiteralExpression { Value: null or bool or char or string or sbyte or byte or short or ushort or int or uint or long or ulong or float or double or decimal } => true,
            UnaryExpression { Operator: null or { Modifiers.IsIntrinsic: true } } unary => IsCSharpConstant(unary.Operand),
            BinaryExpression { Operator: null or { Modifiers.IsIntrinsic: true } } binary =>
                IsCSharpConstant(binary.Left) && IsCSharpConstant(binary.Right)
                && !InvariantCulture.Concatenates(binary) && !ConstantArithmetic.DividesByZero(binary),
            DefaultExpression value => TypeNameEmitter.Closed(value.Type) is ConcreteType { IsIntrinsic: true } type
                && IsScalarConstantType(type),
            CastExpression { IsConditional: false, Operator: null or { Modifiers.IsIntrinsic: true } } cast =>
                IsScalarConstantType(cast.Type) && IsCSharpConstant(cast.Operand),
            ImplicitConversionExpression { Operator: null or { Modifiers.IsIntrinsic: true } } conversion =>
                IsScalarConstantType(conversion.Type) && IsCSharpConstant(conversion.Operand),
            _ => ClrConstant.Of(expression) is not null,
        };
    }

    private static bool IsScalarConstantType(IMistType type)
    {
        return IntegralConstant.IsIntegral(type)
            || (ClrSpelling.MetadataName(type) ?? type.FullyQualifiedName)
                is "System.Boolean" or "System.Char" or "System.Single" or "System.Double" or "System.Decimal" or "System.String";
    }

    internal static void EmitScrutinee(
        Expression scrutinee, int precedence, CSharpWriter writer, DiagnosticBag diagnostics,
        bool readReceiver = false, bool copyOptional = false, bool retainOptional = false, IEnumerable<Pattern>? tested = null)
    {
        using var copied = CopyingView(scrutinee);

        if(retainOptional)
        {
            var original = TemporaryName();
            writer.Append("(");
            EmitSubExpression(scrutinee, SwitchPrecedence + 1, writer, diagnostics);
            writer.Append($" switch {{ var {original} => ({original}?.{SlotBases.Copy}, {original}?.{SlotBases.Copy}) }})");
            return;
        }

        if(copyOptional)
        {
            EmitSubExpression(scrutinee, PostfixPrecedence, writer, diagnostics);
            writer.Append($"?.{SlotBases.Copy}");
            return;
        }

        if(readReceiver && PatternReceiver(scrutinee) is { } receiver)
        {
            writer.Append(BoxedLocal(receiver));
            return;
        }

        // C# rejects a negated type test when the closing makes the projected slot statically that value type.
        var projectedTest = inReplacementValue && tested?.FirstOrDefault() is TypeTestPattern or NegatedPattern { Operand: TypeTestPattern }
            && scrutinee is MemberAccessExpression access && MissingPackElements.AfterOpenPack(access) is not null;
        if(projectedTest || (scrutinee.Type is UnionType && TypeNameEmitter.Closed(scrutinee.Type) is not UnionType))
        {
            writer.Append("((object)");
            EmitSubExpression(scrutinee, PrefixPrecedence, writer, diagnostics);
            writer.Append(")");
            return;
        }

        if(EmitStatically(scrutinee, precedence, tested ?? [], writer, diagnostics))
        {
            return;
        }

        if(scrutinee is not SwitchExpression && OpensRead(scrutinee.Type, tested ?? []) && DynamicOperands.Is(scrutinee))
        {
            writer.Append(OpenedRead(RenderAt(scrutinee, PrefixPrecedence, diagnostics), scrutinee.Type, tested ?? []));
            return;
        }

        EmitLiftedCarrier(scrutinee, precedence, writer, diagnostics);
    }

    private static LocalReferenceExpression? PatternReceiver(Expression scrutinee)
    {
        return scrutinee is LocalReferenceExpression local && IsBoxedStruct(local.Type) && SlotBases.Copies(local)
            && !local.Local.IsRef && local.Local.Parameter?.Modifier.Direction is null or ByRefDirection.None
            ? local
            : null;
    }

    private static bool ReadsPatternMembers(Pattern pattern)
    {
        return SlotBases.WithRefinements(pattern).Any(node => node is PropertyPattern { Subpatterns.Count: > 0 });
    }

    private static bool IsBoxedStruct(IMistType? type)
    {
        return SlotBases.Answered(type) is { } based && SlotBases.IsCopied(based);
    }

    private static bool IsOptionalBoxedStruct(IMistType? type)
    {
        return IsBoxedStruct(OptionalPatternSubject(type));
    }

    internal static IMistType? OptionalPatternSubject(IMistType? type)
    {
        return type is null ? null : OptionalUnion.InnerType(Unaliased(TypeNameEmitter.Closed(type)));
    }

    private static void EmitStoredElementPattern(
        Pattern pattern, List<HoistedTest>? hoisted, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var element = matchedSubject;
        var optional = IsOptionalBoxedStruct(element);
        if((!optional && !IsBoxedStruct(element)) || !ReadsPatternMembers(pattern)
            || (optional && BooleanPatternConditions.Requires(pattern, element, patternSubject)))
        {
            EmitPattern(pattern, 0, hoisted, writer, diagnostics);
            return;
        }

        var acceptsAbsence = optional && MatchesAbsentElement(pattern);
        var copied = pattern;
        if(optional && pattern is ConjunctionPattern)
        {
            var parts = Conjuncts(pattern).ToArray();
            var detached = parts.Where(part => BindsOptionalSubject(part)
                || (hoisted is not null && (GuardsOptionalReceiver(part, element, patternSubject)
                    || (acceptsAbsence && BooleanPatternConditions.Requires(part, element, patternSubject))))).ToArray();
            foreach(var part in detached)
            {
                EmitPattern(part, ConjunctionPrecedence, hoisted, writer, diagnostics);
                writer.Append(" and ");
            }

            if(detached.Length > 0)
            {
                var members = parts.Except(detached).ToArray();
                copied = members.Length switch
                {
                    0 => new CatchAllPattern(pattern.Node, pattern.NarrowedType, null),
                    1 => members[0],
                    _ => new ConjunctionPattern(pattern.Node, pattern.NarrowedType, members),
                };
            }
        }

        if(!ReadsPatternMembers(copied))
        {
            EmitPattern(copied, ConjunctionPrecedence, hoisted, writer, diagnostics);
            return;
        }

        // Capture bindings from the copy after its structural reads.
        using var bindings = BindingCopies.Ensure(hoisted);
        writer.Append(acceptsAbsence ? $"(null or {{ {SlotBases.Copy}: " : $"{{ {SlotBases.Copy}: ");
        EmitPattern(copied, 0, hoisted, writer, diagnostics);
        writer.Append(acceptsAbsence ? " })" : " }");
    }

    private static bool MatchesAbsentElement(Pattern pattern)
    {
        return pattern switch
        {
            TypeTestPattern test => test.TestsAbsence,
            CatchAllPattern => true,
            NegatedPattern negated => !MatchesAbsentElement(negated.Operand),
            ConjunctionPattern conjunction => conjunction.Operands.All(MatchesAbsentElement),
            DisjunctionPattern disjunction => disjunction.Operands.Any(MatchesAbsentElement),
            _ => false,
        };
    }

    private static bool RetainsOptionalSubject(Pattern pattern, IMistType subject)
    {
        return GuardsOptionalReceiver(pattern, subject) || Conjuncts(pattern).Any(BindsOptionalSubject);
    }

    private static bool GuardsOptionalReceiver(Pattern pattern, IMistType subject)
    {
        return Conjuncts(pattern).Any(operand => GuardsOptionalReceiver(operand, subject, subject));
    }

    private static bool GuardsOptionalReceiver(Pattern operand, IMistType? subject, IMistType? comparisonSubject)
    {
        return IsOptionalBoxedStruct(SlotBases.NarrowedSubject(operand) ?? subject)
            && BooleanPatternConditions.Requires(operand, subject, comparisonSubject) && ReadsPatternMembers(operand);
    }

    private static bool BindsOptionalSubject(Pattern pattern)
    {
        return pattern is CatchAllPattern { Binding: { } binding } && !binding.IsDiscard && IsOptionalBoxedStruct(binding.Type);
    }

    private static (Pattern Members, string? Original, string? GuardReceiver) OptionalReceiverPatterns(Pattern pattern, IMistType subject, bool retain)
    {
        if(!retain)
        {
            return (pattern, null, null);
        }

        var operands = Conjuncts(pattern).ToArray();
        var original = operands.Where(BindsOptionalSubject).Select(operand => $"var {LocalNames.Of(operand.Binding!)}").ToList();
        var guardReceiver = GuardsOptionalReceiver(pattern, subject) ? TemporaryName() : null;
        if(guardReceiver is not null)
        {
            original.Add($"var {guardReceiver}");
        }

        var members = operands.Where(operand => !BindsOptionalSubject(operand)).ToArray();
        return (members.Length switch
        {
            0 => new CatchAllPattern(pattern.Node, pattern.NarrowedType, null),
            1 => members[0],
            _ when members.Length == operands.Length => pattern,
            _ => new ConjunctionPattern(pattern.Node, pattern.NarrowedType, members),
        }, original.Count == 0 ? "_" : string.Join(" and ", original), guardReceiver);
    }

    internal static bool UnboxesForMemberReads(ConjunctionPattern pattern, IMistType? subject)
    {
        return BoxedMemberTest(pattern, subject) is not null;
    }

    private static (Pattern[] Operands, int Index, ConstructedType Closing)? BoxedMemberTest(Pattern pattern, IMistType? subject)
    {
        if(copiedOptionalSubject || (subject is not null && TypeNameEmitter.IsValueKind(subject)))
        {
            return null;
        }

        var operands = Conjuncts(pattern).ToArray();
        for(var index = 0; index < operands.Length; index++)
        {
            if(PatternTypeTest(operands[index]) is not { TestsAbsence: false, NarrowedType: var tested } || !TypeNameEmitter.IsValueKind(tested))
            {
                continue;
            }

            return SlotBases.Answered(tested) is { } based && SlotBases.IsCopied(based) && operands.Skip(index).Any(ReadsPatternMembers)
                ? (operands, index, based)
                : null;
        }

        return null;
    }

    private static IEnumerable<Pattern> Conjuncts(Pattern pattern)
    {
        return pattern is ConjunctionPattern conjunction ? conjunction.Operands.SelectMany(Conjuncts) : [pattern];
    }

    private static void EmitBoxedPatternState(LocalVariable? binding, List<HoistedTest>? hoisted, CSharpWriter writer)
    {
        if(hoisted is null || binding is not { IsRef: false } || LocalNames.Designation(binding) == "_"
            || matchedSubject is null || !TypeNameEmitter.IsReferenceKind(OptionalPatternSubject(matchedSubject) ?? matchedSubject)
            || !ConstructionLowering.TracksStructFields(TypeNameEmitter.Closed(binding.Type)))
        {
            return;
        }

        var box = TemporaryName();
        var state = ConstructionLowering.BindLocalState(binding);
        writer.Append($"var {box} and ");
        hoisted.Add(new HoistedTest($"{BoxedReceiverState(box)}.Copy() is var {state}", Binds: true));
    }

    private static bool EmitBoxedMemberPattern(Pattern pattern, List<HoistedTest>? hoisted, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(BoxedMemberTest(pattern, matchedSubject) is not { } test)
        {
            return false;
        }

        if(test.Index > 0)
        {
            writer.Append("(");
            for(var index = 0; index < test.Index; index++)
            {
                EmitPattern(test.Operands[index], ConjunctionPrecedence, hoisted, writer, diagnostics);
                writer.Append(" and ");
            }
        }

        writer.Append($"{SlotBases.Spelled(test.Closing)} {{ {SlotBases.Copy}: ");
        using var subject = Subject(patternSubject, test.Closing);
        using var bindings = BindingCopies.Ensure(hoisted);
        var inner = pattern is ConjunctionPattern
            ? new ConjunctionPattern(pattern.Node, pattern.NarrowedType, test.Operands[test.Index..])
            : pattern;
        EmitPattern(inner, 0, hoisted, writer, diagnostics);
        writer.Append(test.Index == 0 ? " }" : " })");
        return true;
    }

    private static HoistedTest RenderBooleanPatternGuard(Pattern pattern, string bound, List<HoistedTest> hoisted, DiagnosticBag diagnostics)
    {
        var subject = SlotBases.NarrowedSubject(pattern) ?? matchedSubject;
        var optional = IsOptionalBoxedStruct(subject);
        var copies = ReferenceEquals(bindingCopies?.Tests, hoisted) ? bindingCopies : null;
        var snapshot = !copiedOptionalSubject && copies is not null && IsBoxedStruct(subject) ? TemporaryName() : null;
        var receiver = optional ? copies?.OptionalGuardReceiver ?? bound : snapshot ?? bound;
        var condition = BooleanPatternConditions.Render(pattern, receiver, subject,
            (nested, value) => RenderPatternCondition(nested, value, diagnostics), expression => Render(expression, diagnostics),
            typeTest => TestedType(typeTest.NarrowedType, typeTest.Node, diagnostics));
        return new HoistedTest(snapshot is null ? condition : $"({bound}.{SlotBases.Copy} is var {snapshot} && {condition})", ReadsSlot(pattern));
    }

    internal static string BooleanPatternReceiver(Pattern pattern, string value, IMistType? subject)
    {
        return IsOptionalBoxedStruct(subject) && ReadsPatternMembers(pattern) ? $"{value}?.{SlotBases.Copy}" : value;
    }

    private static string? DeferPatternCopy(LocalVariable? binding, List<HoistedTest>? hoisted, string declaration = "var")
    {
        if(bindingCopies is not { } copies || !ReferenceEquals(copies.Tests, hoisted) || binding is null
            || LocalNames.PatternLocation(binding) is not null || !IsBoxedStruct(binding.Type))
        {
            return null;
        }

        var receiver = TemporaryName();
        copies.Add(receiver, new HoistedTest($"{receiver}.{SlotBases.Copy} is {declaration} {LocalNames.Of(binding)}"));
        return receiver;
    }

    private static string? BindPresentOnly(LocalVariable? binding, IMistType tested, List<HoistedTest>? hoisted)
    {
        if(hoisted is null || binding is null or { IsDiscard: true } || LocalNames.PatternLocation(binding) is not null
            || TypeNameEmitter.PresentOnly(tested) is not { } present || !TypeNameEmitter.IsValueKind(present))
        {
            return null;
        }

        var held = TemporaryName();
        hoisted.Add(new HoistedTest($"({TypeNameEmitter.Emit(binding.Type)}){held} is var {LocalNames.Designation(binding)}"));
        return held;
    }

    private sealed class BindingCopies : IDisposable
    {
        private readonly BindingCopies? previous = bindingCopies;
        private readonly List<(string Receiver, HoistedTest Test)> copies = [];

        public BindingCopies(List<HoistedTest> tests, string? optionalGuardReceiver = null)
        {
            OptionalGuardReceiver = optionalGuardReceiver;
            Tests = tests;
            bindingCopies = this;
        }

        public List<HoistedTest> Tests { get; }

        public string? OptionalGuardReceiver { get; }

        public static BindingCopies? Ensure(List<HoistedTest>? tests)
        {
            return tests is not null && !ReferenceEquals(bindingCopies?.Tests, tests) ? new BindingCopies(tests) : null;
        }

        public void Add(string receiver, HoistedTest copy)
        {
            copies.Add((receiver, copy));
        }

        public void Place(string receiver)
        {
            Tests.AddRange(copies.Where(copy => copy.Receiver == receiver).Select(copy => copy.Test));
            _ = copies.RemoveAll(copy => copy.Receiver == receiver);
        }

        public void Dispose()
        {
            Tests.InsertRange(0, copies.Select(copy => copy.Test));
            bindingCopies = previous;
        }
    }
}