using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.CloneFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class CloneConformanceTests
{
    private readonly CloneFragments f = new();

    [Fact]
    public void AnOwnedTypesCloneThatDoesNotReturnOwnedDoesNotFillIClonable()
    {
        var diagnostic = Assert.Single(Conform(Class("Engine", owned: true), ownedReturn: false));

        Assert.Equal("MIST0186", diagnostic.Number.Value);
        Assert.Contains("'owned Engine Clone()'", diagnostic.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("owned-type-owned-clone")]
    [InlineData("ordinary-type-plain-clone")]
    [InlineData("ordinary-type-owned-clone")]
    [InlineData("copyable-owned-struct-plain-clone")]
    public void AFillerThatKeepsTheSlotsPromiseFillsIClonable(string shape)
    {
        var point = new StructType("Point", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>(37))
        {
            Modifiers = Public with { IsOwned = true, IsReadonly = true },
        };
        _ = Constructor(point);

        var found = shape switch
        {
            "owned-type-owned-clone" => Conform(Class("Engine", owned: true), ownedReturn: true),
            "ordinary-type-plain-clone" => Conform(Class("Cache"), ownedReturn: false),
            "ordinary-type-owned-clone" => Conform(Class("Cache"), ownedReturn: true),
            _ => Conform(point, ownedReturn: false),
        };

        Assert.Empty(found);
    }

    private IReadOnlyList<Diagnostic> Conform(ConcreteType type, bool ownedReturn)
    {
        type.BaseAbstractTypes.Add(f.ClonableOf(type));
        type.MethodsList.Add(new Method("Clone", type, [], Public with { IsOwned = ownedReturn })
        {
            DeclaringType = type,
            DeclarationNode = HandBuiltModel.Node(37),
            Body = HandBuiltModel.Block(Return(New(type))),
        });
        return f.Model.Analyze(new ConformanceAnalyzer(), types: [f.Clonable, type]);
    }
}