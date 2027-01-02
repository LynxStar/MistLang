using Mist.Generated;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

[Trait("Tier", "2")]
public sealed class AttributeDeferralTests
{
    [Fact]
    public void NestedBatchesKeepTheirOwnOrderAndTheEnclosingOneResumes()
    {
        var deferral = new AttributeDeferral();
        var target = new Target();

        var outer = deferral.Open();
        take("[A, B]", "[C]");
        var inner = deferral.Open();
        take("[D]");
        deferral.Close(inner);
        take("[E]");
        deferral.Close(outer);
        Assert.Empty(target.Added);

        take("[F]");
        inner.Resolve();
        outer.Resolve();

        Assert.Equal(["F", "D", "A", "B", "C", "E"], target.Added);

        void take(params string[] lists)
        {
            deferral.Take([.. lists.Select(list => ParsedSyntax.Parse(list, MistParser.WithPositions.ParseAttributeList))], target, TypeReading.Instance);
        }
    }

    private sealed class Target : IAttributeTarget
    {
        public List<string> Added { get; } = [];

        public TypeResult? Probe(string name)
        {
            return null;
        }

        public void Add(AttributeNode node, IMistType? verified)
        {
            Added.Add(node.Name.IDENTIFIER.Lexeme);
        }
    }
}