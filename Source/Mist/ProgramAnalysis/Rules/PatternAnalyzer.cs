using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// Indeterminate inputs admit tests; an unsealed class may gain abstract conformance through a derivation.
/// Purity checks follow every hidden target parameter's closing, including forwarded enclosing parameters;
/// <see cref="ProgramAnalysisDiagnostics.PureFunctionTypeUntestableClosing"/> owns the erased-test rationale.
/// </summary>
internal sealed class PatternAnalyzer : IProgramAnalyzer
{
    public string Id => "pattern-checking";

    public void Analyze(AnalysisContext context)
    {
        var tests = new ErasedTests();

        foreach(var node in context.Nodes)
        {
            switch(node)
            {
                case IsPatternExpression test:
                    Judge(context, test.Pattern, test.Scrutinee.Type, test.Scrutinee, tests, asks: true);
                    break;

                case SwitchExpression switchExpression:
                    foreach(var arm in switchExpression.Arms)
                    {
                        Judge(context, arm.Pattern, switchExpression.Scrutinee.Type, switchExpression.Scrutinee, tests);
                    }

                    JudgeUnreachable(context, switchExpression);
                    break;

                case AsExpression { Kind: AsConversionKind.Narrowing or AsConversionKind.UnionExtraction } converted:
                    Note(tests, converted.Operand.Type, converted.TargetType);
                    break;

                case CastExpression cast when CastAnalyzer.Tests(context, cast):
                    Note(tests, cast.Operand.Type, cast.TargetType);
                    break;
            }
        }

        JudgeClosings(context, tests);
    }

    private static void Judge(AnalysisContext context, Pattern root, IMistType input, Expression about, ErasedTests tests, bool asks = false)
    {
        var isSettled = root.IsFailed;

        foreach(var (pattern, flowing, isNamed) in Flatten(root, input, context.Model.TypeInterner))
        {
            isSettled |= FlagPatterns.Type(flowing) is not null;

            switch(pattern)
            {
                case TypeTestPattern test:
                    Note(tests, flowing, test.NarrowedType);
                    isSettled |= JudgeTypeTest(context, test, flowing, about, asksOnly: asks && test.Binding is null && ReferenceEquals(test, root));
                    break;

                case ComparisonPattern comparison:
                    isSettled |= JudgeComparison(context, comparison, flowing, about, isNamed);
                    break;
            }
        }

        if(!isSettled && MatchesNothing(root, input))
        {
            context.Report(ProgramAnalysisDiagnostics.PatternMatchesNoValue, root.Node, [about], DiagnosticSnapshot.Type(input));
        }
    }

    /// <summary>
    /// A type test alone is left to its own judgement, and an empty refinement to its declaration. A conjunction is read
    /// again from each operand that settles the type of the value: a type test, or over <c>unknown</c> the first constant,
    /// since C# matches it only with a value of its own type and converts the later constants to that type. The operands
    /// before it are left out, as they were asked of the wider type. Member spaces give each declaration one
    /// value, but separate reads of a getter can yield different values within a single pattern.
    /// </summary>
    internal static bool MatchesNothing(Pattern pattern, IMistType input)
    {
        return pattern is not TypeTestPattern
            && !ReadsProperty(pattern)
            && (MatchedValues.IsEmpty(pattern, input)
                || (pattern is TuplePattern { MatchesByElement: true } tuple && tuple.Elements.Any(element => MatchesNothing(element, UnknownType.Instance)))
                || (pattern is ConjunctionPattern conjunction && Settled(conjunction, input).Any(rest => MatchedValues.IsEmpty(rest, rest.NarrowedType))));
    }

    private static bool ReadsProperty(Pattern pattern)
    {
        return pattern switch
        {
            PropertyPattern property => property.Subpatterns.Any(part => part.Member is PropertyResult || ReadsProperty(part.Pattern))
                || (property.TypeTest is { } test && ReadsProperty(test)),
            TypeTestPattern { Refinement: { } refinement } => ReadsProperty(refinement),
            ConjunctionPattern conjunction => conjunction.Operands.Any(ReadsProperty),
            DisjunctionPattern disjunction => disjunction.Operands.Any(ReadsProperty),
            NegatedPattern negated => ReadsProperty(negated.Operand),
            TuplePattern tuple => tuple.Elements.Any(ReadsProperty),
            ListPattern list => list.Elements.Any(element => element.Subpattern is { } part && ReadsProperty(part)),
            _ => false,
        };
    }

