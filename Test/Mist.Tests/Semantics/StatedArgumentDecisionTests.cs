using System.Reflection;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class StatedArgumentDecisionTests
{
    [Fact]
    public void OnlyTheSelectedAssemblyProvidesTheDecisionsAndTheirContracts()
    {
        var target = typeof(StatedArgumentDecisionTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;

        foreach(var type in new[]
        {
            typeof(StatedArguments), typeof(StatedShapes), typeof(StatedCandidates), typeof(StatedSettlement), typeof(StatedBinding), typeof(StatedMember),
            typeof(IStatedFacts), typeof(IStatedReading), typeof(IStatedReadings), typeof(IStatedAttempt), typeof(IStatedAttempts),
        })
        {
            Assert.Equal(target, type.Assembly.GetName().Name);
            Assert.Equal(target == "Mist.Core", typeof(StatedMethodArguments).Assembly.GetType(type.FullName!) is not null);
        }
    }

    [Theory]
    [InlineData(true, false, "Keep")]
    [InlineData(false, true, "Bind")]
    [InlineData(false, false, "Refuse")]
    public void OnlyAMethodGroupTakesArgumentsAndAnEarlierFailureStaysAsItIs(bool failed, bool isGroup, string expected)
    {
        Assert.Equal(expected, StatedArguments.Member(failed, isGroup).ToString());
    }

    /// In a slot list <c>!</c> marks a dependent slot, <c>*</c> an unbracketed pack and <c>=</c> a slot object shared by name.
    [Theory]
    [InlineData("b(T) c(T,U)", "common:text", "resolve", "b c", "")]
    [InlineData("b(T) a(N!) c(U)", "a:3 b:text", "for:a for:b", "b a c", "a:a b:b c:b")]
    [InlineData("a(N!) b(M!)", "a:3 b:3", "for:a for:b", "a b", "a:a b:b")]
    [InlineData("a(=N!) b(=N!)", "a:3", "for:a", "a b", "a:a b:a")]
    [InlineData("a(N!) d(T,U)", "a:3", "for:a", "a d", "a:a")]
    [InlineData("a(N!) b(T)", "a:bad b:text", "for:a for:b", "b", "b:b")]
    [InlineData("a(N!) b(T)", "a:text b:text", "for:a for:b", "b", "b:b")]
    [InlineData("a(N!) b(T)", "a:3 b:3", "for:a for:b", "a", "a:a")]
    [InlineData("a(N!) b(T)", "a:bad b:bad", "for:a for:b", "a b", "a:a b:b")]
    [InlineData("a(N!) p(Ts*)", "a:3 common:text", "for:a shared pack:p", "a p", "a:a p:common+")]
    [InlineData("a(N!) p(Ts*)", "a:3 common:bad", "for:a shared", "a", "a:a")]
    [InlineData("a(N!) p(Ts*)", "a:bad common:text", "for:a shared pack:p", "p", "p:common+")]
    [InlineData("a(N!) p(Ts*)", "a:bad common:...", "for:a shared replay pack:p", "p", "p:common+")]
    [InlineData("a(N!) p(T,U,Ts*)", "a:bad common:text", "for:a shared pack:p", "p", "")]
    [InlineData("a(N!,Ts*)", "a:3,text", "for:a pack:a", "a", "a:a+")]
    [InlineData("p(Ts*) b(T) q(T,Ts*)", "common:...", "resolve pack:p", "p", "p:common+")]
    [InlineData("b(T,U)", "common:...", "resolve", "b", "")]
    [InlineData("p(T,U,Ts*) b(T)", "common:text", "resolve pack:p", "p b", "")]
    public void AListIsReadOncePerShapeAndByTheCandidatesThatTakeIt(
        string declared, string answers, string events, string candidates, string readings)
    {
        var group = new Group(declared, answers);

        var bound = group.Bind();

        Assert.Null(bound.RefusedSpread);
        Assert.Equal(events, string.Join(" ", group.Readings.Events));
        Assert.Equal(candidates, Names(bound.Candidates));
        Assert.Equal(readings, group.Readings.Kept(group.Candidates));
    }

    [Theory]
    [InlineData("b(T) c(U)", "common:...", "resolve", 0)]
    [InlineData("b(T,U)", "common:text,...", "resolve", 1)]
    [InlineData("p(Ts*,T) b(T,U)", "common:text,...", "resolve", 1)]
    [InlineData("a(N!)", "a:... common:...", "for:a shared replay", 0)]
    public void ASpreadNoCandidateOfTheCountAcceptsIsRefusedWhereTheFirstOneRefusesIt(string declared, string answers, string events, int position)
    {
        var group = new Group(declared, answers);

        Assert.Equal(position, group.Bind().RefusedSpread);
        Assert.Equal(events, string.Join(" ", group.Readings.Events));
    }

    [Theory]
    [InlineData("b(T)", "common:text", "text")]
    [InlineData("b(T) a(N!)", "a:bad b:text", "text")]
    [InlineData("b(T) a(N!)", "a:3 b:text", "3")]
    [InlineData("a(N!) p(Ts*)", "a:3 common:text", "text")]
    public void TheGroupStatesTheSharedListOrElseTheFirstReadingLeft(string declared, string answers, string stated)
    {
        Assert.Equal(stated, Assert.Single(new Group(declared, answers).Bind().Arguments!).Name);
    }

    [Theory]
    [InlineData("b(T)", "common:text", "x z")]
    [InlineData("a(N!)", "a:3", "")]
    [InlineData("p(Ts*)", "common:text", "")]
    [InlineData("p(T,U,Ts*)", "common:text", "x z")]
    public void ALessSpecificCandidateWidensOnlyAListNoCandidateReadsForItself(string declared, string answers, string expected)
    {
        var lessSpecific = Group.Declare("x(T) y(N!) z(T,U) w(Ts*)");

        Assert.Equal(expected, Names(new Group(declared, answers).Bind(lessSpecific).LessSpecific));
    }

    [Fact]
    public void AListEveryCandidateTakesKeepsTheGroupsOwnList()
    {
        var group = new Group("a(N!) b(T)", "a:3 b:text");

        Assert.Same(group.Candidates, group.Bind().Candidates);
    }

    private static string Names(IEnumerable<IMethod> methods)
    {
        return string.Join(" ", methods.Select(method => method.Name));
    }

    private sealed class Group(string declared, string answers)
    {
        public IReadOnlyList<Method> Candidates { get; } = Declare(declared);

        public Readings Readings { get; } = new(answers);

        public StatedBinding Bind(IReadOnlyList<Method>? lessSpecific = null)
        {
            return StatedArguments.Bind(Candidates, lessSpecific ?? [], Readings.Written, new Facts(), Readings);
        }

        public static IReadOnlyList<Method> Declare(string declared)
        {
            var shared = new Dictionary<string, TypeParameter>();
            return [.. declared.Split(' ').Select(declaration =>
            {
                var (name, slots) = (declaration[..1], declaration[2..^1].Split(','));
                var method = new Method(name, HandBuiltModel.Class("Result"), [], DeclarationFragments.Public);
                method.TypeParametersList.AddRange(slots.Select((slot, ordinal) =>
                    slot[0] == '=' && shared.TryGetValue(slot, out var known) ? known : shared[slot] = Slot(slot, ordinal)));
                return method;
            })];
        }

        private static TypeParameter Slot(string written, int ordinal)
        {
            return new TypeParameter(written.Trim('=', '!', '*'), ordinal, new Scope(null), null)
            {
                IsDependent = written.Contains('!'),
                PackKind = written.Contains('*') ? TypePackKind.Unbracketed : TypePackKind.None,
            };
        }
    }

    private sealed record Reading(string Name, IReadOnlyList<IMistType> Arguments) : IStatedReading;

    private sealed class Readings : IStatedReadings
    {
        private readonly Dictionary<string, Reading> answers;
        private readonly Dictionary<IMethod, Reading> kept = new(ReferenceEqualityComparer.Instance);

        public Readings(string answers)
        {
            this.answers = answers.Split(' ').Select(answer => answer.Split(':'))
                .ToDictionary(answer => answer[0], answer => new Reading(answer[0], [.. answer[1].Split(',').Select(name => HandBuiltModel.Class(name))]));
        }

        public int Written => answers.Values.First().Arguments.Count;

        public List<string> Events { get; } = [];

        public string Kept(IEnumerable<IMethod> candidates)
        {
            return string.Join(" ", candidates.Where(kept.ContainsKey).OrderBy(candidate => candidate.Name, StringComparer.Ordinal)
                .Select(candidate => $"{candidate.Name}:{kept[candidate].Name}"));
        }

        public IStatedReading Resolve()
        {
            Events.Add("resolve");
            return answers["common"];
        }

        public IStatedReading TryShared()
        {
            Events.Add("shared");
            return answers["common"];
        }

        public void ReplayShared()
        {
            Events.Add("replay");
        }

        public IStatedReading TryFor(IMethod candidate)
        {
            Events.Add($"for:{candidate.Name}");
            return answers[candidate.Name];
        }

        public IReadOnlyList<IMistType>? Pack(IMethod candidate, int absorbing, IReadOnlyList<IMistType> written)
        {
            Events.Add($"pack:{candidate.Name}");
            return written.Count < candidate.TypeParameters.Count - 1 ? null : written;
        }

        public IStatedReading Packed(IStatedReading reading, IReadOnlyList<IMistType> bound)
        {
            return new Reading($"{((Reading)reading).Name}+", bound);
        }

        public IStatedReading? Of(IMethod candidate)
        {
            return kept.GetValueOrDefault(candidate);
        }

        public void Keep(IMethod candidate, IStatedReading reading)
        {
            kept[candidate] = (Reading)reading;
        }

        public void Forget(IMethod candidate)
        {
            _ = kept.Remove(candidate);
        }
    }

    private sealed class Facts : IStatedFacts
    {
        public int? AbsorbingSlot(IMethod candidate)
        {
            var index = ((Method)candidate).TypeParametersList.FindIndex(slot => slot.IsPack);
            return index < 0 ? null : index;
        }

        public bool AcceptsSpread(IMethod candidate, int written, int position)
        {
            return AbsorbingSlot(candidate) == position;
        }

        public bool HasSlot(IMethod candidate, int written)
        {
            return ((Method)candidate).TypeParametersList.Exists(slot => slot is { IsDependent: true, IsPack: false });
        }

        public bool IsDependent(ITypeParameter slot)
        {
            return ((TypeParameter)slot).IsDependent;
        }

        public bool IsPack(ITypeParameter slot)
        {
            return ((TypeParameter)slot).IsPack;
        }

        public bool IsSpread(IMistType argument)
        {
            return argument.Name == "...";
        }

        public bool IsFailed(IMistType argument)
        {
            return argument.Name == "bad";
        }

        public bool IsValue(IMistType argument)
        {
            return argument.Name == "3";
        }
    }
}