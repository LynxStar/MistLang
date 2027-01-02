using Mist.Generated;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class AssignmentTargetDecisionTests
{
    [Theory]
    [InlineData("x ?? y")]
    [InlineData("x || y")]
    [InlineData("x && y")]
    [InlineData("x == y")]
    [InlineData("x < y")]
    [InlineData("x is int")]
    [InlineData("x as int")]
    [InlineData("x | y")]
    [InlineData("x ^ y")]
    [InlineData("x & y")]
    [InlineData("x << y")]
    [InlineData("x + y")]
    [InlineData("x * y")]
    [InlineData("x..y")]
    [InlineData("-x")]
    [InlineData("(x = y)")]
    [InlineData("(x => x)")]
    [InlineData("(x + y)")]
    public void UnsupportedSyntaxNeverNamesAnInnerWrite(string text)
    {
        var target = ParsedSyntax.Expression(text).AsAssignment().Target;

        Assert.Null(AssignmentTargets.AccessNodeOf(target));
    }

    [Theory]
    [InlineData("x", false)]
    [InlineData("x.Y", true)]
    [InlineData("x[0]", true)]
    [InlineData("x()", true)]
    public void AccessReturnsTheExactLastSuffixOrPrimary(string text, bool suffix)
    {
        var target = ParsedSyntax.Expression(text).AsAssignment().Target;
        var postfix = Assert.IsType<PostfixNode>(AssignmentTargets.BarePostfix(target));
        var logical = target.Left;
        var relational = logical.Left.Left.Left;
        var comparison = Assert.IsType<RelationalComparisonRelationalNode>(relational);

        Assert.Same(postfix, AssignmentTargets.BarePostfix(logical));
        Assert.Same(postfix, AssignmentTargets.BarePostfix(relational));
        Assert.Same(postfix, AssignmentTargets.BarePostfix(comparison.Left));
        Assert.Same(suffix ? postfix.Suffix[^1] : postfix.Target, AssignmentTargets.AccessNodeOf(target));
    }

    [Fact]
    public void ParenthesesAndPostfixUpdatesKeepTheWrittenAccessIdentity()
    {
        var postfix = ParsedSyntax.Postfix("((x.Y))++");
        var outer = Assert.IsType<ParenthesizedExpressionPrimaryNode>(postfix.Target);
        var middle = Assert.IsType<PostfixNode>(AssignmentTargets.BarePostfix(outer.Inner.AsAssignment().Target));
        var inner = Assert.IsType<ParenthesizedExpressionPrimaryNode>(middle.Target);
        var access = Assert.IsType<PostfixNode>(AssignmentTargets.BarePostfix(inner.Inner.AsAssignment().Target));

        Assert.Same(access.Suffix[0], AssignmentTargets.AccessNodeBefore(postfix, 0));
        var chain = ParsedSyntax.Postfix("x.Y[0]++");
        Assert.Same(chain.Suffix[1], AssignmentTargets.AccessNodeBefore(chain, 2));
        Assert.Same(chain.Target, AssignmentTargets.AccessNodeBefore(chain, 0));
    }

    [Theory]
    [InlineData(false, false, false, false)]
    [InlineData(false, true, false, false)]
    [InlineData(false, true, true, true)]
    [InlineData(true, false, false, true)]
    public void FailedInitializerAndDeclaredTypeRemainDistinct(bool declared, bool initializer, bool error, bool failed)
    {
        var type = error ? ErrorType.Instance : (ProgramModel.Contracts.Types.IMistType)new HandBuiltModel().Type("Int32");
        var local = new LocalVariable("x", type) { TypeIsFailed = declared, IsFailed = initializer };
        var target = new LocalReferenceExpression(HandBuiltModel.Node(), local);

        Assert.Equal(failed, AssignmentTargets.HasFailedType(target));
        Assert.Same(type, AssignmentTargets.ContextualTypeOf(target));
    }

    [Theory]
    [InlineData("field")]
    [InlineData("property")]
    [InlineData("backing")]
    [InlineData("extension")]
    [InlineData("index")]
    [InlineData("array")]
    [InlineData("field member")]
    [InlineData("property member")]
    [InlineData("error")]
    public void EachStorageShapeKeepsItsDeclaredFailure(string shape)
    {
        var model = new HandBuiltModel();
        var integer = model.Type("Int32");
        var owner = HandBuiltModel.Class("Box");
        var node = HandBuiltModel.Node();
        var receiver = HandBuiltModel.Literal(integer, 0L);
        foreach(var failed in new[] { false, true })
        {
            var field = new Field("x", integer, OwnershipKind.Unrestricted, new MemberModifiers()) { TypeIsFailed = failed };
            var property = new Property("P", integer, new MemberModifiers()) { TypeIsFailed = failed };
            Expression target = shape switch
            {
                "field" => new FieldReferenceExpression(node, field),
                "property" => new PropertyReferenceExpression(node, property),
                "backing" => new BackingFieldReferenceExpression(node, property),
                "extension" => new ExtensionPropertyAccessExpression(node, receiver, property, "Carrier", integer),
                "index" => new IndexExpression(node, receiver, receiver, integer) { Indexer = new Indexer(integer, [], new MemberModifiers()) { TypeIsFailed = failed } },
                "array" => new ArrayCreationExpression(node, integer, receiver, integer) { ElementTypeIsFailed = failed },
                "field member" => new MemberAccessExpression(node, receiver, "x", integer, member: new FieldResult(field, owner, [])),
                "property member" => new MemberAccessExpression(node, receiver, "P", integer, member: new PropertyResult(property, owner, [])),
                _ => new ErrorExpression(node) { FailedStorageType = failed ? integer : null },
            };

            Assert.Equal(failed, AssignmentTargets.HasFailedType(target));
            Assert.Same(shape == "error" && !failed ? ErrorType.Instance : integer, AssignmentTargets.ContextualTypeOf(target));
        }

        Assert.False(AssignmentTargets.HasFailedType(receiver));
        Assert.False(AssignmentTargets.HasFailedMemberType(new NotFoundResult()));
        Assert.False(AssignmentTargets.HasFailedMemberType(null));
    }
}