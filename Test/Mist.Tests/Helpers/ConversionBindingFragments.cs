using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Helpers;

internal static class ConversionBindingFragments
{
    public static ClassType DeclareClass(this BindingFragments f, string name, MistType? baseType = null)
    {
        var type = new ClassType(name, "Probe", f.Types, null, null) { BaseType = baseType };
        f.Register(type);
        return type;
    }

    public static TypeParameter AddTypeParameter(this DeclaredType owner, string name)
    {
        var parameters = ((IHasTypeParameters)owner).TypeParametersList;
        var parameter = new TypeParameter(name, parameters.Count, owner.Scope, owner);
        parameters.Add(parameter);
        return parameter;
    }

    public static IMistType ResolveType(this BindingFragments f, string text)
    {
        var syntax = ParsedSyntax.Parse(text, MistParser.WithPositions.ParseTypeReference);
        return f.Builder.Resolver.Resolve(syntax, f.Scope);
    }

    public static T BindExpression<T>(this BindingFragments f, string text) where T : Expression
    {
        return Assert.IsType<T>(ExpressionBinder.BindExpression(ParsedSyntax.Expression(text), f.Binding, f.Builder));
    }

    public static T BindStatement<T>(this BindingFragments f, string text) where T : Statement
    {
        return Assert.IsType<T>(StatementBinder.BindStatement(ParsedSyntax.Statement(text), f.Binding, f.Builder));
    }

    public static Constructor AddConstructor(this ClassType type, params IMistType[] parameterTypes)
    {
        var constructor = new Constructor(type.Name, type,
            parameterTypes.Select((parameter, i) => new Parameter($"p{i}", parameter)).ToList(), DeclarationFragments.Public)
        {
            DeclaringType = type,
            Scope = type.Scope,
        };
        type.ConstructorsList.Add(constructor);
        return constructor;
    }

    public static EnumType DeclareEnum(this BindingFragments f, string name, string member, long value)
    {
        var integer = f.Built.Type("Int32");
        var type = HandBuiltModel.Enum(name, integer);
        type.MembersList.Add(new EnumMember(member, false, HandBuiltModel.Literal(integer, value)));
        f.Register(type);
        return type;
    }

    public static ClassType DeclareArray(this BindingFragments f)
    {
        var array = f.Built.Type("Array<,>");
        _ = array.AddTypeParameter("Element");
        array.TypeParametersList.Add(new TypeParameter("Length", 1, array.Scope, array)
        {
            IsDependent = true,
            Domain = f.Built.Type("Int32"),
        });
        f.Register(array);
        return array;
    }
}