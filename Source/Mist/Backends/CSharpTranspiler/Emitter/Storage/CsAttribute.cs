using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Facts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.Backends.CSharpTranspiler.Emitter.Storage;

internal sealed record CsParameterName(CsLocal Parameter) : CsExpression;

internal sealed record CsAttributeArray(CsType Element, ImmutableArray<CsExpression> Items) : CsExpression;

internal sealed record CsAttribute(CsType Type, ImmutableArray<(string? Name, CsExpression Value)> Arguments)
{
    public bool Return { get; init; }

    public static ImmutableArray<CsAttribute> Project(IEnumerable<DeclaredAttribute> attributes, Func<IMistType, CsType> represent)
    {
        return [.. attributes.Select(attribute => Of(attribute, represent))];
    }

    public static CsAttribute Of(DeclaredAttribute attribute, Func<IMistType, CsType> represent)
    {
        CsExpression argument(Expression expression)
        {
            return expression switch
            {
                TypeLiteralExpression type => new CsTypeOf(represent(type.ReferencedType)),
                ArrayLiteralExpression array => new CsAttributeArray(represent(array.ElementType), [.. array.Elements.Select(argument)]),
                MemberAccessExpression { Member: EnumMemberResult member } =>
                    new CsMember(new CsTypeName(represent(member.DeclaringType)), member.Member.Name),
                BinaryExpression { OperatorKind: BinaryOperatorKind.BitwiseOr } flags =>
                    new CsBinary(CsBinaryKind.BitwiseOr, argument(flags.Left), argument(flags.Right)),
                _ when ProgramFacts.Constant(expression) is { } value => new CsLiteral(value, represent(expression.Type)),
                _ => throw new UnsupportedConstructException($"argument {expression.GetType().Name} of attribute {attribute.AttributeType.Name}"),
            };
        }

        CsExpression positional(Expression expression, int index)
        {
            var value = argument(expression);
            return attribute.Form is { } form && form.Arguments[index].Target is { } target
                && represent(target) is var type && type != represent(expression.Type)
                    ? new CsCast(type, value)
                    : value;
        }

        return new CsAttribute(represent(attribute.AttributeType),
            [.. attribute.PositionalArguments.Select((value, i) => ((string?)null, positional(value, i))),
                .. attribute.NamedArguments.Select(pair => ((string?)pair.Name, argument(pair.Value)))]);
    }
}