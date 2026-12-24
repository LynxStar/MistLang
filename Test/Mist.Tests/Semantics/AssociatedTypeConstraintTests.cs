using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class AssociatedTypeConstraintTests
{
    private readonly HandBuiltModel built = new();
    private readonly AbstractType equal = Generic("IEq<>");
    private readonly AbstractType maker = Generic("IMake<>");
    private readonly TypeSlot output;
    private readonly TypeParameter receiver = new("T", 0, new Scope(null), null);

    public AssociatedTypeConstraintTests()
    {
        output = new TypeSlot("Output", 0, maker.Scope, maker);
        output.ConstraintsList.AddRange(
            [new KeywordConstraint(TypeParameterConstraintKind.Class), new TypeConstraint(new ConstructedType(equal, [maker.TypeParametersList[0]])), new ConstructorConstraint([])]);
        maker.TypeSlotsList.Add(output);
    }

    [Theory]
    [InlineData("Int32", "class IEq<int> new() IEq<string>")]
    [InlineData("String", "class IEq<string> new() IEq<int>")]
    [InlineData("Boolean", "class IEq<bool> new()")]
    public void ASlotReachedAtTwoClosingsIsBoundByBoth_ItsOwnClosingFirst(string closedOver, string expected)
    {
        receiver.ConstraintsList.Add(new TypeConstraint(Joined("Int32", "String", "Int32")));

        Assert.Equal(expected, Constraints(closedOver));
    }

    [Fact]
    public void ASlotReachedAtOneClosingIsBoundAsThatClosingStates()
    {
        receiver.ConstraintsList.Add(new TypeConstraint(Joined("Int32")));

        Assert.Equal("class IEq<int> new()", Constraints("Int32"));
        Assert.Equal("class IEq<string> new()", Constraints("String"));
    }

    private string Constraints(string closedOver)
    {
        return string.Join(" ", new AssociatedType(receiver, output, new ConstructedType(maker, [built.Type(closedOver)]), []).ConstraintsList.Select(constraint => constraint switch
        {
            TypeConstraint { ConstraintType: ConstructedType type } => $"IEq<{type.TypeArguments[0].Name switch { "Int32" => "int", "String" => "string", _ => "bool" }}>",
            ConstructorConstraint => "new()",
            _ => "class",
        }));
    }

    private AbstractType Joined(params string[] closings)
    {
        var joined = new AbstractType("IBoth", "Probe", new Scope(null), null, null);
        joined.BaseAbstractTypes.AddRange(closings.Select(closing => new ConstructedType(maker, [built.Type(closing)])));
        return joined;
    }

    private static AbstractType Generic(string name)
    {
        var type = new AbstractType(name, "Probe", new Scope(null), null, null);
        type.TypeParametersList.Add(new TypeParameter("K", 0, type.Scope, type));
        return type;
    }
}