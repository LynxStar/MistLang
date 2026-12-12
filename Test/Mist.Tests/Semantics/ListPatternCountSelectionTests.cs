using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class ListPatternCountSelectionTests
{
    [Theory]
    [InlineData(Accessibility.Public, Accessibility.Public, false, "Length")]
    [InlineData(Accessibility.Private, Accessibility.Public, false, "Count")]
    [InlineData(Accessibility.Public, Accessibility.Private, false, "Count")]
    [InlineData(Accessibility.Private, Accessibility.Public, true, "Length")]
    [InlineData(Accessibility.Public, Accessibility.Private, true, "Length")]
    public void LengthTakesPrecedenceWhenItsGetterIsAccessible(
        Accessibility lengthAccess, Accessibility getterAccess, bool insideDeclaringType, string expected)
    {
        var built = new HandBuiltModel();
        var receiver = HandBuiltModel.Class("Receiver");
        var length = new Property("Length", built.Type("Int32"), new MemberModifiers { Accessibility = lengthAccess })
        {
            DeclaringType = receiver,
            Getter = new PropertyAccessor { Accessibility = getterAccess },
        };
        var count = new Property("Count", built.Type("Int32"), default)
        {
            DeclaringType = receiver,
            Getter = new PropertyAccessor(),
        };
        receiver.PropertiesList.AddRange([length, count]);
        var owner = insideDeclaringType ? receiver : HandBuiltModel.Class("Other");
        var matchSite = new BodyScope(new TypeScope(null, owner));

        var selected = Indexability.Count(receiver, matchSite);

        Assert.Same(expected == "Length" ? length : count, selected?.Property);
    }
}