using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

/// <summary>
/// A value of a type parameter constrained linear or relevant is released where its scope ends, as a value of a closed type
/// of that discipline is, and not where it was moved on; the release reaches its drop through the runtime, since nothing in
/// the emitted C# says the parameter has one.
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
    [InlineData(TypeParameterConstraintKind.Relevant, "kept", "AtExit")]
    [InlineData(TypeParameterConstraintKind.Relevant, "passed on", "None")]
    [InlineData(TypeParameterConstraintKind.Relevant, "stored in a field", "None")]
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

    [Theory]
    [InlineData(OwnershipKind.Borrowed)]
    [InlineData(OwnershipKind.Frozen)]
    public void ALentParameterOfALinearTypeParameterIsNotReleased(OwnershipKind lent)
    {
        var method = Generic(TypeParameterConstraintKind.Linear, "kept", lent);

        Assert.Empty(DropInsertion.ReleasedParameters(method, method.Body!, LocalLifetimes.Plan(method.Body!, method)));
        Assert.DoesNotContain("Drop()", EmittedMethod(method, method.DeclaringType), StringComparison.Ordinal);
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

    private Method Generic(TypeParameterConstraintKind constraint, string shape, OwnershipKind ownership)
    {
        var holder = HandBuiltModel.Class("Ops");
        holder.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant };
        var parameter = Constrained(holder, constraint);
        var x = Tiered("x", parameter, constraint == TypeParameterConstraintKind.Relevant && ownership == OwnershipKind.Owned ? OwnershipKind.Unrestricted : ownership);
        var take = new Method("Take", f.Void, [Tiered("v", parameter, x.Modifier.Ownership)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var field = new Field("Held", parameter, OwnershipKind.Unrestricted, default) { DeclaringType = holder };
        holder.FieldsList.Add(field);
        Statement passed = Run(f.Call(take, Ref(x)));
        var body = shape switch
        {
            "passed on" => HandBuiltModel.Block(passed),
            "passed on one branch" => HandBuiltModel.Block(f.If(HandBuiltModel.Block(passed))),
            "stored in a field" => HandBuiltModel.Block(Run(Store(field, Ref(x)))),
            _ => HandBuiltModel.Block(),
        };
        var method = new Method("H", f.Void, [x], new MemberModifiers { IsStatic = shape != "stored in a field" }) { DeclaringType = holder, Body = body };
        holder.MethodsList.Add(method);
        return method;
    }

    private static TypeParameter Constrained(ClassType holder, TypeParameterConstraintKind constraint)
    {
        var parameter = DeclarationFragments.Parameter(holder, new Scope(null), "T");
        parameter.ConstraintsList.Add(new KeywordConstraint(constraint));
        return parameter;
    }
}