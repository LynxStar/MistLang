using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

/// <summary>
/// Resolves the pattern of an <c>is</c> expression, walking the same or/and/unary/primary chain the
/// grammar spells. A form not yet carried answers null, so the caller parks the whole <c>is</c>
/// unresolved rather than holding a half-bound pattern that emission would have to second-guess.
/// <para>
/// A binding is declared into the scope in effect as the pattern binds, which is the scope the caller
/// chose for it -- see <see cref="StatementBinder"/>, which makes that the guarded block's. Whether a
/// binding may be introduced at all travels down as <c>bindingsPermitted</c>: <c>or</c> and <c>not</c>
/// clear it, because matching under either establishes no value for a name to hold.
/// </para>
/// <para>
/// Grouping is NOT modelled. A parenthesized pattern binds to whatever it wraps, and emission
/// re-derives the parentheses from precedence, as it does for expressions.
/// </para>
/// </summary>
internal static partial class PatternBinder
{
    internal static Pattern? Bind(
        PatternNode node, IMistType scrutineeType, BindingContext ctx, BuilderContext context, bool scrutineeFailed = false, ResultTypes? result = null)
    {
        var matched = ctx.ResultMatch;
        ctx.ResultMatch = result;
        try
        {
            return Bind(node, scrutineeType, bindingsPermitted: true, ctx, context, scrutineeFailed);
        }
        finally
        {
            ctx.ResultMatch = matched;
        }
    }

    private static Pattern? Bind(
        PatternNode node, IMistType scrutineeType, bool bindingsPermitted, BindingContext ctx, BuilderContext context, bool scrutineeFailed)
    {
        return BindOr(node.OrPattern, scrutineeType, bindingsPermitted, ctx, context, scrutineeFailed);
    }

    private static Pattern? BindOr(
        OrPatternNode node, IMistType scrutineeType, bool bindingsPermitted, BindingContext ctx, BuilderContext context, bool scrutineeFailed)
    {
        if(OperatorBinder.IsBare(node.AndPatterns))
        {
            return BindAnd(node.Left, scrutineeType, bindingsPermitted, ctx, context, scrutineeFailed);
        }

        var operands = new List<Pattern>();

        foreach(var operand in GrammarRepetition.LeadAndRepeated(node.Left, node.AndPatterns))
        {
            if(BindAnd(operand, scrutineeType, bindingsPermitted: false, ctx, context, scrutineeFailed) is not { } bound)
            {
                return null;
            }

            operands.Add(bound);
        }

        return new DisjunctionPattern(node, scrutineeType, operands) { IsFailed = scrutineeFailed || operands.Any(operand => operand.IsFailed) };
    }

    private static Pattern? BindAnd(
        AndPatternNode node, IMistType scrutineeType, bool bindingsPermitted, BindingContext ctx, BuilderContext context, bool scrutineeFailed)
    {
        if(OperatorBinder.IsBare(node.UnaryPatterns))
        {
            return BindUnary(node.Left, scrutineeType, bindingsPermitted, ctx, context, scrutineeFailed);
        }

        return BindConjunction(node, GrammarRepetition.LeadAndRepeated(node.Left, node.UnaryPatterns), scrutineeType, bindingsPermitted, ctx, context, scrutineeFailed);
    }

    private static Pattern? BindConjunction(
        SyntaxNode node, List<UnaryPatternNode> unaryPatterns, IMistType scrutineeType, bool bindingsPermitted, BindingContext ctx, BuilderContext context, bool scrutineeFailed)
    {
        var operands = new List<Pattern>();
        var narrowed = scrutineeType;

        // Each operand sees what its predecessors proved, not the original scrutinee, so `Dog and var d`
        // binds d as Dog. C# narrows a conjunction's input the same way, and emission hands the pattern
        // straight to it -- typing d against the wider type here would put the model at odds with the C#
        // it produced.
        foreach(var operand in unaryPatterns)
        {
            if(BindUnary(operand, narrowed, bindingsPermitted, ctx, context, scrutineeFailed) is not { } bound)
            {
                return null;
            }

            operands.Add(bound);
            scrutineeFailed |= bound.IsFailed;

            if(ConversionRelation.IsWithin(bound.NarrowedType, narrowed))
            {
                narrowed = bound.NarrowedType;
            }
        }

        return new ConjunctionPattern(node, narrowed, operands)
        {
            UnionInput = scrutineeType as UnionType,
            IsFailed = scrutineeFailed || operands.Any(operand => operand.IsFailed),
        };
    }

