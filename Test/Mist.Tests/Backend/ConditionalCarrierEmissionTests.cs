using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class ConditionalCarrierEmissionTests
{
    private const string Lifted = @"\(maybe\?\.Value is \{ \} (__e\d+) \? \(Union_Int32_String_Void\)\1 : Standard\.Void\.Instance\)";

    private readonly StructType integer = HandBuiltModel.Struct("Int32");
    private readonly StructType text = HandBuiltModel.Struct("String");
    private readonly IMistType none = new HandBuiltModel().Type("Void");

    [Fact]
    public void AnAbsenceTestReadsTheVoidConstituentOfTheLiftedUnion()
    {
        Assert.Matches($@"^{Lifted}\.AsVoidOrNull is ", Render(new IsPatternExpression(HandBuiltModel.Node(), Read(), Test(none), integer)));
    }

    [Fact]
    public void ATestOfAPresentConstituentReadsTheMemberDirectly()
    {
        Assert.Equal("maybe?.Value.AsInt32OrNull is Int32", Render(new IsPatternExpression(HandBuiltModel.Node(), Read(), Test(integer), integer)));
    }

    [Fact]
    public void ASwitchMatchesTheLiftedUnion()
    {
        var choice = new SwitchExpression(HandBuiltModel.Node(), Read(),
            [new SwitchArm(HandBuiltModel.Node(), Test(none), null, HandBuiltModel.Literal(integer)), new SwitchArm(HandBuiltModel.Node(), Test(integer), null, HandBuiltModel.Literal(integer))], integer);

        Assert.Matches($"^{Lifted} switch", Render(choice));
    }

    [Fact]
    public void ACoalesceTestsTheTagOfTheLiftedUnion()
    {
        var present = new UnionType([integer, text]);
        var coalesce = new CoalesceExpression(HandBuiltModel.Node(), Read(), Local("fallback", present), present);

        Assert.Matches($@"^\({Lifted} is \{{ IsVoid: false \}} (__e\d+) \? \2\.WithoutVoid\(\) : fallback\)$", Render(coalesce));
    }

    [Fact]
    public void AnAwaitedConditionalCallAlreadyHoldsTheLiftedUnion()
    {
        var definition = new ClassType("Task<>", "Standard", new Scope(null), null, null);
        var drop = new Method("Drop", new UnionType([integer, text]), [], new MemberModifiers { IsIntrinsic = true }) { DeclaringType = definition };
        var task = Local("task", new UnionType([definition, none]));
        var access = new MemberAccessExpression(HandBuiltModel.Node(), task, "Drop", drop.ReturnType, isConditional: true);
        var call = new InvocationExpression(HandBuiltModel.Node(), access, [], new UnionType([integer, text, none]), drop, []);

        Assert.NotNull(TaskResult.Dropped(call));
        Assert.Null(NullableCarriers.Of(call));
    }

    private MemberAccessExpression Read()
    {
        var box = HandBuiltModel.Class("Box");
        return new MemberAccessExpression(HandBuiltModel.Node(), Local("maybe", new UnionType([box, none])), "Value",
            new UnionType([integer, text, none]), isConditional: true)
        { BoundReceiverType = box };
    }

    private static TypeTestPattern Test(IMistType type)
    {
        return new TypeTestPattern(HandBuiltModel.Node(), type, null, constituent: type);
    }

    private static LocalReferenceExpression Local(string name, IMistType type)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable(name, type));
    }

    private static string Render(Expression expression)
    {
        return BodyEmitter.Render(expression, new DiagnosticBag());
    }
}