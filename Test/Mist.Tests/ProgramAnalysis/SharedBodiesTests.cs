using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class SharedBodiesTests
{
    private readonly HandBuiltRefinements h = new();

    [Theory]
    [InlineData("never-closed", true)]
    [InlineData("a-plain-type", true)]
    [InlineData("an-optional-of-a-plain-type", true)]
    [InlineData("a-type-closed-over-a-union", true)]
    [InlineData("a-union", false)]
    [InlineData("a-union-or-nothing", false)]
    [InlineData("a-parameter-closed-with-a-union", false)]
    [InlineData("a-parameter-closed-with-a-plain-type", true)]
    [InlineData("a-union-written-over-it", false)]
    [InlineData("a-union-written-over-its-neighbour", false)]
    [InlineData("an-optional-written-over-it", false)]
    [InlineData("a-copied-declaration-closed-over-it", false)]
    public void AParameterIsShared_WhereNoClosingTurnsItsTestsIntoGuards(string closing, bool isShared)
    {
        var parameter = Parameter("T");
        var neighbour = Parameter("U", parameter.DeclaringMethod);
        var caller = Parameter("V");
        var union = new UnionType([h.Int, h.String]);
        var box = new ConstructedType(HandBuiltModel.Class("Box"), [union]);
        var optional = new UnionType([h.Int, h.Built.Type("Void")]);

        (TypeParameter, IMistType)[] fills = closing switch
        {
            "a-plain-type" => [(parameter, h.Int)],
            "an-optional-of-a-plain-type" => [(parameter, optional)],
            "a-type-closed-over-a-union" => [(parameter, box)],
            "a-union" => [(parameter, h.Int), (parameter, union)],
            "a-union-or-nothing" => [(parameter, new UnionType([h.Int, h.String, h.Built.Type("Void")]))],
            "a-parameter-closed-with-a-union" => [(parameter, caller), (caller, union)],
            "a-parameter-closed-with-a-plain-type" => [(parameter, caller), (caller, h.Int)],
            "a-copied-declaration-closed-over-it" => [(caller, parameter)],
            _ => [],
        };

        UnionType[] unions = closing switch
        {
            "a-union-written-over-it" => [new UnionType([parameter, h.String])],
            "a-union-written-over-its-neighbour" => [new UnionType([neighbour, h.String])],
            "an-optional-written-over-it" => [new UnionType([parameter, h.Built.Type("Void")])],
            "a-copied-declaration-closed-over-it" => [new UnionType([caller, h.String])],
            _ => [union, optional],
        };

        Assert.Equal(isShared, new SharedBodies(fills, unions).Holds(parameter));
    }

    private TypeParameter Parameter(string name, Method? method = null)
    {
        return new TypeParameter(name, 0, new Scope(null), null)
        {
            DeclaringMethod = method ?? new Method("Of" + name, h.Built.Type("Void"), [], new MemberModifiers()),
        };
    }
}