    private static Pattern? BindUnary(
        UnaryPatternNode node, IMistType scrutineeType, bool bindingsPermitted, BindingContext ctx, BuilderContext context, bool scrutineeFailed)
    {
        return node switch
        {
            DirectPatternUnaryPatternNode direct =>
                BindPrimary(direct.Primary, scrutineeType, bindingsPermitted, ctx, context, scrutineeFailed),
            NotPatternUnaryPatternNode negated => Negate(negated, scrutineeType, ctx, context, scrutineeFailed),
            _ => null,
        };
    }

    private static Pattern? Negate(
        NotPatternUnaryPatternNode node, IMistType scrutineeType, BindingContext ctx, BuilderContext context, bool scrutineeFailed)
    {
        return BindPrimary(node.Operand, scrutineeType, bindingsPermitted: false, ctx, context, scrutineeFailed) is { } operand
            ? new NegatedPattern(node, scrutineeType, operand) { IsFailed = scrutineeFailed || operand.IsFailed }
            : null
            ;
    }

    private static Pattern? BindPrimary(
        PrimaryPatternNode node, IMistType scrutineeType, bool bindingsPermitted, BindingContext ctx, BuilderContext context, bool scrutineeFailed)
    {
        return node switch
        {
            TypePatternPrimaryPatternNode typePattern => BindNamedTypeTest(
                node, typePattern.Type, typePattern.Name, movesScrutinee: false, scrutineeType, bindingsPermitted, ctx, context, scrutineeFailed),
            MovingTypePatternPrimaryPatternNode moving => BindMovingTypeTest(node, moving, scrutineeType, bindingsPermitted, ctx, context, scrutineeFailed),
            BareTypePatternPrimaryPatternNode bareType => BindBareType(node, bareType, scrutineeType, ctx, context, scrutineeFailed),
            VarPatternPrimaryPatternNode varPattern => new CatchAllPattern(
                node, scrutineeType, Declare(node, varPattern.Name, scrutineeType, bindingsPermitted, ctx, context, scrutineeFailed))
            {
                IsFailed = scrutineeFailed,
            },
            DiscardPatternPrimaryPatternNode => new CatchAllPattern(node, scrutineeType, binding: null) { IsFailed = scrutineeFailed },
            PropertyPatternPrimaryPatternNode propertyPattern => BindPropertyPattern(propertyPattern, scrutineeType, bindingsPermitted, ctx, context, scrutineeFailed),
            TuplePositionalPatternPrimaryPatternNode tuplePattern => BindTuplePattern(tuplePattern, scrutineeType, bindingsPermitted, ctx, context, scrutineeFailed),
            ListPatternPrimaryPatternNode listPattern => BindListPattern(listPattern, scrutineeType, bindingsPermitted, ctx, context, scrutineeFailed),
            ParenthesizedPatternPrimaryPatternNode paren => Bind(paren.Inner, scrutineeType, bindingsPermitted, ctx, context, scrutineeFailed),
            ConstantPatternPrimaryPatternNode constant => BindConstant(constant, scrutineeType, context),
            EqualRelationalPatternPrimaryPatternNode equal => BindComparison(
                node, equal.Constant, ComparisonKind.Equal, scrutineeType, ctx, context),
            LessThanRelationalPatternPrimaryPatternNode lessThan => BindComparison(
                node, lessThan.Constant, ComparisonKind.LessThan, scrutineeType, ctx, context),
            GreaterThanRelationalPatternPrimaryPatternNode greaterThan => BindComparison(
                node, greaterThan.Constant, ComparisonKind.GreaterThan, scrutineeType, ctx, context),
            LessThanOrEqualRelationalPatternPrimaryPatternNode lessOrEqual => BindComparison(
                node, lessOrEqual.Constant, ComparisonKind.LessThanOrEqual, scrutineeType, ctx, context),
            GreaterThanOrEqualRelationalPatternPrimaryPatternNode greaterOrEqual => BindComparison(
                node, greaterOrEqual.Constant, ComparisonKind.GreaterThanOrEqual, scrutineeType, ctx, context),
            _ => null,
        };
    }

