using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// ownership-v3 Requirement 1.3 for the construction of an owned value: a hand-off of <c>this</c> that is refused where it is
/// written, or that clones it, leaves the construction fresh at its caller whatever expression carries <c>this</c> to it, so the
/// refusal is the only report; a carrier that leaves <c>this</c> with a shared holder still retains it.
/// </summary>
[Trait("Tier", "2")]
public sealed class ThisHandOffCarrierTests
{
    private readonly OwnedSlotFragments f = new();
    private readonly ClassType gear = Class("Gear", new MemberModifiers { IsOwned = true });
    private readonly ClassType table = Class("Table", default);
    private readonly Method take;

    public ThisHandOffCarrierTests()
    {
        _ = Hold(gear, "N", f.Int32);
        take = Static("Take", f.Void, new Parameter("g", gear, new ParameterModifier(false, false, OwnershipKind.Owned)));
    }

    [Theory]
    [InlineData("this itself", false)]
    [InlineData("a selection beside a construction", false)]
    [InlineData("a coalesce beside a construction", false)]
    [InlineData("a cast", false)]
    [InlineData("a local copy", false)]
    [InlineData("a clone of a selection", false)]
    [InlineData("a local function", false)]
    [InlineData("a .NET indexer key", false)]
    [InlineData("a member that returns this", true)]
    public void AHandOffOfThisRefusedOrClonedWhereItIsWrittenRetainsNothing(string carrier, bool retained)
    {
        var me = Local("me", gear, infers: true);
        Statement[] body = carrier switch
        {
            "this itself" => [Run(Pass(take, This(gear)))],
            "a selection beside a construction" => [Run(Pass(take, Select(This(gear), New(gear))))],
            "a coalesce beside a construction" => [Run(Pass(take, new CoalesceExpression(HandBuiltModel.Node(), This(gear), New(gear), gear)))],
            "a cast" => [Run(Pass(take, new CastExpression(HandBuiltModel.Node(), This(gear), gear, [], gear)))],
            "a local copy" => [Declare(me, This(gear)), Run(Pass(take, Ref(me)))],
            "a clone of a selection" => [Run(Pass(take, new CloneExpression(HandBuiltModel.Node(), Select(This(gear), New(gear))) { PendingSelf = true }))],
            "a local function" => [LocalFunction(Run(Pass(take, Select(This(gear), New(gear)))))],
            "a .NET indexer key" => [Run(Assign(Indexed(This(gear)), HandBuiltModel.Literal(f.Int32, 0L)))],
            _ => [Run(CallOn(This(gear), Returner()))],
        };
        var built = new Constructor("Gear", gear, [], DeclarationFragments.Public) { DeclaringType = gear, Body = HandBuiltModel.Block(body) };
        gear.ConstructorsList.Add(built);
        using var entered = Entered();

        Assert.Equal(retained, ThisEscapes.Retains(new NewExpression(HandBuiltModel.Node(), gear, [], built, [], [])));
    }

    private Method Returner()
    {
        var method = new Method("Me", gear, [], DeclarationFragments.Public) { DeclaringType = gear, Body = HandBuiltModel.Block(new ReturnStatement(This(gear), gear)) };
        gear.MethodsList.Add(method);
        return method;
    }

    private IndexExpression Indexed(Expression key)
    {
        var item = new Indexer(f.Int32, [new Parameter("key", new ClassType("Object", "System", new ProgramModel.Model.Scopes.Scope(null), null, null))], new MemberModifiers { IsClrProjected = true })
        {
            DeclaringType = table,
            Setter = new PropertyAccessor(),
        };
        return new IndexExpression(HandBuiltModel.Node(), new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("h", table)), key, f.Int32) { Indexer = item };
    }

    private LocalFunctionStatement LocalFunction(Statement statement)
    {
        var function = new Method("K", f.Void, [], default) { Body = HandBuiltModel.Block(statement) };
        return new LocalFunctionStatement(function, []);
    }

    private SwitchExpression Select(Expression first, Expression second)
    {
        return new SwitchExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(f.Int32, 0),
            [new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), f.Int32, null), null, first),
                new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), f.Int32, null), null, second)], gear);
    }

    private static InvocationExpression Pass(Method method, params Expression[] arguments)
    {
        return new InvocationExpression(
            HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), arguments, method.ReturnType, method,
            [.. method.ParametersList.Select(parameter => parameter.Type)]);
    }

    private IDisposable Entered()
    {
        IReadOnlyList<MistType> types = [gear, table, .. f.Types];
        f.Model.Model.Clones = new CloneDerivation(types);
        var unit = new CompilationUnit { SourcePath = "hand-built.mist" };
        unit.Types.AddRange(types.OfType<DeclaredType>());
        f.Model.Model.AddSelfAssembly("Probe", isLibrary: true).CompilationUnits.Add(unit);
        return FlowGraphs.Enter(f.Model.Model);
    }
}