    private static IEnumerable<ConjunctionPattern> Settled(ConjunctionPattern conjunction, IMistType input)
    {
        var operands = Operands(conjunction).ToList();
        var read = new HashSet<IMistType>(ReferenceEqualityComparer.Instance);
        var isOpen = input is UnknownType;

        for(var i = 0; i < operands.Count; i++)
        {
            var settled = operands[i] switch
            {
                TypeTestPattern { TestsAbsence: false } test => test.NarrowedType,
                ComparisonPattern comparison when isOpen => comparison.Bound.Type,
                _ => null,
            };

            isOpen &= operands[i] is NegatedPattern or CatchAllPattern;

            if(settled is not null && read.Add(settled))
            {
                yield return new ConjunctionPattern(conjunction.Node, settled, operands[i..]);
            }
        }
    }

    private static IEnumerable<Pattern> Operands(ConjunctionPattern conjunction)
    {
        return conjunction.Operands.SelectMany(operand => operand is ConjunctionPattern nested ? Operands(nested) : [operand]);
    }

    private static IEnumerable<(Pattern Pattern, IMistType Input, bool IsNamed)> Flatten(
        Pattern pattern, IMistType input, TypeInterner interner, UnionType? conjunctionInput = null, IMistType? named = null)
    {
        yield return named is not null && IsLiteral(pattern) ? (pattern, named, true) : (pattern, TestInput(pattern, input, conjunctionInput), false);

        var nested = pattern switch
        {
            TypeTestPattern { Refinement: { } refinement } test
                when Comparability.Misordered(refinement) is null && Comparability.Mismatched(refinement, interner) is null
                => Flatten(refinement, test.NarrowedType, interner),
            ConjunctionPattern conjunction => Conjuncts(conjunction, input, interner, conjunctionInput ?? input as UnionType, named),
            DisjunctionPattern disjunction => disjunction.Operands.SelectMany(operand => Flatten(operand, input, interner, conjunctionInput, named)),
            NegatedPattern negated => Flatten(negated.Operand, input, interner, conjunctionInput, named),
            PropertyPattern property
                => (property.TypeTest is { } typeTest ? Flatten(typeTest, input, interner, conjunctionInput) : [])
                    .Concat(property.Subpatterns.SelectMany(subpattern => Flatten(subpattern.Pattern, subpattern.MemberType, interner))),
            TuplePattern tuple when ElementInputs(tuple, input) is { } elements && elements.Count == tuple.Elements.Count
                => tuple.Elements.SelectMany((element, i) => Flatten(element, elements[i], interner)),
            ListPattern list => list.Elements.SelectMany(element => element is { Subpattern: { } subpattern, ScrutineeType: { } scrutinee }
                ? Flatten(subpattern, scrutinee, interner)
                : []),
            _ => [],
        };

        foreach(var entry in nested)
        {
            yield return entry;
        }
    }

    internal static IMistType TestInput(Pattern pattern, IMistType input, UnionType? conjunctionInput)
    {
        return conjunctionInput is not null
            && pattern is TypeTestPattern test
            && (Definition(ConversionRelation.Unrefined(input)) is AbstractType
                || Definition(ConversionRelation.Unrefined(test.NarrowedType)) is AbstractType)
            && HeldValueMightMatch(input, test.NarrowedType)
            && conjunctionInput.Constituents.Any(constituent =>
                ReferenceEquals(constituent, test.NarrowedType) || ConversionRelation.IsIdentity(constituent, test.NarrowedType))
            ? conjunctionInput
            : input;
    }

