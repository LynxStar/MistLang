using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Members;

internal interface IAttributeValues
{
    IFailureValue Bind(ExpressionNode written, IEnumType? expected);

    IFailureValue BindTypeLiteral(GenericTypeLiteralExpressionAttributeExpressionNode written);

    IFailureValue Unbindable(AttributeExpressionNode written);

    bool IsArrayLiteral(ExpressionNode written);

    void AddNamed(string name, IFailureValue value);

    void AddPositional(IFailureValue value);
}

internal static class AttributeArgumentBinding
{
    public static void Bind(AttributeArgumentListNode list, IAttributeValues values, AttributeTargeting targeting)
    {
        var positional = new List<AttributeArgument>();
        Read(list.AttributeArgument, positional, values, targeting);
        foreach(var argument in list.AttributeArguments)
        {
            Read(argument, positional, values, targeting);
        }

        var targets = targeting.Positional(positional);
        for(var i = 0; i < positional.Count; i++)
        {
            var argument = positional[i];
            if(argument.Literal is ExpressionNode literal)
            {
                values.AddPositional(values.Bind(literal, targets[i]));
            }
            else if(argument.Value is IFailureValue bound)
            {
                values.AddPositional(bound);
            }
        }
    }

    private static void Read(AttributeArgumentNode argument, List<AttributeArgument> positional, IAttributeValues values, AttributeTargeting targeting)
    {
        if(argument is NamedAttributeArgumentAttributeArgumentNode named)
        {
            var name = named.Name.Lexeme;
            if(Literal(named.Value, values) is ExpressionNode literal)
            {
                values.AddNamed(name, values.Bind(literal, targeting.Named(name)));
            }
            else
            {
                values.AddNamed(name, BindValue(named.Value, values));
            }
        }
        else if(argument is PositionalAttributeArgumentAttributeArgumentNode written)
        {
            if(Literal(written.Value, values) is ExpressionNode literal)
            {
                positional.Add(new AttributeArgument(literal, null));
            }
            else
            {
                positional.Add(new AttributeArgument(null, BindValue(written.Value, values)));
            }
        }
    }

    private static ExpressionNode? Literal(AttributeExpressionNode value, IAttributeValues values)
    {
        if(value is RegularExpressionAttributeExpressionNode regular && values.IsArrayLiteral(regular.Expr))
        {
            return regular.Expr;
        }

        return null;
    }

    private static IFailureValue BindValue(AttributeExpressionNode value, IAttributeValues values)
    {
        if(value is GenericTypeLiteralExpressionAttributeExpressionNode generic)
        {
            return values.BindTypeLiteral(generic);
        }

        if(value is RegularExpressionAttributeExpressionNode regular)
        {
            return values.Bind(regular.Expr, null);
        }

        return values.Unbindable(value);
    }
}