using Mist.Generated;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class FlagUnionPatternBindingTests
{
    [Fact]
    public void AUnionOfFlagMembersNamesThePatternOperators()
    {
        var fragments = new BindingFragments();
        var flags = HandBuiltModel.Enum("Access", fragments.Built.Type("Byte"));
        flags.IsFlags = true;
        flags.MembersList.Add(new("Read", false, null));
        fragments.Types.DeclareTopLevelType("Access", flags);
        var named = new NamedSingleTypeRefSingleTypeRefNode
        {
            Name = new QualifiedIdentifierNode { IDENTIFIER = BindingFragments.Token("Access"), IDENTIFIERs = [BindingFragments.Token("Read")] },
        };
        var syntax = new PatternNode
        {
            OrPattern = new OrPatternNode
            {
                Left = new AndPatternNode
                {
                    Left = new DirectPatternUnaryPatternNode
                    {
                        Primary = new BareTypePatternPrimaryPatternNode { Type = new TypeReferenceNode { First = named, SingleTypeRefs = [named] } },
                    },
                },
            },
        };

        Assert.True(PatternBinder.Bind(syntax, flags, fragments.Binding, fragments.Builder)!.IsFailed);
        var finding = Assert.Single(fragments.Diagnostics.ToImmutableArray());
        Assert.Contains("'and' or 'or'", finding.ToString(), StringComparison.Ordinal);
    }
}