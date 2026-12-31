using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

public sealed class RefinedReferenceContractDecisionTests
{
    private readonly HandBuiltRefinements h = new();

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(true, "positive", null)]
    [InlineData(false, "positive", null)]
    [InlineData(true, "nonnegative", "MIST0284")]
    [InlineData(true, "plain", "MIST0284")]
    [InlineData(false, "strong", "MIST0283")]
    [InlineData(false, "nonnegative", "MIST0283")]
    public void AReferenceContractRequiresEquivalentStorage(bool returns, string implementation, string? expected)
    {
        var promised = Type("positive");
        var implemented = Type(implementation);
        var finding = returns
            ? RefinementContracts.ReturnFinding(implemented, promised, byReference: true)
            : RefinementContracts.ParameterFinding(promised, implemented, byReference: true);

        Assert.Equal(expected, finding?.Number.Value);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true, "positive", null)]
    [InlineData(false, "positive", null)]
    [InlineData(true, "strong", "MIST0284")]
    [InlineData(false, "nonnegative", "MIST0283")]
    public void AReferenceContractReadsTheStorageTypeOfTheClosedInheritedMember(bool returns, string implementation, string? expected)
    {
        var fragment = new DeclarationFragments();
        var contract = fragment.Abstract(returns ? "IFactory<>" : "IWriter<>");
        var parent = fragment.Class("Base<>");
        var child = fragment.Class(returns ? "Factory" : "Writer");
        var promised = Type("positive");
        var implemented = Type(implementation);
        var interner = fragment.Built.Interner;
        var promise = Parameter(contract);
        var actual = Parameter(parent);
        child.BaseAbstractTypes.Add(interner.GetOrCreateConstructedType(contract, [promised]));
        child.BaseType = interner.GetOrCreateConstructedType(parent, [implemented]);
        var slot = new Field("held", actual, OwnershipKind.Unrestricted, new MemberModifiers { Accessibility = Accessibility.Protected })
        {
            DeclaringType = parent,
        };
        var body = returns
            ? HandBuiltModel.Block(new ReturnStatement(new FieldReferenceExpression(HandBuiltModel.Node(), slot), actual, isRef: true))
            : HandBuiltModel.Block();
        if(returns)
        {
            parent.FieldsList.Add(slot);
        }

        void add(MemberType owner, IMistType type)
        {
            var modifiers = DeclarationFragments.Public with { IsRef = returns };
            var name = returns ? "Make" : "Fill";
            var method = new Method(name, returns ? type : h.Built.Type("Void"),
                returns ? [] : [new Parameter("value", type, new ParameterModifier { IsRef = true, Direction = ByRefDirection.Ref })],
                modifiers)
            {
                DeclaringType = owner,
                Scope = new MethodScope(owner.Scope),
                DeclarationNode = HandBuiltModel.Node(37),
                Body = owner == parent ? body : null,
            };
            owner.MethodsList.Add(method);
        }

        add(contract, promise);
        add(parent, actual);
        var analyzer = new RefinementAnalyzer();
        var diagnostics = new DiagnosticBag();
        var context = fragment.Built.Context(analyzer, diagnostics, types: fragment.Types);

        RefinementContracts.Judge(context, child, new LiftedReturns(new FlowGraphs()));

        if(expected is null)
        {
            Assert.Empty(diagnostics.ToImmutableArray());
        }
        else
        {
            var finding = Assert.Single(diagnostics.ToImmutableArray());
            Assert.Equal(expected, finding.Number.Value);
            Assert.Equal(child.DeclarationNode!.Span.Start, Assert.IsType<SourceRange>(finding.Location).Offset);
        }
    }

    private static TypeParameter Parameter(MemberType owner)
    {
        var parameter = new TypeParameter("T", 0, owner.Scope, owner);
        owner.TypeParametersList.Add(parameter);
        return parameter;
    }

    private IMistType Type(string name)
    {
        return name switch
        {
            "plain" => h.Int,
            "positive" => h.Refine(h.Int, ComparisonKind.GreaterThan, 0L, "Positive"),
            "nonnegative" => h.Refine(h.Int, ComparisonKind.GreaterThanOrEqual, 0L, "NonNegative"),
            "strong" => h.Refine(h.Int, ComparisonKind.GreaterThanOrEqual, 2L, "Strong"),
            _ => throw new ArgumentOutOfRangeException(nameof(name)),
        };
    }
}