    private static IEnumerable<(Pattern Pattern, IMistType Input, bool IsNamed)> Conjuncts(
        ConjunctionPattern conjunction, IMistType input, TypeInterner interner, UnionType? conjunctionInput, IMistType? named)
    {
        var narrowed = input;

        foreach(var operand in conjunction.Operands)
        {
            foreach(var entry in Flatten(operand, narrowed, interner, conjunctionInput, narrowed is TypeParameter ? named : null))
            {
                yield return entry;
            }

            named = Named(operand) ?? named;

            if(ConversionRelation.IsWithin(operand.NarrowedType, narrowed))
            {
                narrowed = operand.NarrowedType;
            }
        }
    }

    /// <summary>
    /// The type a test names, which a constant after it in one conjunction is compared at. Over a type parameter the
    /// input itself stays open, since closing the parameter with a union leaves a later type test answerable, while C#
    /// converts the constant to the named type whatever the closing is. It is refused only where C# is certain to.
    /// </summary>
    private static IMistType? Named(Pattern pattern)
    {
        return pattern switch
        {
            TypeTestPattern { TestsAbsence: false, IsFailed: false, NarrowedType: not UnionType } test => test.NarrowedType,
            PropertyPattern { TypeTest: { } heading } => Named(heading),
            ConjunctionPattern every => every.Operands.Select(Named).LastOrDefault(named => named is not null),
            _ => null,
        };
    }

    private static bool IsLiteral(Pattern pattern)
    {
        return pattern is ComparisonPattern { Bound: LiteralExpression or UnaryExpression { OperatorKind: UnaryOperatorKind.Negate, Operand: LiteralExpression } };
    }

    private static void Note(ErasedTests tests, IMistType from, IMistType to)
    {
        foreach(var parameter in CastAnalyzer.HiddenParameters(from, to))
        {
            _ = tests.Purity.TryAdd(parameter, new TypeTest(parameter, from, to));
        }

        if(OptionalUnion.IsVoid(to) || ConversionRelation.IsWithinAsItself(from, to))
        {
            return;
        }

        foreach(var parameter in CastAnalyzer.TypeParameters(from).Concat(CastAnalyzer.TypeParameters(to)))
        {
            _ = tests.Ownership.TryAdd(parameter, new TypeTest(parameter, from, to));
        }
    }

    private static void FollowClosings(Dictionary<TypeParameter, TypeTest> tests, IReadOnlyList<TypeArgumentClosing> forwarding)
    {
        for(var grew = tests.Count > 0; grew;)
        {
            grew = false;
            foreach(var closing in forwarding)
            {
                if(tests.TryGetValue(closing.Parameter, out var test))
                {
                    grew |= CastAnalyzer.TypeParameters(closing.Argument).Aggregate(false, (added, forwarded) => tests.TryAdd(forwarded, test) || added);
                }
            }
        }
    }

    private static void JudgeClosings(AnalysisContext context, ErasedTests tests)
    {
        var registry = context.Model.ConstructorConstraintClosures;
        var forwarding = registry.Closings.Concat(registry.OpenClosings).ToList();
        FollowClosings(tests.Purity, forwarding);
        FollowClosings(tests.Ownership, forwarding);

        var reported = new HashSet<(object, TypeParameter)>();

        foreach(var closing in registry.Closings)
        {
            if(tests.Ownership.TryGetValue(closing.Parameter, out var checkedType) && TypeIdentity.HasQualification(closing.Argument)
                && reported.Add((closing.Node, closing.Parameter)))
            {
                context.Report(ProgramAnalysisDiagnostics.UntestableElementQualification, closing.Node, [],
                    DiagnosticSnapshot.Type(checkedType.From), DiagnosticSnapshot.Type(checkedType.To));
            }

            if(!tests.Purity.TryGetValue(closing.Parameter, out var test)
                || CastAnalyzer.PureFunctionIn(closing.Argument) is not { } promised
                || !reported.Add((closing.Node, closing.Parameter)))
            {
                continue;
            }

            context.Report(
                ProgramAnalysisDiagnostics.PureFunctionTypeUntestableClosing, closing.Node, [],
                new NameValue(closing.Parameter.Name), new NameValue(GenericName(closing.Parameter, context)), DiagnosticSnapshot.Type(closing.Argument),
                new NameValue(GenericName(test.Parameter, context)), DiagnosticSnapshot.Type(test.From), DiagnosticSnapshot.Type(test.To), DiagnosticSnapshot.Type(promised));
        }
    }

