using Mist.Backends.CSharpTranspiler.Emitter.Storage;
using Mist.Backends.CSharpTranspiler.Emitter.Tree;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend.Emitter.Tree;

[Trait("Tier", "1")]
public sealed class ArrayFindResultTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnionSearchReturnsATaggedAbsenceEvenWhenTheElementAlreadyContainsVoid(bool containsVoid)
    {
        var built = new HandBuiltModel();
        var unit = built.Type("Void");
        var union = new UnionType([built.Type("Int32"), built.Type("String"), unit]);
        var result = new CsNamed("", "WithVoid");
        var input = containsVoid ? result : new CsNamed("", "WithoutVoid");

        var (present, absent) = TreeBuilder.FindResult(input, result, union, null);

        Assert.True(absent is CsNew { Arguments: [CsLiteral tag, CsDefault] } created
            && created.Type == result && Equals(tag.Value, unit.FullyQualifiedName));
        var item = new CsVariable(Assert.Single(present.Parameters));
        var value = Assert.IsType<CsReturn>(Assert.Single(present.Body.Statements)).Value;
        if(containsVoid)
        {
            Assert.Equal(item, value);
        }
        else
        {
            Assert.True(value is CsNew { Arguments: [CsMember key, CsMember payload] } converted
                && converted.Type == result && key == new CsMember(item, "Tag") && payload == new CsMember(item, "Payload"));
        }
    }

    [Fact]
    public void AnOptionalElementDoesNotAcquireAnotherLayer()
    {
        var storage = OptionalStorage.Choose(HandBuiltModel.Struct("Int32"), new CsNamed("System", "Int32"));
        var (present, absent) = TreeBuilder.FindResult(storage.Type, storage.Type, null, storage);
        Assert.Equal(storage.Absent, absent);
        Assert.Equal(new CsVariable(Assert.Single(present.Parameters)), Assert.IsType<CsReturn>(Assert.Single(present.Body.Statements)).Value);
    }
}