using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class OriginsSlotTests
{
    private readonly ClassType box = HandBuiltModel.Class("Box");
    private readonly StructType token = HandBuiltModel.Struct("Token");

    [Theory]
    [InlineData("Box", false, false, "External")]
    [InlineData("Box", true, false, "External")]
    [InlineData("Token", false, false, "Own")]
    [InlineData("Token", false, true, "External")]
    public void APropertyPassesItsHoldersOriginOnlyForAValueItReturnsByCopy(string type, bool owned, bool isStatic, string expected)
    {
        var property = new Property("Held", type == "Box" ? box : token, new MemberModifiers { IsOwned = owned, IsStatic = isStatic });

        Assert.Equal(Enum.Parse<Origin>(expected), Origins.Through(Origin.Own, property));
    }
}