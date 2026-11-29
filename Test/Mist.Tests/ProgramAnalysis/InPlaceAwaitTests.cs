using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// The C# backend's stand-in for a context value read in place beside an await (MIST0581): the call's struct receiver may not
/// be one while any argument awaits, nor a location it lends while a later argument does. An await before the location, a
/// value nothing reads in place and a call that awaits nothing are admitted. A compound or coalescing update of a field of
/// such a value is refused while its value awaits, whatever its operator, since C# holds the location across it.
/// </summary>
[Trait("Tier", "1")]
public sealed class InPlaceAwaitTests
{
    private static readonly MemberModifiers Public = new() { Accessibility = Accessibility.Public };
    private readonly StructType grip = new("Grip", "Probe", new Scope(null), null, null) { Modifiers = new MemberModifiers { IsOwned = true, Discipline = SubstructuralDiscipline.Linear } };
    private readonly StructType number = new("Int32", "Standard", new Scope(null), null, null) { Modifiers = new MemberModifiers { IsReadonly = true, IsOwned = true } };
    private readonly Method add;
    private readonly Method bump;
    private readonly Method later;
    private readonly Method work;
    private readonly Method now;

    public InPlaceAwaitTests()
    {
        add = new Method("Add", number, [new Parameter("k", number)], Public) { DeclaringType = grip };
        grip.MethodsList.Add(add);
        bump = Static("Bump", new Parameter("g", grip, new ParameterModifier(false, false, OwnershipKind.Borrowed)), new Parameter("k", number));
        later = Static("Later", new Parameter("k", number), new Parameter("g", grip, new ParameterModifier(false, false, OwnershipKind.Borrowed)));
        work = new Method("Work", number, [], Public with { IsStatic = true, IsAsync = true });
        now = new Method("Now", number, [], Public with { IsStatic = true });
    }

    [Theory]
    [InlineData("a receiver beside an awaiting argument", "a context binding", true)]
    [InlineData("a location before an awaiting argument", "a context binding", true)]
    [InlineData("a location after an awaiting argument", "a context binding", false)]
    [InlineData("a receiver beside an argument that awaits nothing", "a context binding", false)]
    [InlineData("a receiver beside an awaiting argument", "a local", false)]
    [InlineData("a location before an awaiting argument", "a local", false)]
    public void AContextValueReadInPlaceIsNotHeldByACallWhileAnArgumentAwaits(string shape, string held, bool refused)
    {
        var g = new LocalVariable("g", grip) { IsContextBound = held == "a context binding" };
        var read = new LocalReferenceExpression(HandBuiltModel.Node(), g);
        var call = shape switch
        {
            "a receiver beside an awaiting argument" => On(read, add, Call(work)),
            "a location before an awaiting argument" => Call(bump, read, Call(work)),
            "a location after an awaiting argument" => Call(later, Call(work), read),
            _ => On(read, add, Call(now)),
        };

        Assert.Equal(refused, LentLocationDecision.InPlaceAwaited(call, new CloneDerivation([grip])) is not null);
    }

    [Fact]
    public void AnUpdateOfAContextValueReadInPlaceIsRefusedWhileItsValueAwaitsWhateverItsOperator()
    {
        var id = Field();
        foreach(var kind in Enum.GetValues<BinaryOperatorKind>())
        {
            _ = Assert.NotNull(LentLocationDecision.InPlaceAwaited(Update(id, kind, Call(work), bound: true), new CloneDerivation([grip])));
            Assert.Null(LentLocationDecision.InPlaceAwaited(Update(id, kind, Call(now), bound: true), new CloneDerivation([grip])));
            Assert.Null(LentLocationDecision.InPlaceAwaited(Update(id, kind, Call(work), bound: false), new CloneDerivation([grip])));
        }
    }

    [Theory]
    [InlineData("a coalescing assignment whose value awaits", true)]
    [InlineData("a plain assignment whose value awaits", false)]
    [InlineData("a coalescing assignment whose value awaits nothing", false)]
    public void AnAssignmentToAContextValueReadInPlaceIsRefusedOnlyWhereCSharpHoldsTheLocation(string shape, bool refused)
    {
        var target = new MemberAccessExpression(HandBuiltModel.Node(), Bound(), "Id", number, member: new FieldResult(Field(), grip, []));
        var value = shape.EndsWith("nothing", StringComparison.Ordinal) ? Call(now) : Call(work);
        var assignment = new AssignmentExpression(HandBuiltModel.Node(), target, value, number, isCoalescing: shape.StartsWith("a coalescing", StringComparison.Ordinal));

        Assert.Equal(refused, LentLocationDecision.InPlaceAwaited(assignment, new CloneDerivation([grip])) is not null);
    }

    [Fact]
    public void TheReasonNamesTheAwaitedCallAndWhatToWriteInstead()
    {
        var (_, reason) = LentLocationDecision.InPlaceAwaited(On(Bound(), add, Call(work)), new CloneDerivation([grip]))!.Value;

        Assert.Contains("'Work'", reason, StringComparison.Ordinal);
        Assert.Contains("compute that value into a local before the call", reason, StringComparison.Ordinal);
    }

    private Field Field()
    {
        var id = grip.FieldsList.Find(field => field.Name == "Id") ?? new Field("Id", number, OwnershipKind.Unrestricted, Public) { DeclaringType = grip };
        if(!grip.FieldsList.Contains(id))
        {
            grip.FieldsList.Add(id);
        }

        return id;
    }

    private LocalReferenceExpression Bound(bool contextBound = true)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("g", grip) { IsContextBound = contextBound });
    }

    private CompoundAssignmentExpression Update(Field id, BinaryOperatorKind kind, Expression value, bool bound)
    {
        var target = new MemberAccessExpression(HandBuiltModel.Node(), Bound(bound), "Id", number, member: new FieldResult(id, grip, []));
        return new CompoundAssignmentExpression(HandBuiltModel.Node(), target, kind, value, number, null, IncrementForm.None);
    }

    private Method Static(string name, params Parameter[] parameters)
    {
        return new Method(name, number, [.. parameters], Public with { IsStatic = true });
    }

    private static InvocationExpression Call(Method method, params Expression[] arguments)
    {
        return new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), arguments, method.ReturnType, method,
            [.. method.ParametersList.Select(parameter => parameter.Type)]);
    }

    private static InvocationExpression On(Expression receiver, Method method, params Expression[] arguments)
    {
        var access = new MemberAccessExpression(HandBuiltModel.Node(), receiver, method.Name, method.ReturnType);
        return new InvocationExpression(HandBuiltModel.Node(), access, arguments, method.ReturnType, method, [.. method.ParametersList.Select(parameter => parameter.Type)]);
    }
}