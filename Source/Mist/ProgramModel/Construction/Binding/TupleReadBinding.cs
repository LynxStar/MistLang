using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding;

/// <summary>
/// The types one binding of a body gives its numbered reads past an open pack. Several closings answer together
/// only where they agree, which is what a tree that cannot branch needs. A position named untyped has no type in any.
/// </summary>
internal sealed class TupleReadBinding(IReadOnlyList<TypeSubstitution> closings, IReadOnlyList<TuplePositionType>? untyped = null, MemberType? owner = null)
{
    private readonly List<(TuplePositionType Position, IMistType Type)> reads = [];

    private readonly List<TuplePositionType> openPositions = [];

    public IEnumerable<TypeSubstitution>? Alternatives { get; init; }

    private readonly List<(List<TuplePositionType> Positions, HashSet<TypePackValue> Choices)> shared = [];

    public bool StillShared(IEnumerable<TypeSubstitution> all)
    {
        return shared.Count == 0 || all.All(closing => shared.TrueForAll(choice =>
            choice.Choices.Contains(Elements(closing, choice.Positions))));
    }

    private static TypePackValue Elements(TypeSubstitution closing, List<TuplePositionType> positions)
    {
        return new TypePackValue(positions.ConvertAll(position => Element(closing, position) ?? position));
    }

    public bool CanShare(Func<Func<TuplePositionType, IMistType>, bool> agrees)
    {
        if(Alternatives is null)
        {
            return false;
        }

        var positions = new List<TuplePositionType>();
        var choices = new HashSet<TypePackValue>();
        foreach(var closing in Alternatives)
        {
            if(choices.Count > 0 && choices.Contains(Elements(closing, positions)))
            {
                continue;
            }

            var known = true;
            if(!agrees(read) || !known)
            {
                return false;
            }

            if(positions.Count == 0)
            {
                return true;
            }

            _ = choices.Add(Elements(closing, positions));

            IMistType read(TuplePositionType position)
            {
                if(!positions.Exists(other => SamePosition(other, position)))
                {
                    positions.Add(position);
                }

                var element = ElementIn(closing, position);
                known &= element is not null;
                return element ?? position;
            }
        }

        shared.Add((positions, choices));
        return true;
    }

    public bool DependsOnClosing => reads.Count > 0;

    public IEnumerable<(TuplePositionType Position, int Size)> Sizes => reads.Select(read => (read.Position, Size(read.Type)));

    public int WrittenReads => reads.Count(read => !IsPacked(read.Position, read.Type));

    public bool IsPartial => Partial.Any();

    public IEnumerable<TuplePositionType> Partial => reads.Where(read => read.Type is TuplePositionType).Select(read => read.Position);

    /// <summary>
    /// The closings this binding's tree serves, once all of the program's are known. An open choice is judged by these alone, so one in a body the program never closes stands.
    /// </summary>
    public IEnumerable<TypeSubstitution> Judged => judged.Where(closing => closings.Count > 1 || Covers(new TupleReadBinding([closing], untyped, owner)));

    private IReadOnlyList<TypeSubstitution> judged = [];

    public TupleReadBinding Judging(IReadOnlyList<TypeSubstitution> all)
    {
        return new TupleReadBinding(closings, untyped, owner) { judged = all };
    }

    public IMistType? ElementIn(TypeSubstitution closing, TuplePositionType position)
    {
        return !IsUntyped(position) && Element(closing, position) is { } element and not TuplePositionType ? element : null;
    }

    private bool IsUntyped(TuplePositionType position)
    {
        return untyped?.Any(other => SamePosition(other, position)) == true;
    }

    public static bool Open(TypeParameter parameter)
    {
        return parameter.IsPack && parameter.PackLength is null;
    }

    public static bool NamesPosition(SyntaxNode node)
    {
        return (node is MemberAccessSuffixPostfixSuffixNode access && SpreadProjectionName.TryGetIndex("Item", access.Name.Lexeme, out _))
            || node.Children().Any(NamesPosition);
    }

    public static IMistType Written(TuplePositionType position)
    {
        return position.Shape.ElementTypes.ElementAtOrDefault(position.Index) is { } written and not SpreadType ? written : position;
    }

    // A method pack must type-check independently of callers. The spread itself also stays open
    // when a class pack has a written suffix. Only overload selection needs its concrete element.
    public IMistType MemberType(TuplePositionType position)
    {
        if(position.Shape.ElementTypes.ElementAtOrDefault(position.Index) is not SpreadType
            && !position.Shape.ElementTypes.Take(position.Index).Any(element => element is SpreadType { Operand: TypeParameter { DeclaringMethod: not null } }))
        {
            return Read(position);
        }

        if(openPositions.Find(other => SamePosition(other, position)) is { } existing)
        {
            return existing;
        }

        openPositions.Add(position);
        return position;
    }

