using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.CloneFragments;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class RefLocalDecisionTests
{
    [Theory]
    [InlineData("field read", false)]
    [InlineData("struct receiver", true)]
    [InlineData("class receiver", false)]
    [InlineData("different local", false)]
    [InlineData("write", true)]
    [InlineData("clone receiver", true)]
    public void ReadonlyQualificationCanBeErasedOnlyWhenTheUseDoesNotDependOnIt(string use, bool unsafeUse)
    {
        var type = use == "class receiver"
            ? (ConcreteType)HandBuiltModel.Class("Box")
            : HandBuiltModel.Struct("Counter");
        var integer = new HandBuiltModel().Type("Int32");
        var alias = new LocalVariable("view", type) { IsRef = true, IsReadonly = true };
        var receiver = Ref(use == "different local" ? new LocalVariable("another", type) : alias);
        var field = new Field("N", integer, default, Public) { DeclaringType = type };
        var access = new MemberAccessExpression(HandBuiltModel.Node(), receiver, field.Name, integer, member: new FieldResult(field, type, []));
        Expression expression = use switch
        {
            "field read" => access,
            "clone receiver" => new CloneExpression(HandBuiltModel.Node(), receiver),
            "write" => new AssignmentExpression(HandBuiltModel.Node(), access, HandBuiltModel.Literal(integer, 1L), integer),
            _ => new MemberAccessExpression(HandBuiltModel.Node(), receiver, "Read", integer),
        };

        Assert.Equal(unsafeUse, BodyEmitter.ChangesReadonlyUse(expression, alias));
    }
}