using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal readonly struct MemberAnswer
{
    public LookupResult Found { get; }
    public IConstructedType? Constructed { get; }
    public bool IsReported { get; }

    public MemberAnswer(LookupResult found, IConstructedType? constructed, bool isReported)
    {
        Found = found;
        Constructed = constructed;
        IsReported = isReported;
    }
}

internal readonly struct KeywordMember
{
    public IFailureValue Receiver { get; }
    public MemberAnswer Answer { get; }

    public KeywordMember(IFailureValue receiver, MemberAnswer answer)
    {
        Receiver = receiver;
        Answer = answer;
    }
}

internal interface IKeywordMemberSteps
{
    MemberAnswer Static(IMistType represented, bool reportMissing);
    MemberAnswer Instance(IMistType metatype);
    IFailureValue Named(SyntaxNode node, IMistType represented);
}

internal static class KeywordMembers
{
    public static KeywordMember? Resolve(SyntaxNode node, IFailureValue literal, IMistType represented, IKeywordMemberSteps steps)
    {
        if(!IsBareKeyword(node))
        {
            return null;
        }

        var declared = steps.Static(represented, false);
        if(declared.Found is not NotFoundResult)
        {
            return new KeywordMember(steps.Named(node, represented), declared);
        }

        var reflected = steps.Instance(literal.Type);
        if(reflected.Found is not NotFoundResult)
        {
            return new KeywordMember(literal, reflected);
        }

        return new KeywordMember(steps.Named(node, represented), steps.Static(represented, true));
    }

    private static bool IsBareKeyword(SyntaxNode node)
    {
        return node is TypeLiteralExpressionPrimaryNode written && written.TypeRef.SingleTypeRefs.Length == 0
            && written.TypeRef.First is PrimitiveSingleTypeRefSingleTypeRefNode primitive
            && primitive.ArrayRank is null && primitive.Optional is null;
    }
}