    private static string GenericName(TypeParameter parameter, AnalysisContext context)
    {
        if(parameter.DeclaringType is MemberType type)
        {
            var method = type.MethodsList.Find(candidate => candidate.TypeParametersList.Exists(own => ReferenceEquals(own, parameter)));

            return method is null ? TypeDisplay.Mist(type) : $"{TypeDisplay.Mist(type)}.{method.Name}";
        }

        var extension = context.Extensions
            .SelectMany(block => block.MethodsList)
            .FirstOrDefault(candidate => candidate.TypeParametersList.Exists(own => ReferenceEquals(own, parameter)));

        return extension?.Name ?? parameter.Name;
    }

    private static bool JudgeTypeTest(AnalysisContext context, TypeTestPattern test, IMistType input, Expression about, bool asksOnly)
    {
        var tested = test.Constituent is null or ITupleType ? test.NarrowedType : test.Constituent;
        var finding = TypeFinding(test, input, context.Model.TypeInterner, asksOnly);

        if(finding is { } descriptor)
        {
            var held = OptionalLifting.NonVoidPortion(input, context.Model.TypeInterner);
            var described = ConversionRelation.CopiesAClone(held, tested) || ConversionRelation.CopiesAClone(tested, held) ? held : input;
            context.Report(descriptor, test.Node, [about], DiagnosticSnapshot.Type(described), DiagnosticSnapshot.Type(tested));
        }

        return finding is not null;
    }

    internal static MistDiagnostic? TypeFinding(TypeTestPattern test, IMistType input, TypeInterner interner, bool asksOnly = false)
    {
        var tested = test.Constituent ?? test.NarrowedType;

        if(TypeIdentity.RequiresErasedQualification(input, test.NarrowedType))
        {
            return ProgramAnalysisDiagnostics.UntestableElementQualification;
        }

        if(CastAnalyzer.HidesPurity(input, test.NarrowedType))
        {
            return ProgramAnalysisDiagnostics.PureFunctionTypeUntestable;
        }

        if(tested is UnknownType && !Comparability.IsIndeterminate(input))
        {
            return ProgramAnalysisDiagnostics.PatternNarrowsToUnknown;
        }

        if(UnknownViews.IsClosedWithUnknown(tested) && ConversionRelation.IsWithin(input, tested))
        {
            return ProgramAnalysisDiagnostics.PatternNarrowsToUnknownClosure;
        }

        var held = OptionalLifting.NonVoidPortion(input, interner);

        if(ConversionRelation.CopiesAClone(held, tested) || ConversionRelation.CopiesAClone(tested, held)
            || (!asksOnly && !ContextKeys.IsOpen(held) && InheritedAbstracts.Withholds(held, tested))
            || (!asksOnly && SuppliedInterfaces.AreWithout(held, tested))
            || TupleClosings.Differ(test.Constituent ?? held, test.NarrowedType, interner))
        {
            return ProgramAnalysisDiagnostics.PatternNeverMatches;
        }

        return OptionalUnion.IsVoid(tested) || CanMatch(input, tested, interner) ? null : ProgramAnalysisDiagnostics.PatternNeverMatches;
    }

    internal static bool CanMatch(IMistType input, IMistType tested, TypeInterner? interner)
    {
        return input is UnionType || tested is UnionType || Comparability.IsIndeterminate(input) || Comparability.IsIndeterminate(tested)
            || Possible(input, tested, interner);
    }

    private static bool JudgeComparison(AnalysisContext context, ComparisonPattern comparison, IMistType input, Expression about, bool isNamed)
    {
        var finding = ComparisonFinding(comparison, input, context.Model.TypeInterner, isNamed);

        if(finding is { } descriptor)
        {
            var expressions = descriptor.Number == ProgramAnalysisDiagnostics.PatternNotComparable.Number ? new[] { about } : [about, comparison.Bound];
            var args = descriptor.Number == ProgramAnalysisDiagnostics.PatternNotComparable.Number
                ? new SlotValue[] { DiagnosticSnapshot.Type(input) }
                : [DiagnosticSnapshot.Type(comparison.Bound.Type), DiagnosticSnapshot.Type(input)];
            context.Report(descriptor, comparison.Node, expressions, args);
        }

        return finding is not null;
    }

