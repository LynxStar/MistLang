using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class RegexLiteralSugarTests
{
    [Theory]
    [InlineData("regex bound = (regex)\"a+\";", "a+")]
    [InlineData("var bound = new Regex(\"a+\");", "a+")]
    [InlineData("regex bound = new(\"a+\");", "a+")]
    [InlineData("regex bound = (regex)\"\\\\d+\";", @"\\d+")]
    public void AStringLiteralCastOrConstructedIntoARegex_BindsAsARegexLiteral(string statement, string body)
    {
        Assert.Equal(body, Assert.IsType<RegexLiteralExpression>(Bound(statement)).Pattern);
    }

    [Theory]
    [InlineData("regex bound = (regex)text;", typeof(CastExpression))]
    [InlineData("regex bound = (regex)$\"{text}\";", typeof(CastExpression))]
    [InlineData("var bound = new Regex(text);", typeof(NewExpression))]
    public void AStringReadAtRunTime_KeepsItsRuntimeConstruction(string statement, Type bound)
    {
        Assert.IsType(bound, Bound(statement));
    }

    private static Expression Bound(string statement)
    {
        var fragments = new BindingFragments();
        var regex = fragments.Built.Type("Regex");
        var text = fragments.Built.Type("String");
        var modifiers = DeclarationFragments.Public with { IsIntrinsic = true, IsPure = true };
        regex.Modifiers = modifiers with { IsOwned = true, IsReadonly = true };
        regex.ConstructorsList.Add(new Constructor("Regex", regex, [new Parameter("pattern", text)], modifiers) { DeclaringType = regex });
        regex.CastOperatorsList.Add(new CastOperator(regex, new Parameter("s", text), false, modifiers with { IsStatic = true }) { DeclaringType = regex });
        fragments.Register(regex);
        _ = fragments.Local("text", text);

        var declaration = Assert.IsType<LocalDeclarationStatement>(fragments.BindStatement(statement));

        Assert.Empty(fragments.Errors());
        return Assert.IsAssignableFrom<Expression>(declaration.Initializer);
    }
}