using Mist.Generated;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class RegexElementAllocationBindingTests
{
    [Theory]
    [InlineData(false, "Array<,>")]
    [InlineData(true, "Span<,>")]
    public void ARegexKeywordElementBindsToStandardRegex(bool onStack, string sequenceName)
    {
        var fragments = new BindingFragments();
        var regex = fragments.Built.Type("Regex");
        fragments.Register(regex);
        var sequence = fragments.Built.Type(sequenceName);
        sequence.TypeParametersList.Add(new TypeParameter("T", 0, sequence.Scope, sequence));
        sequence.TypeParametersList.Add(new TypeParameter("Length", 1, sequence.Scope, sequence)
        {
            IsDependent = true,
            Domain = fragments.Built.Type("Int32"),
        });
        fragments.Register(sequence);

        var element = new PrimitiveElementTypeRefElementTypeRefNode { PrimitiveType = new RegexTypePrimitiveTypeNode() };
        var size = BindingFragments.Expression(new IntegerLiteralExpressionPrimaryNode { IntegerLiteral = BindingFragments.Token("2") });
        PrimaryNode allocation = onStack
            ? new StackallocExpressionPrimaryNode { Type = element, Size = size }
            : new ArrayCreationExpressionPrimaryNode { Type = element, Size = size };

        var bound = ExpressionBinder.BindPrimary(allocation, fragments.Binding, fragments.Builder);
        var elementType = onStack
            ? Assert.IsType<StackallocExpression>(bound).ElementType
            : Assert.IsType<ArrayCreationExpression>(bound).ElementType;

        Assert.Same(regex, elementType);
        var constructed = Assert.IsType<ConstructedType>(bound.Type);
        Assert.Same(sequence, constructed.Definition);
        Assert.Same(regex, constructed.TypeArguments[0]);
        Assert.Empty(fragments.Diagnostics.ToImmutableArray());
    }
}