    /// <summary>
    /// A DOTTED bare name reads as an enum variant before it reads as a type, and that order is forced:
    /// a Mist enum variant is a VALUE, so <c>Direction.North</c> names no type at all, and resolving it
    /// as one reports an unresolved type before the value reading is ever tried. The probe therefore
    /// goes through the scope's own lookup rather than <see cref="ScopeResolver.ResolveNamedType"/>,
    /// which reports what it cannot find.
    /// <para>
    /// What comes out is an ordinary equality comparison, because that is what matching a variant IS --
    /// the same <see cref="ComparisonPattern"/> a constant pattern binds to, differing only in what the
    /// bound expression is. Emission owns the consequence: a variant lowers to a static readonly field,
    /// which C# will not admit as a constant pattern.
    /// </para>
    /// </summary>
    private static Pattern BindBareType(
        PrimaryPatternNode node,
        BareTypePatternPrimaryPatternNode bareType,
        IMistType scrutineeType,
        BindingContext ctx,
        BuilderContext context, bool scrutineeFailed)
    {
        if(bareType.Type.SingleTypeRefs.Length > 0
            && bareType.Type.SingleTypeRefs.Prepend(bareType.Type.First).Any(part =>
                EnumVariant(node, new TypeReferenceNode { First = part }, ctx, context) is { } member && FlagPatterns.Type(member.Type) is not null))
        {
            context.Diagnostics.ReportAtNodeTyped(ParserDiagnostics.ParseError, node, null,
                new TextValue("Use 'and' or 'or' between flag patterns; '|' combines flag values outside a pattern"));
            return new CatchAllPattern(node, ErrorType.Instance, null) { IsFailed = true };
        }

        if(EnumVariant(node, bareType.Type, ctx, context) is { } variant)
        {
            return new ComparisonPattern(node, scrutineeType, ComparisonKind.Equal, variant);
        }

        var values = new SlotValueBinder(ctx, context);
        var resolution = context.Resolver.ResolveWithFailure(bareType.Type, ctx.Scope, values);

        return BindTypeTest(
            node,
            CloneConversionBody.Tested(resolution.Type, scrutineeType, ctx.Scope),
            binding: null,
            scrutineeType,
            ctx,
            context,
            scrutineeFailed || resolution.IsFailed,
            values.Captures);
    }

    /// <summary>
    /// A refined tested type's predicate, bound against the type it refines. Null for a type
    /// carrying no refinement, and null when the predicate does not bind -- which the emitter must
    /// treat as a refusal rather than as an absent one, since erasing an unbound predicate would
    /// let the test succeed for every value.
    /// </summary>
    internal static Pattern? BindRefinement(IMistType tested, BindingContext ctx, BuilderContext context)
    {
        return tested is RefinedType refined ? refined.Predicate ?? Predicate(refined, ctx, context) : null;
    }

    private static Pattern? Predicate(RefinedType refined, BindingContext ctx, BuilderContext context)
    {
        RejectEqualityBounds(refined.PredicateNode, context);

        return refined.PredicateNode switch
        {
            SimpleRefinementPredicateRefinementPredicateNode simple => BindAnd(simple.Predicate, refined.BaseType, bindingsPermitted: false, ctx, context, false),
            AndPatternNode adhoc => BindAnd(adhoc, refined.BaseType, bindingsPermitted: false, ctx, context, false),
            CompoundRefinementPredicateRefinementPredicateNode compound => BindConjunction(
                compound, GrammarRepetition.LeadAndRepeated(compound.First, compound.UnaryPatterns), refined.BaseType, bindingsPermitted: false, ctx, context, false),
            _ => null,
        };
    }

