using Mist.ProgramModel.Construction.Binding;

namespace Mist.Tests.Semantics;

public sealed class ExtensionReuseTests
{
    [Theory]
    [Trait("Tier", "1")]
    [InlineData(null, null)]
    [InlineData("", "")]
    [InlineData("a.Put(a_1, a) // hidden 23", "23,Put,a,a_1,hidden")]
    public void SourceWordsAreOrdinalAndUnknownSourceRemainsUnknown(string? source, string? expected)
    {
        var words = ExtensionWords.Of(source);
        Assert.Equal(expected, words is null ? null : string.Join(',', words.Order(StringComparer.Ordinal)));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(null, "A,Z,a,z")]
    [InlineData("a z", "a,z")]
    [InlineData("", "")]
    public void RelevantLocalsKeepTheInnermostNameInOrdinalOrder(string? source, string expected)
    {
        var inner = new Local("a", new object());
        IExtensionLocal[] outward = [new Local("z", new object()), inner, new Local("a", new object()), new Local("A", new object()), new Local("Z", new object())];
        var result = ExtensionReuse.Visible(ExtensionWords.Of(source), outward);
        Assert.Equal(expected, string.Join(',', result.Cast<Local>().Select(local => local.Name)));
        if(result.Any(item => ((Local)item).Name == "a"))
        {
            Assert.Same(inner, result.Single(item => ((Local)item).Name == "a"));
        }
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(10)]
    [InlineData(11)]
    [InlineData(12)]
    [InlineData(13)]
    [InlineData(14)]
    [InlineData(15)]
    public void EveryContextFactSeparatesChoices(int changed)
    {
        var environment = new Environment();
        var first = ExtensionReuse.At(environment, null);
        if(changed < 13)
        {
            environment.Facts[changed] = environment.Facts[changed] is bool flag ? !flag : changed == 1 ? "Other" : new object();
        }
        else
        {
            var local = environment.Locals[0];
            environment.Locals[0] = changed switch
            {
                13 => local with { Name = "other" },
                14 => local with { Type = new object() },
                _ => local with { Narrowed = new object() },
            };
        }

        var second = ExtensionReuse.At(environment, null);
        var cache = new ExtensionDecisionCache();
        cache.Made(first, false);
        Assert.False(cache.Known(first));
        Assert.Null(cache.Known(second));
        cache.Made(second, true);
        Assert.True(cache.Known(second));
        Assert.False(cache.Known(first));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void UnnamedLocalsAreNeitherKeyedNorAskedForTheirNarrowing()
    {
        var environment = new Environment();
        var names = ExtensionWords.Of("other");
        var first = ExtensionReuse.At(environment, names);
        environment.Locals[0] = new Local("a", new object(), new object());
        Assert.Equal(first, ExtensionReuse.At(environment, names));
        Assert.Equal(0, environment.NarrowingReads);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void EqualPartsAreCopiedAndHashCollisionsDoNotReuseAnotherChoice()
    {
        object?[] parts = [new Collision(), "name", null, true];
        var first = new ExtensionMeeting(parts.Select(ExtensionReadings.PartOf).ToArray());
        var equal = new ExtensionMeeting([ExtensionReadings.PartOf(parts[0]), ExtensionReadings.PartOf(new string("name".ToCharArray())), ExtensionReadings.PartOf(null), ExtensionReadings.PartOf(true)]);
        parts[0] = new Collision();
        var different = new ExtensionMeeting(parts.Select(ExtensionReadings.PartOf).ToArray());
        Assert.Equal(first.GetHashCode(), different.GetHashCode());
        Assert.Equal(first, equal);
        Assert.NotEqual(first, different);
        var cache = new ExtensionDecisionCache();
        cache.Made(first, false);
        cache.Made(different, true);
        Assert.False(cache.Known(equal));
        Assert.True(cache.Known(different));
        Assert.True(default(ExtensionMeeting).Equals(default));
        Assert.False(first.Equals(null));
    }

    private sealed class Collision
    {
        public override int GetHashCode()
        {
            return 17;
        }
    }

    private sealed record Local(string Name, object Type, object? Narrowed = null) : IExtensionLocal
    {
        public int NarrowingReads { get; private set; }
        public IExtensionPart Named => ExtensionReadings.PartOf(Name);
        IExtensionPart IExtensionLocal.Type => ExtensionReadings.PartOf(Type);
        IExtensionPart IExtensionLocal.Narrowed
        {
            get
            {
                NarrowingReads++;
                return ExtensionReadings.PartOf(Narrowed);
            }
        }
    }

    private sealed class Environment : IExtensionEnvironment
    {
        public object?[] Facts { get; } = [new object(), "Put", new object(), false, new object(), false, false, false, false, null, false, false, false];
        public Local[] Locals { get; } = [new("a", new object())];
        public int NarrowingReads => Locals.Sum(item => item.NarrowingReads);
        public IExtensionPart Syntax => ExtensionReadings.PartOf(Facts[0]);
        public IExtensionPart MemberName => ExtensionReadings.PartOf(Facts[1]);
        public IExtensionPart TargetType => ExtensionReadings.PartOf(Facts[2]);
        public IExtensionPart TargetFailed => ExtensionReadings.PartOf(Facts[3]);
        public IExtensionPart ReturnType => ExtensionReadings.PartOf(Facts[4]);
        public IExtensionPart ReturnFailed => ExtensionReadings.PartOf(Facts[5]);
        public IExtensionPart IsOperand => ExtensionReadings.PartOf(Facts[6]);
        public IExtensionPart IsAsync => ExtensionReadings.PartOf(Facts[7]);
        public IExtensionPart InLambda => ExtensionReadings.PartOf(Facts[8]);
        public IExtensionPart Settled => ExtensionReadings.PartOf(Facts[9]);
        public IExtensionPart FlagsWithheld => ExtensionReadings.PartOf(Facts[10]);
        public IExtensionPart FlagsSecondChoice => ExtensionReadings.PartOf(Facts[11]);
        public IExtensionPart EnumsWithheld => ExtensionReadings.PartOf(Facts[12]);
        public IEnumerable<IExtensionLocal> Outward => Locals;
    }
}