    internal static MistDiagnostic? ComparisonFinding(ComparisonPattern comparison, IMistType input, TypeInterner interner, bool isNamed = false)
    {
        if(comparison.IsExactEquality && comparison.Bound.Type is not ErrorType && !Comparability.IsConstant(comparison.Bound))
        {
            return ProgramAnalysisDiagnostics.PatternBoundNotConstant;
        }

        var held = OptionalLifting.NonVoidPortion(input, interner);
        var isNewtype = ConversionRelation.CloneSourceOf(Requirement.Unrefined(held)) is not null;

        // C# compares more with an optional than Comparability lists, such as a constant with System.IComparable?.
        // Those stay silent, so an optional is refused only where C# is certain to refuse the pattern.
        if(Comparability.IsIndeterminate(held) || comparison.Bound.Type is ErrorType)
        {
            return null;
        }

        if(comparison.Bound.Type is ConstructedType { Definition: EnumType declared } && IsAnotherEnum(Requirement.Unrefined(held), declared, comparison.Bound.Type))
        {
            return ProgramAnalysisDiagnostics.PatternConstantMismatch;
        }

        if((input is UnionType || isNamed) && !isNewtype)
        {
            return OptionalFinding(comparison, held, interner);
        }

        if(!Comparability.IsConstant(comparison.Bound))
        {
            return ProgramAnalysisDiagnostics.PatternBoundNotConstant;
        }

        if(comparison.Kind == ComparisonKind.Equal)
        {
            var holds = isNewtype
                ? comparison.Bound.Type is var constant && EnumClosings.Declared(constant) is not null
                    && (EmittedEquality.Exists(held, constant, interner) || EmittedEquality.Exists(input, constant, interner))
                : Comparability.HoldsConstant(held, comparison.Bound, interner) && Comparability.Represents(held, comparison.Bound);

            return holds
                ? null
                : ProgramAnalysisDiagnostics.PatternConstantMismatch;
        }

        if(!Comparability.Supports(held))
        {
            return ProgramAnalysisDiagnostics.PatternNotComparable;
        }
        else if(!Comparability.Supports(comparison.Bound.Type) || !Comparability.Represents(held, comparison.Bound))
        {
            return ProgramAnalysisDiagnostics.PatternConstantMismatch;
        }

        return null;
    }

    private static bool IsAnotherEnum(IMistType held, EnumType declared, IMistType closing)
    {
        return EnumClosings.Declared(held) is { } own
            && (!ReferenceEquals(own, declared) || (held is ConstructedType && !ConversionRelation.IsIdentity(held, closing)));
    }

    private static MistDiagnostic? OptionalFinding(ComparisonPattern comparison, IMistType held, TypeInterner interner)
    {
        var orders = comparison.Kind != ComparisonKind.Equal;

        if(orders && !ReadsItsValue(held) && Comparability.IsReadAtRunTime(comparison.Bound))
        {
            return ProgramAnalysisDiagnostics.PatternBoundNotConstant;
        }

        var meets = Comparability.MayReach(held, comparison.Bound, interner) && Comparability.Represents(held, comparison.Bound);

        if(meets && !(orders && Comparability.IsUnordered(held)))
        {
            return null;
        }

        return orders && !Comparability.Supports(held) ? ProgramAnalysisDiagnostics.PatternNotComparable : ProgramAnalysisDiagnostics.PatternConstantMismatch;
    }

    private static bool ReadsItsValue(IMistType held)
    {
        return held is UnionType || EnumClosings.Declared(Requirement.Unrefined(held)) is { Assembly.HasMistSource: true };
    }

