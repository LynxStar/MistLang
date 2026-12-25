using Mist.ProgramModel;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class FlagPatternEmitter
{
    public static string? Test(ComparisonPattern pattern, string value, Func<Expression, string> expression)
    {
        if(!FlagPatterns.Contains(pattern))
        {
            return null;
        }

        var member = ((EnumMemberResult)((MemberAccessExpression)pattern.Bound).Member!).Member;
        var held = BodyEmitter.TemporaryName();
        var type = TypeNameEmitter.Emit(pattern.Bound.Type);
        var bound = expression(pattern.Bound);
        var test = FlagSet.HasNoFlag(member) ? $"{held} == default({type})" : $"({held} & {bound}) == {bound}";
        return $"(object){value} is {type} {held} && {test}";
    }
}