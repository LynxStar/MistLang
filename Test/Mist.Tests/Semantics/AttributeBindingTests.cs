using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class AttributeBindingTests
{
    [Fact]
    public void WrittenNameThatIsNotAnAttribute_LosesToTheSuffixedOne()
    {
        var written = new ClassType("Range", "System", null, null, null);
        var suffixed = new ClassType("RangeAttribute", "System", null, null, null)
        {
            BaseType = new ClassType("Attribute", "System", null, null, null),
        };
        var model = new HandBuiltModel().Model;
        var builder = new BuilderContext(model, new DiagnosticBag(), NullAmbientTypeProvider.Instance).Attributes;
        var applied = new List<DeclaredAttribute>();
        var attribute = new AttributeNode { Name = BindingFragments.Name("Range") };

        builder.Build([new AttributeListNode { Attribute = attribute }], applied, new CandidateScope(written, suffixed));

        Assert.Same(suffixed, Assert.Single(applied).AttributeType);
    }

    private sealed class CandidateScope(ClassType written, ClassType suffixed) : Scope(null)
    {
        protected override LookupResult LookupSelf(LookupRequest request)
        {
            return request.Name switch
            {
                "Range" => new TypeResult(written),
                "RangeAttribute" => new TypeResult(suffixed),
                _ => new NotFoundResult(),
            };
        }
    }
}