    private static void JudgeUnreachable(AnalysisContext context, SwitchExpression switchExpression)
    {
        var covering = new List<Pattern>();

        foreach(var arm in switchExpression.Arms)
        {
            if(ArmFinding(covering, arm.Pattern, switchExpression.Scrutinee.Type, context.Model.TypeInterner) is { } descriptor)
            {
                context.Report(descriptor, arm.Node, [switchExpression.Scrutinee]);
            }

            if(arm.Guard is null)
            {
                covering.Add(arm.Pattern);
            }
        }
    }

    internal static MistDiagnostic? ArmFinding(IReadOnlyList<Pattern> earlier, Pattern later, IMistType input, TypeInterner interner)
    {
        if(later is CatchAllPattern)
        {
            return earlier.Any(pattern => pattern is CatchAllPattern) ? ProgramAnalysisDiagnostics.SwitchArmUnreachable : null;
        }

        return (FlagPatterns.Type(input) is not null && MatchedValues.IsEmpty(later, input))
                || earlier.Any(pattern => Covers(pattern, later, input, interner)) || MatchedValues.Covered(earlier, later, input)
                || NarrowedArms.Covered(earlier, later, input, interner)
            ? ProgramAnalysisDiagnostics.SwitchArmUnreachable
            : null;
    }

    private static bool Covers(Pattern earlier, Pattern later, IMistType input, TypeInterner interner)
    {
        return earlier switch
        {
            CatchAllPattern => true,
            TypeTestPattern { Refinement: null } wide when later is TypeTestPattern narrow && MatchedSpaces.SameConstituent(narrow.Constituent, wide.Constituent)
                => IsAlways(
                    ConversionClassifier.Normalized(narrow.NarrowedType, interner),
                    ConversionClassifier.Normalized(wide.NarrowedType, interner)),
            ComparisonPattern { Kind: ComparisonKind.Equal, Bound: LiteralExpression { Value: { } first } wide }
                when later is ComparisonPattern { Kind: ComparisonKind.Equal, Bound: LiteralExpression { Value: { } second } narrow }
                => SameConstant(first, second) && (!HoldsSeveralTypes(input, interner) || ConversionRelation.IsIdentity(narrow.Type, wide.Type)),
            _ => false,
        };
    }

    private static bool HoldsSeveralTypes(IMistType input, TypeInterner interner)
    {
        return Requirement.Unrefined(OptionalLifting.NonVoidPortion(input, interner)) is UnknownType or TypeParameter or UnionType;
    }

    /// <summary>
    /// Whether every value a test of <paramref name="narrow"/> passes is one a test of <paramref name="wide"/>
    /// passes, which asks what the value IS: a numeric widening, an implicit operator and a clone's copy each
    /// make a second value, so they count for <see cref="ConversionClassifier"/> and not here.
    /// </summary>
    internal static bool IsAlways(IMistType narrow, IMistType wide)
    {
        return IsAlways(narrow, wide, new HashSet<string>(StringComparer.Ordinal));
    }

    private static bool IsAlways(IMistType narrow, IMistType wide, HashSet<string> visited)
    {
        narrow = ConversionRelation.Unrefined(narrow);

        if(ReferenceEquals(narrow, wide) || ConversionRelation.IsIdentity(narrow, wide) || ConversionClassifier.AgreesUpToUnknownValues(narrow, wide)
            || (wide is UnknownType && !OptionalUnion.IsVoid(narrow)))
        {
            return true;
        }

        var wider = narrow is TypeParameter parameter
            ? parameter.ConstraintsList.OfType<TypeConstraint>().Select(constraint => constraint.ConstraintType)
            : ConversionRelation.Bases(narrow);

        return visited.Add(narrow.FullyQualifiedName) && wider.Any(type => IsAlways(type, wide, visited));
    }

    private static bool SameConstant(object first, object second)
    {
        return IntegralConstant.Of(first) is { } left && IntegralConstant.Of(second) is { } right
            ? left == right
            : Equals(first, second);
    }

