using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class FlagsTargetDecisionTests
{
    private readonly HandBuiltModel model = new();
    private readonly EnumType access;
    private readonly EnumType share;

    public FlagsTargetDecisionTests()
    {
        access = Flags("Access");
        share = Flags("Share");
    }

    [Theory]
    [InlineData("nothing", false)]
    [InlineData("array of the enum", false)]
    [InlineData("array of another type", false)]
    [InlineData("unknown", false)]
    [InlineData("type parameter", false)]
    [InlineData("class an array converts to", false)]
    [InlineData("union with an array of the enum", false)]
    [InlineData("union with an array of another type", false)]
    [InlineData("union with unknown", false)]
    [InlineData("union with an implicit array conversion", false)]
    [InlineData("union with an explicit array conversion", true)]
    [InlineData("the enum", true)]
    [InlineData("refinement", true)]
    [InlineData("refinement of a refinement", true)]
    [InlineData("optional", true)]
    [InlineData("optional refinement", true)]
    [InlineData("union with a number", true)]
    [InlineData("union with an ordinary enum", true)]
    [InlineData("union of two flags enums", false)]
    [InlineData("ordinary enum", false)]
    [InlineData("number", false)]
    [InlineData("error", false)]
    public void TheExpectedTypeDecidesWhatALiteralIs(string expected, bool combines)
    {
        Assert.Same(combines ? access : null, FlagsTarget.Of(Expected(expected), Array, model.Interner));
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    public void OnlyAnAnswerDisplacesTheOriginalChoice(bool selected, bool ambiguous, bool replaces)
    {
        Assert.Equal(replaces, FlagTrials.KeepSecond(selected, ambiguous));
    }

    [Theory]
    [InlineData(false, false, true, false)]
    [InlineData(true, true, true, false)]
    [InlineData(true, false, false, true)]
    [InlineData(true, false, true, true)]
    public void OnlyASuccessfulCombinableArrayIsTriedBeforeReopeningAnIndex(bool combines, bool failed, bool answers, bool probes)
    {
        var calls = 0;
        var action = FlagTrials.Index(combines, failed, () =>
        {
            calls++;
            return answers;
        }, false);

        Assert.Equal(probes ? 1 : 0, calls);
        Assert.Equal(!combines || (probes && answers) ? FlagTrial.Keep : FlagTrial.Reopen, action);
    }

    private IMistType? Expected(string name)
    {
        var integer = model.Type("Int32");

        return name switch
        {
            "nothing" => null,
            "array of the enum" => Array(access),
            "array of another type" => Array(integer),
            "unknown" => UnknownType.Instance,
            "type parameter" => new TypeParameter("T", 0, new Scope(null), null),
            "class an array converts to" => Accepting(access),
            "union with an array of the enum" => Union(access, Array(access)),
            "union with an array of another type" => Union(access, Array(integer)),
            "union with unknown" => Union(access, UnknownType.Instance),
            "union with an implicit array conversion" => Union(access, Accepting(integer)),
            "union with an explicit array conversion" => Union(access, Accepting(integer, isImplicit: false)),
            "the enum" => access,
            "refinement" => HandBuiltModel.Refined(access, "Readable"),
            "refinement of a refinement" => HandBuiltModel.Refined(HandBuiltModel.Refined(access, "Readable"), "Writable"),
            "optional" => Union(access, model.Type("Void")),
            "optional refinement" => Union(HandBuiltModel.Refined(access, "Readable"), model.Type("Void")),
            "union with a number" => Union(access, integer),
            "union with an ordinary enum" => Union(access, HandBuiltModel.Enum("Day", integer)),
            "union of two flags enums" => Union(access, share),
            "ordinary enum" => HandBuiltModel.Enum("Day", integer),
            "number" => integer,
            _ => ErrorType.Instance,
        };
    }

    private ClassType Accepting(IMistType element, bool isImplicit = true)
    {
        var bag = HandBuiltModel.Class("Bag");
        _ = HandBuiltModel.Conversion(bag, Array(element), bag, isImplicit);
        return bag;
    }

    private EnumType Flags(string name)
    {
        var flags = HandBuiltModel.Enum(name, model.Type("Int32"));
        flags.IsFlags = true;
        return flags;
    }

    private IMistType Array(IMistType element)
    {
        return model.Interner.GetOrCreateConstructedType(model.Type("Array<,>"), [element]);
    }

    private IMistType Union(params IMistType[] members)
    {
        return model.Interner.GetOrCreateUnionType(members);
    }
}