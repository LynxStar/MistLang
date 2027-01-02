using System.Reflection;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class OverloadReportingContractTests
{
    [Fact]
    public void OnlyTheSelectedAssemblyHoldsTheFailureDecisions()
    {
        var target = GetType().Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;
        var compiler = typeof(OverloadFailure).Assembly;
        foreach(var type in new[] { typeof(OverloadRetention), typeof(OverloadReporting), typeof(OverloadDescriptions), typeof(OverloadDescription),
            typeof(IOverloadRetentionSite), typeof(IOverloadReportSite), typeof(IOverloadDescriptionFamily) })
        {
            Assert.Equal(target, type.Assembly.GetName().Name);
            Assert.Equal(target == compiler.GetName().Name, compiler.GetType(type.FullName!) is not null);
        }
    }

    [Theory]
    [InlineData(-2, "suppressed")]
    [InlineData(-1, "suppressed")]
    [InlineData(0, "arity")]
    [InlineData(1, "type count")]
    [InlineData(2, "enum")]
    [InlineData(3, "conflict")]
    [InlineData(4, "uninferred")]
    [InlineData(5, "unresolvable")]
    [InlineData(6, "ambiguous")]
    public void TheFirstRefusalWinsEvenWhenLaterFailuresAreAlsoPresent(int first, string expected)
    {
        var site = new Site(first);

        OverloadReporting.Report(site);

        Assert.Equal(expected, site.Reported);
        if(first < 0)
        {
            Assert.Empty(site.Read);
        }
    }

    [Fact]
    public void AnEmptyFamilyIsNotAnAlreadyFailedSignature()
    {
        var site = new Site(0) { Empty = true };

        OverloadReporting.Report(site);

        Assert.Equal("arity", site.Reported);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CountsAreSortedAndDistinctForParametersAndTypeParameters(bool typeArguments)
    {
        Assert.Equal([1, 2], OverloadReporting.Counts(new Family(3, false), typeArguments));
    }

    private sealed class Site(int first) : IOverloadReportSite
    {
        public List<string> Read { get; } = [];
        public string Reported { get; private set; } = "suppressed";
        public bool Empty { get; init; }
        public int ArgumentCount => 1;
        public bool NoArityMatch => first <= 0;
        public bool HasEnumRefusal => first <= 2;
        public bool HasConflict => first <= 3;
        public IOverloadDescriptionFamily Candidates => new Family(Empty ? 0 : 3, first == -1);
        public IOverloadDescriptionFamily TypeArgumentMismatch => ReadFamily("counts", first <= 1 ? 3 : 0);
        public IOverloadDescriptionFamily Uninferred => ReadFamily("uninferred", first <= 4 ? 1 : 0);
        public IOverloadDescriptionFamily Unresolvable => ReadFamily("unresolvable", first <= 5 ? 1 : 0);
        public IOverloadDescriptionFamily Ambiguous => ReadFamily("ambiguous", 1);

        public bool ArgumentFailed(int index)
        {
            return first == -2;
        }

        private Family ReadFamily(string name, int count)
        {
            Read.Add(name);
            return new Family(count, false);
        }

        public void Arity()
        {
            Reported = "arity";
        }

        public void TypeArgumentCount()
        {
            Reported = "type count";
        }

        public void RefusedEnum()
        {
            Reported = "enum";
        }

        public void Conflict()
        {
            Reported = "conflict";
        }

        public void NotInferred()
        {
            Reported = "uninferred";
        }

        public void CannotResolve()
        {
            Reported = "unresolvable";
        }

        public void Tied()
        {
            Reported = "ambiguous";
        }
    }

    private sealed class Family(int count, bool failed) : IOverloadDescriptionFamily
    {
        private static readonly IMistType Value = HandBuiltModel.Class("Value");
        public int Count => count;

        public IReadOnlyList<IParameter> Parameters(int index)
        {
            return Enumerable.Repeat<IParameter>(new Parameter("p", Value), index == 0 ? 1 : 2).ToArray();
        }

        public IReadOnlyList<ITypeParameter> TypeParameters(int index)
        {
            return new ITypeParameter[index == 0 ? 1 : 2];
        }

        public IReadOnlyList<ITypeParameter> EnclosingConditions(int index)
        {
            throw new InvalidOperationException();
        }

        public bool IsMethod(int index)
        {
            return false;
        }

        public bool HasConditionName(int index)
        {
            throw new InvalidOperationException();
        }

        public bool HasFailedParameter(int index)
        {
            return failed;
        }

        public bool ConditionsSetApart()
        {
            return false;
        }

        public bool InDifferentNamespaces(int left, int right)
        {
            return false;
        }

        public string ExtensionName(int index)
        {
            throw new InvalidOperationException();
        }

        public string Identity(int index)
        {
            throw new InvalidOperationException();
        }

        public string SourceType(IMistType subject)
        {
            return subject.Name;
        }

        public string QualifiedType(IMistType subject)
        {
            throw new InvalidOperationException();
        }

        public string StructuralType(IMistType subject)
        {
            throw new InvalidOperationException();
        }
    }
}