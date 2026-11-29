using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

/// <summary>
/// A value of a type parameter constrained linear or relevant is released where its scope ends on every path that still
/// holds it, as a value of a closed linear type is, and not where it was moved on; the release reaches its drop through the
/// runtime, since nothing in the emitted C# says the parameter has one. Its exit drop is one the purity judge cannot see.
/// </summary>
[Trait("Tier", "2")]
public sealed class GenericParameterReleaseTests
{
    private const string RuntimeDrop = "MistOwnership.Released(x);";

    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData(TypeParameterConstraintKind.Linear, "kept", "AtExit")]
    [InlineData(TypeParameterConstraintKind.Linear, "passed on", "None")]
    [InlineData(TypeParameterConstraintKind.Linear, "passed on one branch", "Guarded")]
    [InlineData(TypeParameterConstraintKind.Linear, "stored in a field", "None")]
    [InlineData(TypeParameterConstraintKind.Relevant, "kept", "AtExit")]
    [InlineData(TypeParameterConstraintKind.Relevant, "passed on", "None")]
    [InlineData(TypeParameterConstraintKind.Relevant, "passed on one branch", "Guarded")]
    [InlineData(TypeParameterConstraintKind.Relevant, "stored in a field", "None")]
    [InlineData(TypeParameterConstraintKind.Relevant, "stored in a field on one branch", "Guarded")]
    [InlineData(TypeParameterConstraintKind.Relevant, "stored in an array element", "AtExit")]
    [InlineData(TypeParameterConstraintKind.Relevant, "aliased by a local", "None")]
    [InlineData(TypeParameterConstraintKind.Relevant, "given to a delegate", "AtExit")]
    [InlineData(TypeParameterConstraintKind.Relevant, "given to a .NET parameter", "AtExit")]
    [InlineData(TypeParameterConstraintKind.Linear, "given to a delegate", "None")]
    [InlineData(TypeParameterConstraintKind.Linear, "given to a .NET parameter", "None")]
    [InlineData(TypeParameterConstraintKind.Affine, "kept", "None")]
    public void AnOwnedParameterOfADisciplinedTypeParameterIsReleasedWhereItsScopeEndsUnlessMovedOn(TypeParameterConstraintKind constraint, string shape, string expected)
    {
        var method = Generic(constraint, shape, OwnershipKind.Owned);
        var plan = LocalLifetimes.Plan(method.Body!, method);

        var released = DropInsertion.ReleasedParameters(method, method.Body!, plan);
        var emitted = EmittedMethod(method, method.DeclaringType);

        Assert.Equal(Enum.Parse<LifetimeRelease>(expected), released.SingleOrDefault().Release);
        Assert.Equal(expected == "None" ? 0 : 1, emitted.Split(RuntimeDrop).Length - 1);
    }

    [Fact]
    public void AnAliasOfARelevantParameterReleasesTheValueOnce()
    {
        var method = Generic(TypeParameterConstraintKind.Relevant, "aliased by a local", OwnershipKind.Owned);

        Assert.Equal(1, EmittedMethod(method, method.DeclaringType).Split("MistOwnership.Released(").Length - 1);
    }

    [Theory]
    [InlineData(OwnershipKind.Borrowed)]
    [InlineData(OwnershipKind.Frozen)]
    public void ALentParameterOfALinearTypeParameterIsNotReleased(OwnershipKind lent)
    {
        var method = Generic(TypeParameterConstraintKind.Linear, "kept", lent);

        Assert.Empty(DropInsertion.ReleasedParameters(method, method.Body!, LocalLifetimes.Plan(method.Body!, method)));
        Assert.DoesNotContain(RuntimeDrop, EmittedMethod(method, method.DeclaringType), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("kept", 1)]
    [InlineData("passed on", 0)]
    public void AnOwnedLocalOfALinearTypeParameterIsReleasedWhereItsScopeEndsUnlessMovedOn(string shape, int drops)
    {
        var holder = HandBuiltModel.Class("Ops");
        var parameter = Constrained(holder, TypeParameterConstraintKind.Linear);
        var make = new Method("Make", parameter, [], new MemberModifiers { IsStatic = true, IsOwned = true }) { DeclaringType = f.Sink };
        var take = new Method("Take", f.Void, [Tiered("v", parameter)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var x = new LocalVariable("x", parameter) { Ownership = OwnershipKind.Owned, WrittenOwnership = OwnershipKind.Owned };
        Statement[] uses = shape == "kept" ? [] : [Run(f.Call(take, Ref(x)))];
        var method = new Method("L", f.Void, [], new MemberModifiers { IsStatic = true }) { DeclaringType = holder, Body = HandBuiltModel.Block([Declare(x, f.Call(make)), .. uses]) };
        holder.MethodsList.Add(method);

        Assert.Equal(drops, EmittedMethod(method, holder).Split(RuntimeDrop).Length - 1);
    }

    [Theory]
    [InlineData(TypeParameterConstraintKind.Linear, "kept", OwnershipKind.Owned, 1)]
    [InlineData(TypeParameterConstraintKind.Linear, "passed on", OwnershipKind.Owned, 0)]
    [InlineData(TypeParameterConstraintKind.Linear, "stored in a field", OwnershipKind.Owned, 0)]
    [InlineData(TypeParameterConstraintKind.Linear, "kept", OwnershipKind.Borrowed, 0)]
    [InlineData(TypeParameterConstraintKind.Affine, "kept", OwnershipKind.Owned, 0)]
    public void AnExitDropOfADisciplinedTypeParameterIsOneThePurityJudgeCannotSee(TypeParameterConstraintKind constraint, string shape, OwnershipKind ownership, int unknown)
    {
        var method = Generic(constraint, shape, ownership);

        var exits = PurityJudge.ExitDrops(method.Body!, method).Where(exit => exit.Name == "x").ToList();

        Assert.Equal(unknown, exits.Count);
        Assert.All(exits, exit => Assert.IsType<UnknownType>(exit.Drop.ReturnType));
    }

    private Method Generic(TypeParameterConstraintKind constraint, string shape, OwnershipKind ownership)
    {
        var holder = HandBuiltModel.Class("Ops");
        var stores = shape.StartsWith("stored in a field", StringComparison.Ordinal);
        if(stores)
        {
            holder.Modifiers = new MemberModifiers { Discipline = constraint == TypeParameterConstraintKind.Linear ? SubstructuralDiscipline.Linear : SubstructuralDiscipline.Relevant };
        }

        var parameter = Constrained(holder, constraint);
        var x = Tiered("x", parameter, constraint == TypeParameterConstraintKind.Relevant && ownership == OwnershipKind.Owned ? OwnershipKind.Unrestricted : ownership);
        var slots = new Parameter("slots", SizedSequenceTypes.ArrayOf(parameter, null));
        var take = new Method("Take", f.Void, [Tiered("v", parameter, x.Modifier.Ownership)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var field = new Field("Held", parameter, OwnershipKind.Unrestricted, default) { DeclaringType = holder };
        if(stores)
        {
            holder.FieldsList.Add(field);
        }

        var alias = new LocalVariable("y", parameter);
        Statement passed = Run(f.Call(take, Ref(x)));
        Statement stored = Run(Store(field, Ref(x)));
        var body = shape switch
        {
            "passed on" => HandBuiltModel.Block(passed),
            "passed on one branch" => HandBuiltModel.Block(f.If(HandBuiltModel.Block(passed))),
            "stored in a field" => HandBuiltModel.Block(stored),
            "stored in a field on one branch" => HandBuiltModel.Block(f.If(HandBuiltModel.Block(stored))),
            "stored in an array element" => HandBuiltModel.Block(Run(new AssignmentExpression(HandBuiltModel.Node(), new IndexExpression(HandBuiltModel.Node(), Ref(slots), HandBuiltModel.Literal(f.Int32, 0L), parameter), Ref(x), parameter))),
            "aliased by a local" => HandBuiltModel.Block(Declare(alias, Ref(x))),
            "given to a delegate" => HandBuiltModel.Block(Run(new InvocationExpression(HandBuiltModel.Node(), Ref(new Parameter("d", new FunctionType([parameter], f.Int32))), [Ref(x)], f.Int32, null, [parameter]))),
            "given to a .NET parameter" => HandBuiltModel.Block(Run(f.Call(Foreign(parameter), Ref(x)))),
            _ => HandBuiltModel.Block(),
        };
        List<Parameter> parameters = shape == "stored in an array element" ? [x, slots] : [x];
        var method = new Method("H", f.Void, parameters, new MemberModifiers { IsStatic = !stores }) { DeclaringType = holder, Body = body, DeclarationNode = HandBuiltModel.Node() };
        holder.MethodsList.Add(method);
        return method;
    }

    private Method Foreign(TypeParameter parameter)
    {
        var dotnet = HandBuiltModel.Class("Console");
        dotnet.Modifiers = new MemberModifiers { IsClrProjected = true };
        var show = new Method("Show", f.Void, [new Parameter("value", parameter)], new MemberModifiers { IsStatic = true, IsClrProjected = true }) { DeclaringType = dotnet };
        dotnet.MethodsList.Add(show);
        return show;
    }

    private static TypeParameter Constrained(ClassType holder, TypeParameterConstraintKind constraint)
    {
        var parameter = DeclarationFragments.Parameter(holder, new Scope(null), "T");
        parameter.ConstraintsList.Add(new KeywordConstraint(constraint));
        return parameter;
    }
}