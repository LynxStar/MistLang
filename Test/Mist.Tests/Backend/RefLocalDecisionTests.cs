using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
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

        Assert.Equal(unsafeUse ? "it is used where replay cannot retain the readonly qualification of its storage" : null,
            BodyEmitter.ReadonlyUseRefusal(expression, alias));
    }

    [Theory]
    [InlineData("property", true, true)]
    [InlineData("list", true, true)]
    [InlineData("switch", true, true)]
    [InlineData("foreach", true, true)]
    [InlineData("property", false, true)]
    [InlineData("list", false, true)]
    [InlineData("switch", false, true)]
    [InlineData("foreach", false, true)]
    [InlineData("property", true, false)]
    [InlineData("foreach", true, false)]
    public void ImplicitReceiverReplayIsRefusedOnlyForTheAliasesValueStorage(string form, bool valueType, bool sameLocal)
    {
        var model = new HandBuiltModel();
        var type = valueType ? (ConcreteType)HandBuiltModel.Struct("Counter") : HandBuiltModel.Class("Counter");
        var alias = new LocalVariable("view", type) { IsRef = true, IsReadonly = true };
        var receiver = Ref(sameLocal ? alias : new LocalVariable("other", type));
        var use = RefLocalUses.ImplicitReceiver(form, receiver, model);

        Assert.Equal(valueType && sameLocal ? "replay of a readonly ref used as a value-type pattern or iteration receiver is not supported" : null,
            BodyEmitter.ReadonlyUseRefusal(use, alias));
    }

    [Theory]
    [InlineData(ByRefDirection.In, true, true)]
    [InlineData(ByRefDirection.Ref, true, true)]
    [InlineData(ByRefDirection.None, false, true)]
    [InlineData(ByRefDirection.In, true, false)]
    public void LocationArgumentsHaveAnExplicitUnsupportedReplayReason(ByRefDirection direction, bool byRef, bool sameLocal)
    {
        var integer = new HandBuiltModel().Type("Int32");
        var alias = new LocalVariable("view", integer) { IsRef = true, IsReadonly = true };
        var parameter = new Parameter("value", integer, new ParameterModifier(direction == ByRefDirection.In, byRef, default, direction));
        var method = new Method("Read", integer, [parameter], Public with { IsStatic = true });
        var call = Call(method, null, 0, Ref(sameLocal ? alias : new LocalVariable("other", integer)));

        Assert.Equal(byRef && sameLocal ? "replay of a readonly ref passed by location is not supported" : null,
            BodyEmitter.ReadonlyUseRefusal(call, alias));
    }
}

internal static class RefLocalUses
{
    public static object ImplicitReceiver(string form, Expression receiver, HandBuiltModel model)
    {
        var node = HandBuiltModel.Node();
        var integer = model.Type("Int32");
        var boolean = model.Type("Boolean");
        var owner = (ConcreteType)receiver.Type;
        var property = new Property("Next", integer, Public) { DeclaringType = owner };
        var comparison = new ComparisonPattern(node, integer, ComparisonKind.GreaterThan, HandBuiltModel.Literal(integer, 0L));
        var propertyPattern = new PropertyPattern(node, owner,
            [new PropertySubpattern(node, property.Name, comparison, integer, new PropertyResult(property, owner, []))]);
        var listPattern = new ListPattern(node, [new ListPatternElement(comparison, false, integer)], owner)
        {
            CountMember = new PropertyResult(new Property("Count", integer, Public) { DeclaringType = owner }, owner, []),
            Indexer = new Indexer(integer, [new Parameter("index", integer)], Public) { DeclaringType = owner },
        };
        return form switch
        {
            "property" => new IsPatternExpression(node, receiver, propertyPattern, boolean),
            "list" => new IsPatternExpression(node, receiver, listPattern, boolean),
            "switch" => new SwitchExpression(node, receiver,
                [new SwitchArm(node, propertyPattern, null, HandBuiltModel.Literal(integer, 1L)),
                    new SwitchArm(node, new CatchAllPattern(node, owner, null), null, HandBuiltModel.Literal(integer, 0L))], integer),
            "foreach" => new ForEachStatement(new LocalVariable("item", integer), receiver, HandBuiltModel.Block()),
            _ => throw new ArgumentOutOfRangeException(nameof(form)),
        };
    }
}