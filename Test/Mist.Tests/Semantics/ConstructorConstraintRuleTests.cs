using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class ConstructorConstraintRuleTests
{
    private static readonly ClassType A = HandBuiltModel.Class("A");

    private static readonly ClassType B = HandBuiltModel.Class("B");

    [Theory]
    [InlineData("", false, "none")]
    [InlineData("", true, "new()")]
    [InlineData("A|", true, "new(A), new()")]
    [InlineData("A|B,A", true, "new(), new(A), new(B, A)")]
    [InlineData("B,A|A", false, "new(B, A), new(A)")]
    public void TheImpliedEmptySignatureComesFirstAndOnlyWhenNoneIsDeclared(string declared, bool impliesEmpty, string expected)
    {
        var constraints = new List<TypeParameterConstraint> { new KeywordConstraint(TypeParameterConstraintKind.Struct) };
        if(declared.Length > 0)
        {
            constraints.AddRange(declared.Split('|').Select(signature => new ConstructorConstraint(
                [.. signature.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(name => name == "A" ? A : B)])));
        }

        var signatures = ConstructorConstraintRules.Signatures(constraints, impliesEmpty);

        Assert.Equal(expected, string.Join(", ", ConstructorConstraintRules.Available(signatures, type => ((ClassType)type).Name)));
        Assert.All(constraints.OfType<ConstructorConstraint>(), constraint => Assert.Contains(signatures, signature => ReferenceEquals(signature, constraint.ParameterTypes)));
    }

    [Theory]
    [InlineData(Accessibility.Public, false, 1, true)]
    [InlineData(Accessibility.Public, false, 0, false)]
    [InlineData(Accessibility.Public, false, 2, false)]
    [InlineData(Accessibility.Public, true, 1, false)]
    [InlineData(Accessibility.Private, false, 1, false)]
    public void OnlyAPublicInstanceConstructorOfTheSameCountIsOffered(Accessibility accessibility, bool isStatic, int inputs, bool offered)
    {
        var constructor = new Constructor(
            "Made", A, [new Parameter("held", B)], new MemberModifiers { Accessibility = accessibility, IsStatic = isStatic });

        Assert.Equal(offered, ConstructorConstraintRules.IsOffered(constructor, inputs));
    }

    [Fact]
    public void TheFirstConstructorThatAnswersIsFoundAndNothingAfterAMismatchIsClosed()
    {
        Constructor[] declared = [Taking(B, A), Taking(A, B), Taking(A, B)];
        var inputs = new Inputs();

        var found = ConstructorConstraintRules.Find(declared, [A, B], inputs);

        Assert.Same(declared[1], found);
        Assert.Equal([B, A, B], inputs.Closed);
    }

    [Theory]
    [InlineData(false, false, "assign")]
    [InlineData(true, true, "assign")]
    [InlineData(true, false, "group")]
    public void OnlyAMethodGroupThatDidNotFailConvertsAsAGroup(bool isGroup, bool isFailed, string asked)
    {
        var fit = new Fit(isGroup, isFailed);

        Assert.True(ConstructorConstraintRules.Fits(HandBuiltModel.Literal(A), B, fit));
        Assert.Equal(asked, fit.Asked);
    }

    [Fact]
    public void OnlyATargetTypedCreationNamesItsTarget()
    {
        Assert.True(ConstructorConstraintRules.NamesTarget(BindingFragments.At<TargetTypedNewExpressionPrimaryNode>()));
        Assert.True(ConstructorConstraintRules.NamesTarget(BindingFragments.At<TargetTypedNewExpressionNoArgsPrimaryNode>()));
        Assert.False(ConstructorConstraintRules.NamesTarget(HandBuiltModel.Node()));
    }

    private static Constructor Taking(params IMistType[] inputs)
    {
        return new Constructor("Made", A, [.. inputs.Select(type => new Parameter("held", type))], DeclarationFragments.Public);
    }

    private sealed class Inputs : IConstructorInputs
    {
        public List<IMistType> Closed { get; } = [];

        public IMistType Close(IMistType declared)
        {
            Closed.Add(declared);
            return declared;
        }

        public bool IsIdentity(IMistType left, IMistType right)
        {
            return ReferenceEquals(left, right);
        }

        public bool IsSameParameter(IMistType left, IMistType right)
        {
            return false;
        }
    }

    private sealed class Fit(bool isGroup, bool isFailed) : IConstructorFit
    {
        public string Asked { get; private set; } = "";

        public bool IsMethodGroup(IFailureValue value)
        {
            return isGroup;
        }

        public bool IsFailed(IFailureValue value)
        {
            return isFailed;
        }

        public bool AcceptsGroup(IFailureValue group, IMistType target)
        {
            Asked += "group";
            return true;
        }

        public bool IsAssignable(IFailureValue value, IMistType target)
        {
            Asked += "assign";
            return true;
        }
    }
}