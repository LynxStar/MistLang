using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class TypeParameterCreationBindingTests
{
    private readonly BindingFragments f = new();

    [Theory]
    [InlineData("new()", "", true)]
    [InlineData("new(), new()", "", true)]
    [InlineData("struct", "", true)]
    [InlineData("new(Int32)", "number", true)]
    [InlineData("new(), new(String), new(Int32)", "number", true)]
    [InlineData("new(Int32, String)", "number, text", true)]
    [InlineData("", "", false)]
    [InlineData("class", "", false)]
    [InlineData("new(Int32)", "", false)]
    [InlineData("new()", "number", false)]
    [InlineData("struct", "number", false)]
    [InlineData("new(Int32)", "text", false)]
    public void ANewTargetedAtATypeParameter_NeedsAConstraintPromisingItsConstruction(string constraints, string arguments, bool admitted)
    {
        var parameter = Constrained(constraints);
        _ = f.Local("number", f.Built.Type("Int32"));
        _ = f.Local("text", f.Built.Type("String"));

        var bound = Create(parameter, arguments);

        Assert.Equal(admitted, bound is NewExpression);
        Assert.Same(parameter, Assert.IsType<NewExpression>(admitted ? bound : Assert.Single(Assert.IsType<ErrorExpression>(bound).Children)).Type);
        Assert.Equal(admitted ? null : "MIST0380", f.Diagnostics.ToImmutableArray().SingleOrDefault()?.Number.Value);
    }

    [Fact]
    public void AnArgumentThatAlreadyFailed_OwnsTheOnlyComplaint()
    {
        _ = f.Local("broken", f.Built.Type("Int32"), failed: true);

        _ = Assert.IsType<ErrorExpression>(Create(Constrained("new()"), "broken"));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    private Expression Create(TypeParameter target, string arguments)
    {
        var creation = BindingFragments.At<TargetTypedNewExpressionPrimaryNode>(40);
        creation.Arguments = BindingFragments.Arguments(
            [.. Split(arguments).Select(name => BindingFragments.Expression(BindingFragments.Identifier(name)))]);

        using(f.Binding.PushTargetType(target))
        {
            return f.Bind(creation);
        }
    }

    private TypeParameter Constrained(string constraints)
    {
        var parameter = new TypeParameter("T", 0, new Scope(null), null);
        foreach(var constraint in constraints.Split("), ", StringSplitOptions.RemoveEmptyEntries))
        {
            parameter.ConstraintsList.Add(constraint switch
            {
                "struct" => new KeywordConstraint(TypeParameterConstraintKind.Struct),
                "class" => new KeywordConstraint(TypeParameterConstraintKind.Class),
                _ => new ConstructorConstraint([.. Split(constraint["new(".Length..].TrimEnd(')')).Select(name => (IMistType)f.Built.Type(name))]),
            });
        }

        return parameter;
    }

    private static string[] Split(string list)
    {
        return list.Split(", ", StringSplitOptions.RemoveEmptyEntries);
    }
}