    internal static Pattern? BindPredicate(AndPatternNode predicate, IMistType baseType, BindingContext ctx, BuilderContext context)
    {
        RejectEqualityBounds(predicate, context);
        return BindAnd(predicate, baseType, bindingsPermitted: false, ctx, context, false);
    }

    private static Expression? EnumVariant(
        PrimaryPatternNode node, TypeReferenceNode typeRef, BindingContext ctx, BuilderContext context)
    {
        if(typeRef is { SingleTypeRefs.Length: 0, First: NestedGenericSingleTypeRefSingleTypeRefNode { TypeArgs: null, ArrayRank: null, Optional: null } nested })
        {
            return NestedEnumVariant(node, nested, ctx, context);
        }

        if(typeRef.SingleTypeRefs.Length > 0
            || typeRef.First is not NamedSingleTypeRefSingleTypeRefNode
            { TypeArgs: null, ArrayRank: null, Optional: null } named
            || named.Name.IDENTIFIERs.IsDefaultOrEmpty)
        {
            return null;
        }

        var qualifiedName = QualifiedNameHelper.Build(named.Name);
        var lastDot = qualifiedName.LastIndexOf('.');

        if(lastDot <= 0)
        {
            return null;
        }

        var (enumName, variantName) = (qualifiedName[..lastDot], qualifiedName[(lastDot + 1)..]);

        if(ctx.Scope.Lookup(new LookupRequest(enumName, MemberVisibility.None, node))
            is not TypeResult { Type: EnumType enumType } found
            || enumType.MembersList.Find(member => member.Name == variantName) is not { } variant)
        {
            return null;
        }

        context.ProgramModel.TypeNamings.Record(enumType, ctx.Scope, node);

        var closed = context.Resolver.CloseNamed(found, ctx.Scope, enumName, node);

        return new MemberAccessExpression(
            node, new TypeReferenceExpression(node, closed), variantName, closed, member: new EnumMemberResult(variant, enumType));
    }

    private static MemberAccessExpression? NestedEnumVariant(
        PrimaryPatternNode node, NestedGenericSingleTypeRefSingleTypeRefNode named, BindingContext ctx, BuilderContext context)
    {
        if(named.Nested.IDENTIFIERs is not [.. var path, var variantName])
        {
            return null;
        }

        var owner = new QualifiedIdentifierNode { IDENTIFIER = named.Nested.IDENTIFIER, IDENTIFIERs = path, Origin = named.Nested.Origin, Span = named.Nested.Span };
        EnumMember? variant = null;
        context.Diagnostics.Withhold(() => variant = context.ProgramModel.Discarding(() => declared(closing(new SlotValueBinder(ctx, context))))).Discard();

        if(variant is null)
        {
            return null;
        }

        var values = new SlotValueBinder(ctx, context);
        var closed = closing(values);

        return new MemberAccessExpression(
            node, new TypeReferenceExpression(node, closed), variant.Name, closed, member: new EnumMemberResult(variant, EnumClosings.Declared(closed)!))
        {
            Captures = values.Captures,
        };

        IMistType closing(SlotValueBinder slots)
        {
            return context.Resolver.WithValues(slots,
                () => context.Resolver.ResolveNestedGeneric(named.Outer, named.OuterArgs, owner, null, ctx.Scope, node));
        }

        EnumMember? declared(IMistType type)
        {
            return EnumClosings.Declared(type)?.MembersList.Find(member => member.Name == variantName.Lexeme);
        }
    }

