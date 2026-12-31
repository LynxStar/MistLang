using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

[Trait("Tier", "2")]
public sealed class ConcreteTypeBodyConstructionTests
{
    private readonly BindingFragments f = new();

    [Fact]
    public void ASlotInAClassIsRefusedAndTheMembersAroundItAreStillBuilt()
    {
        var holder = Build(Class("class Holder { Int32 before; type Item; Int32 after; }"));

        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0336", diagnostic.Number.Value);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal(30, diagnostic.Position().Start.Column);
        Assert.Equal(["before", "after"], holder.FieldsList.Select(field => field.Name));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void EveryDefaultBlockAfterTheFirstIsRefusedAndTheFirstIsKept(int count)
    {
        var defaults = string.Join("\n", Enumerable.Range(0, count).Select(i => $"    default {{ f{i} = zero }}"));
        var declaration = Class($"class Holder {{\n{defaults}\n}}");
        var blocks = declaration.TypeBody.Members.Cast<DefaultBlockMemberMemberDeclarationNode>().Select(member => member.DefaultBlock).ToArray();

        var holder = Build(declaration);

        var refusals = f.Diagnostics.ToImmutableArray();
        Assert.Equal(Enumerable.Repeat("MIST0337", count - 1), refusals.Select(diagnostic => diagnostic.Number.Value));
        Assert.Equal(Enumerable.Range(3, count - 1).Select(line => (line, 5)),
            refusals.Select(diagnostic => (diagnostic.Position().Start.Line, diagnostic.Position().Start.Column)));
        Assert.All(refusals, diagnostic =>
        {
            Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
            Assert.Contains("'Holder'", diagnostic.Message);
        });
        Assert.Same(blocks[0], holder.DefaultBlock!.DeclarationNode);
        Assert.Equal("f0", Assert.Single(holder.DefaultBlock.Entries).FieldName);
    }

    [Fact]
    public void OneDefaultBlockIsTheTypesDefaultBlock()
    {
        var declaration = Class("class Holder { Int32 count; default { count = zero } }");
        var block = Assert.IsType<DefaultBlockMemberMemberDeclarationNode>(declaration.TypeBody.Members[1]).DefaultBlock;

        var holder = Build(declaration);

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.Same(block, holder.DefaultBlock!.DeclarationNode);
        Assert.Equal("count", Assert.Single(holder.DefaultBlock.Entries).FieldName);
    }

    private ClassType Build(BodyTypeTypeDeclarationNode declaration)
    {
        var holder = new ClassType("Holder", "Probe", f.Types, null, declaration);
        new ConcreteTypeBuilder(f.Builder, f.Builder.Resolver).Build(holder);
        return holder;
    }

    private static BodyTypeTypeDeclarationNode Class(string text)
    {
        return Assert.IsType<BodyTypeTypeDeclarationNode>(ParsedSyntax.Parse(text, MistParser.WithPositions.ParseTypeDeclaration));
    }
}