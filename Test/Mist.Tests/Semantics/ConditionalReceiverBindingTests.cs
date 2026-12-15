using Mist.Generated;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.BindingFragments;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class ConditionalReceiverBindingTests
{
    [Theory]
    [InlineData("property")]
    [InlineData("call")]
    [InlineData("stated call")]
    [InlineData("ordinary property")]
    public void OnlyConditionalAccessRecordsTheNonVoidReceiverType(string form)
    {
        var f = new BindingFragments();
        var owner = HandBuiltModel.Class("Receiver");
        var integer = f.Built.Type("Int32");
        var method = Member(owner, "M", integer);
        owner.PropertiesList.Add(new Property("P", integer, DeclarationFragments.Public) { DeclaringType = owner });
        f.Register(owner);
        var ordinary = form == "ordinary property";
        _ = f.Local("r", ordinary ? owner : new UnionType([owner, f.Built.Type("Void")]));

        var call = At<OptionalMethodCallSuffixPostfixSuffixNode>();
        call.Name = Token("M");
        if(form == "stated call")
        {
            _ = Parameter(method, "T");
            call.TypeArgs = TypeArguments("Int32");
        }

        PostfixSuffixNode suffix = form switch
        {
            "ordinary property" => new MemberAccessSuffixPostfixSuffixNode { Name = Token("P") },
            "property" => new OptionalMemberAccessSuffixPostfixSuffixNode { Name = Token("P") },
            _ => call,
        };
        var bound = f.Bind(Identifier("r"), suffix);
        var access = form is "call" or "stated call"
            ? Assert.IsType<MemberAccessExpression>(Assert.IsType<InvocationExpression>(bound).Receiver)
            : Assert.IsType<MemberAccessExpression>(bound);

        Assert.False(access.IsFailed);
        Assert.Same(ordinary ? null : owner, access.BoundReceiverType);
    }
}