    private static Pattern BindNamedTypeTest(
        PrimaryPatternNode node, TypeReferenceNode type, Token? name, bool movesScrutinee, IMistType scrutineeType,
        bool bindingsPermitted, BindingContext ctx, BuilderContext context, bool scrutineeFailed)
    {
        var values = new SlotValueBinder(ctx, context);
        var resolution = context.Resolver.ResolveWithFailure(type, ctx.Scope, values);
        var tested = CloneConversionBody.Tested(resolution.Type, scrutineeType, ctx.Scope);
        var failed = scrutineeFailed || resolution.IsFailed;

        if(tested is NamedTupleType namedTuple && name is { } tupleName)
        {
            return BindNamedTupleDeconstruction(node, type, namedTuple, tupleName, scrutineeType, bindingsPermitted, ctx, context, failed, movesScrutinee);
        }

        var error = ctx.IsErrorPattern;
        ctx.IsErrorPattern = ResultPatterns.SelectsError(ctx.ResultMatch, tested);
        var binding = name is { } written ? Declare(node, written, tested, bindingsPermitted, ctx, context, failed, NarrowedPack(scrutineeType, tested), movesScrutinee) : null;
        ctx.IsErrorPattern = error;
        return BindTypeTest(node, tested, binding, scrutineeType, ctx, context, failed, values.Captures, movesScrutinee);
    }

    private static TypeTestPattern BindTypeTest(
        PrimaryPatternNode node,
        IMistType tested,
        LocalVariable? binding,
        IMistType scrutineeType,
        BindingContext ctx,
        BuilderContext context,
        bool isFailed = false,
        IReadOnlyList<SlotCapture>? captures = null,
        bool movesScrutinee = false)
    {
        var refinement = TestRefinement(tested, node, ctx, context);
        captures ??= [];

        if(scrutineeType is not UnionType union || OptionalUnion.IsOptional(union))
        {
            return new TypeTestPattern(node, tested, binding, constituent: null, refinement)
            {
                TestsAbsence = OptionalUnion.IsOptional(scrutineeType) && OptionalUnion.IsVoid(tested),
                IsFailed = isFailed,
                Captures = captures,
                MovesScrutinee = movesScrutinee,
            };
        }

        var tupleSlots = TupleConstituents.Agreeing(union, tested);
        var constituent = tupleSlots.FirstOrDefault(candidate => ReferenceEquals(candidate, tested))
            ?? tupleSlots.FirstOrDefault()
            ?? MatchConstituent(union, tested)
            ?? ResultPatterns.PayloadUnion(ctx.ResultMatch, union, tested);
        if(constituent is not null)
        {
            return new TypeTestPattern(node, tested, binding, constituent, refinement)
            {
                UnionInput = union,
                Captures = captures,
                TupleSlotConstituents = tupleSlots,
                IsFailed = isFailed,
                MovesScrutinee = movesScrutinee,
            };
        }

        context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.PatternTypeNotAConstituent, node, null, DiagnosticSnapshot.Type(tested, tested.Name), DiagnosticSnapshot.Type(union, union.Name));

