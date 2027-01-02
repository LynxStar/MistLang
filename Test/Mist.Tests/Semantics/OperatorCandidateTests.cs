using System.Reflection;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class OperatorCandidateTests
{
    [Fact]
    public void OnlyTheSelectedAssemblyProvidesOperatorSelection()
    {
        var target = typeof(OperatorCandidateTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;
        var compiler = typeof(OperatorSelection).Assembly;

        foreach(var type in new[] { typeof(OperatorCandidates), typeof(OperatorOutcome), typeof(IOperatorCandidate), typeof(IOperatorSite) })
        {
            Assert.Equal(target, type.Assembly.GetName().Name);
            Assert.Equal(target == compiler.GetName().Name, compiler.GetType(type.FullName!) is not null);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ARepeatedDiscoveryClosesOnceEvenOnFailure(bool succeeds)
    {
        var owner = HandBuiltModel.Class("Owner");
        var declaration = new Operator(OperatorKind.Plus, owner, [new Parameter("a", owner), new Parameter("b", owner)], new MemberModifiers());
        var first = new ClosedOperator(declaration, owner, TypeSubstitution.Empty, [owner, owner], owner);
        var site = new ClosingSite(succeeds);
        var candidates = new OperatorCandidates([owner, owner], owner, site, RankingRelations.Instance);

        candidates.Add(first with { Owner = HandBuiltModel.Class("Owner") });
        candidates.Add(first);
        candidates.Add(first with { });
        var outcome = candidates.Decide();

        Assert.Same(first, Assert.Single(site.Attempts));
        Assert.Same(succeeds ? first : null, outcome.Winner);
        Assert.Empty(outcome.Tied);
    }

    private sealed class ClosingSite(bool succeeds) : IOperatorSite
    {
        public List<IOperatorCandidate> Attempts { get; } = [];

        public IOperatorCandidate? Close(IOperatorCandidate candidate)
        {
            Attempts.Add(candidate);
            return succeeds ? candidate : null;
        }

        public bool Accepts(IMistType target, IMistType operand)
        {
            return ReferenceEquals(target, operand);
        }

        public bool IsImplicit(IMistType operand, IMistType target)
        {
            throw new InvalidOperationException();
        }

        public bool ConstantFits(int index, IMistType target)
        {
            throw new InvalidOperationException();
        }

        public bool MoreSpecific(IOperator left, IOperator right)
        {
            throw new InvalidOperationException();
        }
    }
}