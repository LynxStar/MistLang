using System.Collections.Immutable;
using Mist.Generated;

namespace Mist.Parsing;

public sealed partial class MistPrettyPrinter
{
    private string EmitAttributeLists(ImmutableArray<AttributeListNode> lists)
    {
        if(lists.IsDefaultOrEmpty)
        {
            return "";
        }

        return string.Join(" ", lists.Select(EmitAttributeList)) + " ";
    }

    private string EmitAttributeList(AttributeListNode list)
    {
        var attributes = new List<string> { EmitAttribute(list.Attribute) };
        attributes.AddRange(list.Attributes.Select(EmitAttribute));
        return $"[{string.Join(", ", attributes)}]";
    }

    private string EmitAttribute(AttributeNode attribute)
    {
        var name = ExtractQualifiedName(attribute.Name) + EmitTypeArgumentList(attribute.TypeArgs);
        if(attribute.Arguments is null)
        {
            return name;
        }

        if(attribute.Arguments.ArgList is not { } list)
        {
            return $"{name}()";
        }

        var arguments = new List<string> { EmitAttributeArgument(list.AttributeArgument) };
        arguments.AddRange(list.AttributeArguments.Select(EmitAttributeArgument));
        return $"{name}({string.Join(", ", arguments)})";
    }

    private string EmitAttributeArgument(AttributeArgumentNode argument)
    {
        return argument switch
        {
            NamedAttributeArgumentAttributeArgumentNode named => $"{named.Name.Lexeme} = {EmitAttributeExpression(named.Value)}",
            PositionalAttributeArgumentAttributeArgumentNode positional => EmitAttributeExpression(positional.Value),
            _ => throw new InvalidOperationException($"Unknown attribute argument: {argument.GetType().Name}"),
        };
    }

    private string EmitAttributeExpression(AttributeExpressionNode expression)
    {
        return expression switch
        {
            GenericTypeLiteralExpressionAttributeExpressionNode generic => ExtractQualifiedName(generic.Name) + EmitTypeArgumentList(generic.TypeArgs),
            RegularExpressionAttributeExpressionNode regular => EmitExpression(regular.Expr),
            _ => throw new InvalidOperationException($"Unknown attribute expression: {expression.GetType().Name}"),
        };
    }
}