using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramModel.Construction.Binding;

internal enum ResultPatternKind
{
    Neither,
    Payload,
    Whole
}

internal static class ResultPatternSelection
{
    public static bool MatchesValue(IReadOnlyList<PatternNode> patterns, Func<TypeReferenceNode, bool> whole)
    {
        var kind = ResultPatternKind.Neither;
        for(var i = 0; i < patterns.Count; i++)
        {
            kind = Combine(kind, Classify(patterns[i], whole));
        }

        return kind == ResultPatternKind.Payload;
    }

    public static IReadOnlyList<bool>? MixedPayloadArms(IReadOnlyList<PatternNode> patterns, Func<TypeReferenceNode, bool> whole)
    {
        var arms = new List<bool>(patterns.Count);
        var hasWhole = false;
        var hasPayload = false;
        for(var i = 0; i < patterns.Count; i++)
        {
            var kind = Classify(patterns[i], whole);
            var payload = kind == ResultPatternKind.Payload;
            arms.Add(payload);
            hasWhole = hasWhole || kind == ResultPatternKind.Whole;
            hasPayload = hasPayload || payload;
        }

        if(hasWhole && hasPayload)
        {
            return arms;
        }

        return null;
    }

    private static ResultPatternKind Combine(ResultPatternKind left, ResultPatternKind right)
    {
        if(left == ResultPatternKind.Whole || right == ResultPatternKind.Neither)
        {
            return left;
        }

        return right;
    }

    private static ResultPatternKind Classify(PatternNode node, Func<TypeReferenceNode, bool> whole)
    {
        var kind = Conjunction(node.OrPattern.Left, whole);
        foreach(var part in node.OrPattern.AndPatterns)
        {
            kind = Combine(kind, Conjunction(part, whole));
        }

        return kind;
    }

    private static ResultPatternKind Conjunction(AndPatternNode node, Func<TypeReferenceNode, bool> whole)
    {
        var kind = Unary(node.Left, whole);
        foreach(var part in node.UnaryPatterns)
        {
            kind = Combine(kind, Unary(part, whole));
        }

        return kind;
    }

    private static ResultPatternKind Unary(UnaryPatternNode node, Func<TypeReferenceNode, bool> whole)
    {
        if(node is DirectPatternUnaryPatternNode direct)
        {
            return Primary(direct.Primary, whole);
        }

        if(node is NotPatternUnaryPatternNode negated)
        {
            return Primary(negated.Operand, whole);
        }

        return ResultPatternKind.Whole;
    }

    private static ResultPatternKind Primary(PrimaryPatternNode node, Func<TypeReferenceNode, bool> whole)
    {
        if(node is TypePatternPrimaryPatternNode typed)
        {
            return Named(typed.Type, whole);
        }

        if(node is MovingTypePatternPrimaryPatternNode moving)
        {
            return Named(moving.Type, whole);
        }

        if(node is BareTypePatternPrimaryPatternNode bare)
        {
            return Named(bare.Type, whole);
        }

        if(node is DiscardPatternPrimaryPatternNode)
        {
            return ResultPatternKind.Neither;
        }

        if(node is ParenthesizedPatternPrimaryPatternNode paren)
        {
            return Classify(paren.Inner, whole);
        }

        return ResultPatternKind.Whole;
    }

    private static ResultPatternKind Named(TypeReferenceNode written, Func<TypeReferenceNode, bool> whole)
    {
        if(whole(written))
        {
            return ResultPatternKind.Whole;
        }

        return ResultPatternKind.Payload;
    }

    public static bool NamesWhole(TypeReferenceNode written, IMistType result, Func<string, int, IMistType?> definition,
        Func<IMistType> resolve, Func<IMistType, IMistType, bool> identity)
    {
        return (NamesResult(written) || NamesAlias(written, definition)) && identity(resolve(), result);
    }

    public static bool NamesResult(TypeReferenceNode written)
    {
        if(written.SingleTypeRefs.IsDefaultOrEmpty && written.First is NamedSingleTypeRefSingleTypeRefNode named)
        {
            var name = named.Name;
            if(name.IDENTIFIERs.IsDefaultOrEmpty)
            {
                return name.IDENTIFIER.Lexeme == "Result";
            }

            return name.IDENTIFIERs[^1].Lexeme == "Result";
        }

        return false;
    }

    public static bool NamesAlias(TypeReferenceNode written, Func<string, int, IMistType?> definition)
    {
        if(written.SingleTypeRefs.IsDefaultOrEmpty && written.First is NamedSingleTypeRefSingleTypeRefNode named)
        {
            var arity = 0;
            if(named.TypeArgs is TypeArgumentListNode arguments)
            {
                arity = 1 + arguments.TypeArguments.Length;
            }

            var found = definition(QualifiedNameHelper.Build(named.Name), arity);
            return found is ITypeAlias || (found is null && !named.Name.IDENTIFIERs.IsDefaultOrEmpty);
        }

        return false;
    }

    public static bool IsValue(string name, LookupResult? member)
    {
        return name == "Value" && member is PropertyResult;
    }

    public static bool SelectsError(IMistType? success, IMistType? error, IMistType tested, Func<IMistType, IMistType, bool> identity)
    {
        return error is IMistType failure && success is IMistType value && identity(tested, failure) && !identity(tested, value);
    }

    public static IUnionType? PayloadUnion(bool hasResult, IUnionType value, IMistType tested)
    {
        if(hasResult && tested is IUnionType payload)
        {
            for(var i = 0; i < payload.Constituents.Count; i++)
            {
                if(!Holds(value, payload.Constituents[i]))
                {
                    return null;
                }
            }

            return payload;
        }

        return null;
    }

    private static bool Holds(IUnionType value, IMistType part)
    {
        for(var i = 0; i < value.Constituents.Count; i++)
        {
            if(ReferenceEquals(value.Constituents[i], part))
            {
                return true;
            }
        }

        return false;
    }

    public static bool IsPayloadUnion(IMistType? constituent, bool hasInput)
    {
        return constituent is IUnionType && hasInput;
    }
}