        return new TypeTestPattern(node, ErrorType.Instance, binding, constituent: null) { IsFailed = true, Captures = captures, MovesScrutinee = movesScrutinee };
    }

    private static Pattern? BindTuplePattern(
        TuplePositionalPatternPrimaryPatternNode node,
        IMistType scrutineeType,
        bool bindingsPermitted,
        BindingContext ctx,
        BuilderContext context, bool scrutineeFailed)
    {
        var elementNodes = GrammarRepetition.TwoLeadsAndRepeated(node.First, node.Rest, node.Patterns);
        var matched = OptionalLifting.NonVoidPortion(scrutineeType, context.ProgramModel.TypeInterner);

        if(PackTupleElements.OpenPack(matched) is { } pack)
        {
            return BindOverOpenPack(node, elementNodes, pack, bindingsPermitted, ctx, context, scrutineeFailed);
        }

        if(matched is UnionType correlated && correlated.Constituents.All(part => part is ITupleType))
        {
            return BindCorrelatedTuple(node, elementNodes, correlated, bindingsPermitted, ctx, context, scrutineeFailed);
        }

        var scrutineeElements = PackTupleElements.Positions((matched as ITupleType)?.ElementTypes);

        if(scrutineeElements is { } held && held.Count != elementNodes.Count)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.TuplePatternArityMismatch, node, null, DiagnosticSnapshot.Type(matched, matched.Name), new QuantityValue(held.Count), new QuantityValue(elementNodes.Count));

            return new TuplePattern(node, [], ErrorType.Instance, testedType: null, binding: null) { IsFailed = true };
        }

        if(scrutineeElements is null && matched is not (UnknownType or ErrorType))
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.TuplePatternScrutineeNotATuple, node, null, DiagnosticSnapshot.Type(matched, matched.Name));

            return new TuplePattern(node, [], ErrorType.Instance, testedType: null, binding: null) { IsFailed = true };
        }

        var elements = new List<Pattern>(elementNodes.Count);

        for(var i = 0; i < elementNodes.Count; i++)
        {
            var elementScrutinee = scrutineeElements is null
                ? matched is ErrorType ? ErrorType.Instance : UnknownType.Instance
                : scrutineeElements[i];

            if(Bind(elementNodes[i], elementScrutinee, bindingsPermitted, ctx, context, scrutineeFailed) is not { } bound)
            {
                return null;
            }

            elements.Add(bound);
        }

        if(scrutineeElements is not null)
        {
            return new TuplePattern(node, elements, matched, testedType: null, binding: null) { IsFailed = scrutineeFailed || elements.Any(element => element.IsFailed) };
        }

        if(matched is ErrorType)
        {
            return new TuplePattern(node, elements, ErrorType.Instance, testedType: null, binding: null) { IsFailed = scrutineeFailed || elements.Any(element => element.IsFailed) };
        }

        return TupleFromElementPatterns(elements, context) is { } tested
            ? new TuplePattern(node, elements, elements.Exists(LeavesOpen) ? UnknownType.Instance : tested, tested, binding: null) { IsFailed = scrutineeFailed || elements.Any(element => element.IsFailed) }
            : null
            ;
    }

    /// <summary>
    /// The minimum length matching requires is NOT computed here: C# derives it from the pattern's own
    /// shape, so stating it again would be a second authority on the same fact.
    /// <para>
    /// An <c>unknown</c> scrutinee is REFUSED where a tuple pattern would type-test it, and the
    /// asymmetry is C#'s rather than a gap here. A tuple pattern can name the ValueTuple ahead of
    /// itself, but a C# list pattern requires a countable scrutinee at compile time, so there is no
    /// type to name first without a second emission shape.
    /// </para>
    /// </summary>
    private static Pattern? BindListPattern(
        ListPatternPrimaryPatternNode node,
        IMistType scrutineeType,
        bool bindingsPermitted,
        BindingContext ctx,
        BuilderContext context, bool scrutineeFailed)
    {
        var matched = OptionalLifting.NonVoidPortion(scrutineeType, context.ProgramModel.TypeInterner);
        var choice = Indexability.SelectPosition(matched, ctx.Scope, context.ProgramModel.TypeInterner);
        var elementType = Indexability.ArrayElement(matched) ?? (choice is { Selected: { } selected }
            ? Indexability.IndexerType(selected, choice.Substitution, context)
            : ErrorType.Instance);
        var refused = elementType is ErrorType && matched is not ErrorType;

        if(refused)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.ListPatternScrutineeNotIndexable, node, null, DiagnosticSnapshot.Type(matched, matched.Name),
                new OptionalValue(SlotKind.Text, FlagsBinder.Comparison(scrutineeType, context) is { } comparison ? new TextValue(comparison) : null));
        }

        CountedIndexer? reads = null;
        CountedSlice? slices = null;
        Indexer? indexer = null;
        PropertyResult? count = null;
        var written = Elements(node.Elements);

        if(!refused && choice is { Selected: { Modifiers.IsIntrinsic: false } positionalIndexer })
        {
            var position = choice.Substitution.Apply(positionalIndexer.ParametersList[0].Type, context.ProgramModel.TypeInterner);

            indexer = positionalIndexer;
            count = Indexability.Count(matched, ctx.Scope);
            if(written.Any(element => element is PatternElementListPatternElementNode))
            {
                context.ProgramModel.ConstructorConstraintClosures.RecordMember(indexer.Scope, choice.Substitution, node, ctx.Scope);
            }

            if(count is null)
            {
                context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.ReceiverNotCountable, node, null, DiagnosticSnapshot.Type(matched));
            }
            else if(!Indexability.IsIndex(ConversionRelation.Unrefined(position)))
            {
                reads = new CountedIndexer(positionalIndexer, position, count.Property);
            }
        }

        var elements = new List<ListPatternElement>();
        var sliceSeen = false;

        foreach(var elementNode in written)
        {
            if(elementNode is SliceElementListPatternElementNode slice)
            {
                if(sliceSeen && !refused)
                {
                    context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.ListPatternMultipleSlices, node, null);

                    refused = true;
                }

                sliceSeen = true;

                if(slice.Subpattern is null)
                {
                    elements.Add(new ListPatternElement(Subpattern: null, IsSlice: true, ScrutineeType: null));
                    continue;
                }

                var sliceType = refused || matched is ErrorType ? ErrorType.Instance : Indexability.SliceType(matched, context);

                if(sliceType is ErrorType && !refused && matched is not ErrorType)
                {
                    count ??= Indexability.Count(matched, ctx.Scope);
                    if(count is not null && Indexability.CountedSliceOf(matched, count.Property, slice, ctx.Scope, context) is { } counted)
                    {
                        (sliceType, slices) = counted;
                    }
                    else
                    {
                        context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.ReceiverNotSliceable, node, null, DiagnosticSnapshot.Type(matched));

                        refused = true;
                    }
                }

                if(Bind(slice.Subpattern, sliceType, bindingsPermitted, ctx, context, scrutineeFailed || refused) is not { } boundSlice)
                {
                    return null;
                }

                elements.Add(new ListPatternElement(boundSlice, IsSlice: true, sliceType));
                continue;
            }

            var positionType = refused ? ErrorType.Instance : elementType;

            if(elementNode is not PatternElementListPatternElementNode positional
                || Bind(positional.Pattern, positionType, bindingsPermitted, ctx, context, scrutineeFailed || refused) is not { } bound)
            {
                return null;
            }

            elements.Add(new ListPatternElement(bound, IsSlice: false, positionType));
        }

        if(refused)
        {
            return new ListPattern(node, elements, ErrorType.Instance) { IsFailed = true };
        }

        Indexability.RecordCount(count, matched, node, ctx.Scope, context);
        return new ListPattern(node, elements, matched)
        {
            Reads = reads,
            Slice = slices,
            Indexer = indexer,
            CountMember = count,
            IsFailed = scrutineeFailed || elements.Any(element => element.Subpattern?.IsFailed is true),
        };
    }

    /// <summary>
    /// The tuple type a pattern proves its scrutinee holds, read off what each element pattern narrows
    /// to. Null where any element narrows to nothing nameable, which is every element testing a VALUE
    /// rather than a type: <c>u is (0, 0)</c> on an <c>unknown</c> says the elements equal zero and not
    /// which tuple holds them. An element that asks nothing of its value is <c>unknown</c> here, and the
    /// pattern then matches by <see cref="TuplePattern.MatchesByElement"/>: a test for the tuple type named
    /// would never match, the runtime value being a tuple of ints and not of objects.
    /// </summary>
    private static IMistType? TupleFromElementPatterns(List<Pattern> elements, BuilderContext context)
    {
        foreach(var element in elements)
        {
            if(element.NarrowedType is ErrorType || (element.NarrowedType is UnknownType && !LeavesOpen(element)))
            {
                return null;
            }
        }

        return context.ProgramModel.TypeInterner.GetOrCreateTupleType(
            elements.ConvertAll(element => (element as TuplePattern)?.TestedType ?? element.NarrowedType));
    }

    private static bool LeavesOpen(Pattern element)
    {
        return element is { NarrowedType: UnknownType } and (TypeTestPattern or CatchAllPattern or TuplePattern { MatchesByElement: true });
    }

    /// <summary>
    /// <c>(int x, int y) whole</c>, which the grammar hands over as a TYPE pattern over a named tuple
    /// rather than as a tuple pattern: <c>(int x, int y)</c> is a valid type reference and the type
    /// alternative is tried first, so the element names arrive as names ON THE TYPE. They mean locals,
    /// as they do in C#, and lifting them here is what makes the three bindings the source spells
    /// reachable at all.
    /// <para>
    /// The whole-value binding is typed by the UNDERLYING tuple, so <c>whole.x</c> deliberately does not
    /// resolve -- the names became locals and are not also members of what <c>whole</c> holds.
    /// </para>
    /// </summary>
    private static Pattern BindNamedTupleDeconstruction(
        PrimaryPatternNode node,
        TypeReferenceNode type,
        NamedTupleType namedTuple,
        Token name,
        IMistType scrutineeType,
        bool bindingsPermitted,
        BindingContext ctx,
        BuilderContext context, bool scrutineeFailed, bool movesScrutinee)
    {
        var elementTypes = namedTuple.Underlying.ElementTypes;
        var elements = new List<Pattern>(elementTypes.Count);
        var elementSites = type.First is TupleSingleTypeRefSingleTypeRefNode tuple
            ? new List<TupleTypeElementNode> { tuple.First, tuple.Rest }.Concat(tuple.TupleTypeElements).ToList()
            : null;

        for(var i = 0; i < elementTypes.Count; i++)
        {
            var elementName = i < namedTuple.ElementNames.Count ? namedTuple.ElementNames[i] : null;
            var elementSite = elementSites is not null && i < elementSites.Count ? elementSites[i] : null;

            var elementBinding = elementName is null
                ? null
                : DeclareNamed(
                    elementSite ?? (SyntaxNode)node, elementName, elementTypes[i], bindingsPermitted, ctx, context, scrutineeFailed,
                    elementSite?.Name?.Span)
                ;

            elements.Add(new CatchAllPattern(node, elementTypes[i], elementBinding));
        }

        var matched = OptionalLifting.NonVoidPortion(scrutineeType, context.ProgramModel.TypeInterner);

        return new TuplePattern(
            node,
            elements,
            namedTuple.Underlying,
            matched is ITupleType ? null : namedTuple.Underlying,
            Declare(node, name, namedTuple.Underlying, bindingsPermitted, ctx, context, scrutineeFailed, moves: movesScrutinee))
        { IsFailed = scrutineeFailed, MovesScrutinee = movesScrutinee };
    }

    private static IReadOnlyList<ListPatternElementNode> Elements(ListPatternElementListNode? list)
    {
        return list is null ? [] : GrammarRepetition.LeadAndRepeated(list.ListPatternElement, list.ListPatternElements);
    }

    /// <summary>
    /// The constituent a test narrows through. Identity is tried across ALL constituents before
    /// containment is tried at all: <c>Animal | int</c> narrows to Dog through the Animal accessor, but
    /// an exact constituent must never be answered by a wider one that merely also contains it.
    /// </summary>
    internal static IMistType? MatchConstituent(UnionType union, IMistType tested)
    {
        foreach(var constituent in union.Constituents)
        {
            if(ReferenceEquals(constituent, tested))
            {
                return constituent;
            }
        }

        foreach(var constituent in union.Constituents)
        {
            if(ConversionRelation.IsWithin(tested, constituent))
            {
                return constituent;
            }
        }

        return union.Constituents.FirstOrDefault(constituent => ConversionClassifier.AgreesUpToProof(tested, constituent));
    }

}