using Mist.Generated;
using Mist.ProgramModel.Model.Scopes;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class MethodScopeLookupTests
{
    [Fact]
    public void AStaticMethodKeepsOutwardTypeLookupTypeOnly()
    {
        var parent = new RecordingParentScope();
        var method = new MethodScope(parent) { IsStatic = true };
        var location = ParsedSyntax.Parse("Gauge", MistParser.WithPositions.ParseSingleTypeRef);
        var request = new LookupRequest("Gauge", MemberVisibility.None, location);

        _ = method.Lookup(request);

        Assert.Equal(request, parent.Request);
    }

    [Fact]
    public void AStaticMethodNarrowsOutwardValueLookupToStaticMembers()
    {
        var parent = new RecordingParentScope();
        var method = new MethodScope(parent) { IsStatic = true };
        var location = ParsedSyntax.Postfix("Gauge").Target;
        var request = new LookupRequest("Gauge", MemberVisibility.InstanceAndStatic, location);

        _ = method.Lookup(request);

        Assert.Equal(new LookupRequest("Gauge", MemberVisibility.StaticOnly, location), parent.Request);
    }

    private sealed class RecordingParentScope() : Scope(null)
    {
        public LookupRequest? Request { get; private set; }

        internal override LookupResult Lookup(LookupRequest request)
        {
            Request = request;
            return new NotFoundResult();
        }
    }
}