    private static bool Possible(IMistType input, IMistType tested, TypeInterner? interner)
    {
        if(ConversionClassifier.Classify(input, tested, interner) is ConversionKind.Identity or ConversionKind.Implicit or ConversionKind.Unclassified
            || ConversionClassifier.Classify(tested, input, interner) is ConversionKind.Identity or ConversionKind.Implicit or ConversionKind.Unclassified)
        {
            return true;
        }

        return CanShareAnAbstract(input, tested)
            || (Definition(input) is AbstractType held && Definition(tested) is AbstractType asked
                && (SlotReads.Closing(input, asked) is not null || SlotReads.Closing(tested, held) is not null));
    }

    internal static bool HeldValueMightMatch(IMistType constituent, IMistType tested)
    {
        if(ReferenceEquals(constituent, tested) || ConversionRelation.IsIdentity(constituent, tested))
        {
            return true;
        }

        if(Requirement.ValuesOf(constituent) is { } entered && Requirement.ValuesOf(tested) is { } target
            && entered.And(target).Intervals.IsEmpty)
        {
            return false;
        }

        constituent = ConversionRelation.Unrefined(constituent);
        tested = ConversionRelation.Unrefined(tested);

        return ConversionRelation.IsIdentity(constituent, tested)
            || (Definition(tested) is ClassType or AbstractType
                && (ConversionRelation.Inherits(constituent, tested)
                    || ConversionRelation.Inherits(tested, constituent)
                    || (Definition(constituent) is AbstractType && Definition(tested) is AbstractType)
                    || CanShareAnAbstract(constituent, tested)));
    }

    private static bool CanShareAnAbstract(IMistType left, IMistType right)
    {
        return MayGain(left, right) || MayGain(right, left);
    }

    private static bool MayGain(IMistType open, IMistType gained)
    {
        return Definition(gained) is AbstractType contract && IsOpenClass(open)
            && (Indexability.ArrayElement(open) is null || Underived(open, contract)
                || CastAnalyzer.TypeParameters(open).Concat(CastAnalyzer.TypeParameters(gained)).Any());
    }

    /// <summary>
    /// Whether a tuple or an array can be of <paramref name="contract"/>. Nothing derives from either, so it has the
    /// abstract types its own declaration lists, under any closing, and the interfaces .NET gives it, none of which
    /// is declared in Mist. <see cref="MayGain"/> still admits an array test that names a type parameter, which the
    /// emitted program decides when it runs.
    /// </summary>
    internal static bool Underived(IMistType held, AbstractType contract)
    {
        return contract.DeclarationNode is null || Lists(held, contract, new HashSet<IMistType>(ReferenceEqualityComparer.Instance));
    }

    private static bool Lists(IMistType type, AbstractType contract, HashSet<IMistType> seen)
    {
        return ConversionRelation.Bases(type).Any(listed => ReferenceEquals(Definition(listed), contract)
            || (seen.Add(Definition(listed)) && Lists(listed, contract, seen)));
    }

    private static bool IsOpenClass(IMistType type)
    {
        return Definition(type) is ClassType { Modifiers.IsSealed: false };
    }

    private static IMistType Definition(IMistType type)
    {
        return type is ConstructedType constructed ? constructed.Definition : type;
    }

    private static IReadOnlyList<IMistType>? ElementInputs(TuplePattern tuple, IMistType input)
    {
        return tuple.MatchesByElement ? [.. tuple.Elements.Select(_ => UnknownType.Instance)]
            : tuple.Constituent is { } constituent ? Elements(constituent)
            : tuple.OpenPack is null ? PackTupleElements.Positions(Elements(input)) : Elements(tuple.NarrowedType);
    }

    private static IReadOnlyList<IMistType>? Elements(IMistType type)
    {
        return type switch
        {
            INamedTupleType named => named.Underlying.ElementTypes,
            ITupleType tuple => tuple.ElementTypes,
            _ => null,
        };
    }

    private sealed class ErasedTests
    {
        public Dictionary<TypeParameter, TypeTest> Purity { get; } = new(ReferenceEqualityComparer.Instance);

        public Dictionary<TypeParameter, TypeTest> Ownership { get; } = new(ReferenceEqualityComparer.Instance);
    }

    private readonly record struct TypeTest(TypeParameter Parameter, IMistType From, IMistType To);
}