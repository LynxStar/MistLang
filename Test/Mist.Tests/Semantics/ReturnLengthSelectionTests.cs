using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class ReturnLengthSelectionTests
{
    private readonly IMistType domain = HandBuiltModel.Class("Domain");
    private readonly IMistType root = HandBuiltModel.Class("Return");
    private readonly IMistType held = HandBuiltModel.Class("Held");

    [Fact]
    public void UnrelatedReturnsAreReferenceIdenticalAndDoNotRewrite()
    {
        var steps = new Steps(domain, [], [], []);

        Assert.Same(root, ReturnLengthSelection.Close(root, steps));
        Assert.Empty(steps.Events);
    }

    [Theory]
    [InlineData("n", 2, true, true, "unknown, written:1, slots, dependent, capture:1:count + 1")]
    [InlineData("n", 2, false, true, "unknown, slots, dependent, capture:1:n")]
    [InlineData("N", 2, true, false, "unknown")]
    [InlineData("missing", 2, true, false, "unknown")]
    [InlineData("n", 1, true, false, "unknown")]
    public void SelectionUsesOrdinalNamesPlacedPositionsAndSpellingFallback(string name, int argumentCount, bool written, bool captured, string expected)
    {
        var steps = new Steps(domain, [held], ["first", name], [held]) { ArgumentCount = argumentCount, WrittenCount = written ? 2 : 0 };

        var result = ReturnLengthSelection.Close(root, steps);

        Assert.Same(captured ? steps.Captured : steps.UnknownValue, result);
        Assert.Equal(expected, string.Join(", ", steps.Events));
        Assert.Same(domain, steps.AskedDomain);
    }

    [Theory]
    [InlineData("unresolved", "unknown, slots")]
    [InlineData("wrong arity", "unknown, slots")]
    [InlineData("not dependent", "unknown, slots, dependent")]
    [InlineData("capture refused", "unknown, slots, dependent, capture:0:n")]
    public void RefusedCapturesUseTheHeldDomainAndCacheTheRefusal(string shape, string expected)
    {
        var steps = new Steps(domain, [held], ["n"], [held, held]);
        steps.Slots = shape switch
        {
            "unresolved" => null,
            "wrong arity" => [steps.Slot],
            _ => [steps.Slot, steps.Slot],
        };
        steps.Dependent = shape != "not dependent";
        steps.RefusesCapture = shape == "capture refused";

        Assert.Same(steps.UnknownValue, ReturnLengthSelection.Close(root, steps));
        Assert.Equal(expected, string.Join(", ", steps.Events));
        Assert.Equal(2, steps.Replacements.Count);
        Assert.All(steps.Replacements, replacement => Assert.Same(steps.UnknownValue, replacement));
    }

    [Fact]
    public void DistinctHeldValuesWithTheSameNameCaptureInFirstUseOrderAndRepeatedIdentityReuses()
    {
        var other = HandBuiltModel.Class("Held");
        var untouched = HandBuiltModel.Class("Untouched");
        var steps = new Steps(domain, [held, other], ["n", "n"], [other, untouched, held, other]);

        _ = ReturnLengthSelection.Close(root, steps);

        Assert.Equal(new[] { other, held }, steps.DomainsRead);
        Assert.Equal(2, steps.Events.Count(e => e == "capture:0:n"));
        Assert.Same(steps.Captured, steps.Replacements[0]);
        Assert.Same(untouched, steps.Replacements[1]);
        Assert.Same(steps.Captured, steps.Replacements[2]);
        Assert.Same(steps.Replacements[0], steps.Replacements[3]);
    }

    private sealed class Steps : IReturnLengthSteps
    {
        private readonly IMistType domain;
        private readonly IReadOnlyList<IMistType> held;
        private readonly IReadOnlyList<string> names;
        private readonly IReadOnlyList<IMistType> parts;

        public Steps(IMistType domain, IReadOnlyList<IMistType> held, IReadOnlyList<string> names, IReadOnlyList<IMistType> parts)
        {
            this.domain = domain;
            this.held = held;
            this.names = names;
            this.parts = parts;
            Slots = [Slot, Slot];
        }

        public IEqualityComparer<IMistType> Identity => ReferenceEqualityComparer.Instance;
        public List<string> Events { get; } = [];
        public List<IMistType> Replacements { get; } = [];
        public List<IMistType> DomainsRead { get; } = [];
        public IMistType Captured { get; } = HandBuiltModel.Class("Capture");
        public IMistType UnknownValue { get; } = HandBuiltModel.Class("Unknown");
        public IMistType? AskedDomain { get; private set; }
        public TypeParameter Slot { get; } = new("Length", 1, new Scope(null), null);
        public IReadOnlyList<ITypeParameter>? Slots { get; set; }
        public bool Dependent { get; set; } = true;
        public bool RefusesCapture { get; set; }
        public int ParameterCount => names.Count;
        public int ArgumentCount { get; set; } = 1;
        public int WrittenCount { get; set; }

        public bool AnyHeld(IMistType type)
        {
            return held.Count > 0;
        }

        public IMistType Rewrite(IMistType type, Func<IMistType, IMistType> replace)
        {
            foreach(var part in parts)
            {
                Replacements.Add(replace(part));
            }

            return Replacements[^1];
        }

        public bool IsHeld(IMistType type)
        {
            return held.Any(h => ReferenceEquals(h, type));
        }

        public string HeldName(IMistType type)
        {
            return "n";
        }

        public IMistType HeldDomain(IMistType type)
        {
            DomainsRead.Add(type);
            return domain;
        }

        public string ParameterName(int position)
        {
            return names[position];
        }

        public string Written(int position, string fallback)
        {
            Events.Add($"written:{position}");
            return "count + 1";
        }

        public IMistType Unknown(IMistType heldDomain)
        {
            Events.Add("unknown");
            AskedDomain = heldDomain;
            return UnknownValue;
        }

        public IReadOnlyList<ITypeParameter>? ArraySlots()
        {
            Events.Add("slots");
            return Slots;
        }

        public bool IsDependent(ITypeParameter slot)
        {
            Assert.Same(Slot, slot);
            Events.Add("dependent");
            return Dependent;
        }

        public IMistType? Capture(int position, ITypeParameter slot, string spelled)
        {
            Assert.Same(Slot, slot);
            Events.Add($"capture:{position}:{spelled}");
            return RefusesCapture ? null : Captured;
        }
    }
}