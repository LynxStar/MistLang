using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class UnknownStorageBanTests
{
    private const string StorageId = "MIST0394";

    private readonly BindingFragments fragments = new AllocationBindingFragments().Binding;

    [Theory]
    [InlineData("public unknown slot;", "Field 'Holder.slot'")]
    [InlineData("public unknown Prop { get; set; }", "Property 'Holder.Prop'")]
    [InlineData("public unknown Ratio => 1;", "Property 'Holder.Ratio'")]
    [InlineData("public unknown this[int i] { get { return 1; } }", "Indexer 'Holder.this[]'")]
    public void UnknownAtAStoragePosition_IsRefused(string member, string expectedSubject)
    {
        BuildHolder(member);

        var reported = Assert.Single(fragments.Errors(StorageId));
        Assert.Contains(expectedSubject, reported.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void UnknownOnAGetterOnlyProperty_IsStillRefused()
    {
        BuildHolder("public unknown Value { get { return 1; } }");

        _ = Assert.Single(fragments.Errors(StorageId));
    }

    [Theory]
    [InlineData("public Box<unknown> boxed;", "'Box<unknown>'")]
    [InlineData("public Box<Box<unknown>> nested;", "'Box<Box<unknown>>'")]
    [InlineData("public int | unknown either;", "'int | unknown'")]
    [InlineData("public (int, unknown) pair;", "'(int, unknown)'")]
    [InlineData("public (int[], unknown) unsized;", "'(int[], unknown)'")]
    [InlineData("public (int[5], unknown) sized;", "'(int[5], unknown)'")]
    public void UnknownReachedThroughATypeExpression_IsRefused(string member, string expectedType)
    {
        BuildHolder(member);

        var reported = Assert.Single(fragments.Errors(StorageId));
        Assert.Contains(expectedType, reported.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("public int concrete;")]
    [InlineData("public int[] numbers;")]
    [InlineData("public string[] names;")]
    [InlineData("public Box<int> boxed;")]
    [InlineData("public (int, string) pair;")]
    public void AStoragePositionWithoutUnknown_IsAccepted(string member)
    {
        BuildHolder(member);

        Assert.Empty(fragments.Errors(StorageId));
    }

    [Fact]
    public void AFieldTypedByAnOpenTypeParameter_IsAccepted()
    {
        _ = fragments.BuildClass("Box<>", """
            public class Box<T>
            {
                public T slot;
            }
            """);

        Assert.Empty(fragments.Errors(StorageId));
    }

    [Fact]
    public void UnknownAsAParameterOrReturnType_IsAccepted()
    {
        _ = fragments.BuildClass("Probe", """
            public class Probe
            {
                public static unknown Passthrough(unknown value)
                {
                    return value;
                }
            }
            """);

        Assert.Empty(fragments.Errors(StorageId));
    }

    [Fact]
    public void UnknownAsALocal_IsAccepted()
    {
        _ = fragments.BindStatement("unknown slot = 42;");

        Assert.Empty(fragments.Errors(StorageId));
    }

    private void BuildHolder(string member)
    {
        var box = HandBuiltModel.Class("Box<>");
        _ = DeclarationFragments.Parameter(box, box.Scope, "T");
        fragments.Register(box);
        _ = fragments.BuildClass("Holder", $"public class Holder {{ {member} }}");
    }
}