    public IMistType Read(TuplePositionType position)
    {
        var type = Answer(position);
        if(!reads.Exists(read => SamePosition(read.Position, position)))
        {
            reads.Add((position, type));
        }

        return type;
    }

    public static Expression PatternInput(Expression value, IReadOnlyList<PatternNode> patterns)
    {
        return SourcePosition(value) is not null && patterns.Any(TestsType)
            ? new CastExpression(value.Node, value, UnknownType.Instance, [], UnknownType.Instance)
            : value;
    }

    public static TuplePositionType? SourcePosition(Expression value)
    {
        var source = value;
        while(source is LocalReferenceExpression { Local: { DeclarationNode: InferredVariableDeclarationVariableDeclarationStatementNode, FailureSource: { } initializer } })
        {
            source = initializer;
        }

        return source is MemberAccessExpression { Member: FieldResult { Field.Type: TuplePositionType position } } ? position : null;
    }

    private static bool TestsType(SyntaxNode pattern)
    {
        return pattern is TypePatternPrimaryPatternNode or BareTypePatternPrimaryPatternNode
            || (pattern is not PrimaryPatternNode or ParenthesizedPatternPrimaryPatternNode && pattern.Children().Any(TestsType));
    }

    public bool Covers(TupleReadBinding other)
    {
        return reads.TrueForAll(read => TypeIdentity.Same(other.Answer(read.Position), read.Type)
            || (read.Type is TuplePositionType && other.Answer(read.Position) is TuplePositionType));
    }

    public Expression? Condition(SyntaxNode node, BuilderContext context)
    {
        var type = context.Resolver.LookupWellKnown(WellKnownTypes.Type);
        var boolean = context.Resolver.LookupWellKnown(WellKnownTypes.Boolean);
        return reads.Where(read => read.Type is not TuplePositionType)
            .Select(read => (Expression)new BinaryExpression(node,
                new TypeLiteralExpression(node, read.Position, type), BinaryOperatorKind.Equal,
                new TypeLiteralExpression(node, read.Type, type), boolean))
            .Aggregate((Expression?)null, (tested, test) => tested is null ? test : new BinaryExpression(node, tested, BinaryOperatorKind.LogicalAnd, test, boolean));
    }

    private IMistType Answer(TuplePositionType position)
    {
        if(IsUntyped(position))
        {
            return position;
        }

        var answers = closings.Select(closing => Element(closing, position)).OfType<IMistType>().ToList();
        if(answers.Any(answer => Hidden(answer, owner)))
        {
            return position;
        }

        return answers.Count == 0 ? Written(position)
            : answers.TrueForAll(answer => TypeIdentity.Same(answer, answers[0])) ? answers[0]
            : position;
    }

    /// <summary>
    /// The element a closing puts at a position: the position itself where the closing does not say, null where it has none.
    /// </summary>
    public static IMistType? Element(TypeSubstitution closing, TuplePositionType position)
    {
        var remaining = position.Index;
        foreach(var element in position.Shape.ElementTypes)
        {
            if(element is not SpreadType spread)
            {
                if(remaining-- == 0)
                {
                    return element;
                }

                continue;
            }

            if(spread.Operand is not TypeParameter pack || closing.Bindings.GetValueOrDefault(pack) is not LiftedType { Value: TypePackValue held })
            {
                return null;
            }

            if(held.Elements.Take(remaining + 1).Any(within => within is SpreadType))
            {
                return position;
            }

            if(remaining < held.Elements.Length)
            {
                return TypeParameterOccurrences.Mentions(held.Elements[remaining], PackClosings.Unknown) ? position : held.Elements[remaining];
            }

            remaining -= held.Elements.Length;
        }

        return null;
    }

    public static bool Hidden(IMistType answer, MemberType? owner)
    {
        return answer is not TuplePositionType && AccessDomains.Unreached(owner, owner?.Assembly, answer) is not null;
    }

    private static bool IsPacked(TuplePositionType position, IMistType type)
    {
        return !position.Shape.ElementTypes.Any(element => ReferenceEquals(element, type));
    }

    private static int Size(IMistType type)
    {
        return 1 + (type switch
        {
            ConstructedType constructed => constructed.Enclosing is { } enclosing ? constructed.TypeArguments.Append(enclosing) : constructed.TypeArguments,
            ITupleType tuple => tuple.ElementTypes,
            UnionType union => union.Constituents,
            FunctionType function => function.ParameterTypes.Append(function.ReturnType),
            AnonymousType anonymous => anonymous.Fields.Select(field => field.Type),
            LiftedType { Value: TypePackValue pack } => pack.Elements,
            IQualifiedType qualified => [qualified.ReferentType],
            RefinedType refined => [refined.BaseType],
            _ => [],
        }).Sum(Size);
    }

    public static bool SamePosition(TuplePositionType left, TuplePositionType right)
    {
        return left.Index == right.Index && TypeIdentity.Same(left.Shape, right.Shape);
    }
}