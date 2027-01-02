using System.Reflection;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class ComparisonBindingDecisionTests
{
    [Fact]
    public void OnlyTheSelectedAssemblySuppliesComparisonBinding()
    {
        var target = typeof(ComparisonBindingDecisionTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;
        var compiler = typeof(OperatorBinder).Assembly;
        foreach(var type in new[] { typeof(ComparisonBinding), typeof(ComparisonOperand), typeof(IComparisonSteps), typeof(IComparisonTrial) })
        {
            Assert.Equal(target, type.Assembly.GetName().Name);
            Assert.Equal(target == compiler.GetName().Name, compiler.GetType(type.FullName!) is not null);
        }
    }

    [Theory]
    [InlineData(0, 12, true, false)]
    [InlineData(2, 12, true, false)]
    [InlineData(1, null, true, false)]
    [InlineData(1, 11, true, false)]
    [InlineData(1, 13, true, false)]
    [InlineData(1, 12, false, false)]
    [InlineData(1, 12, true, true)]
    public void OnlyASingleEligibleReportAtTheOperandEndRejectsTypeArguments(
        int count, int? end, bool eligible, bool rejected)
    {
        var trial = new Trial(count, end, eligible);

        Assert.Equal(rejected, ComparisonBinding.RejectsTypeArguments(trial, 12));
        Assert.Equal(count == 1 && end == 12, trial.ReadDescriptor);
    }

    private sealed class Trial(int count, int? end, bool eligible) : IComparisonTrial
    {
        public bool ReadDescriptor { get; private set; }
        public int Count { get; } = count;
        public IFailureValue Value => throw new InvalidOperationException();

        public int? RangeEnd(int index)
        {
            Assert.Equal(1, Count);
            Assert.Equal(0, index);
            return end;
        }

        public bool EligibleDescriptor(int index)
        {
            Assert.Equal(0, index);
            ReadDescriptor = true;
            return eligible;
        }

        public void Commit()
        {
            throw new InvalidOperationException();
        }

        public void Discard()
        {
            throw new InvalidOperationException();
        }
    }
}