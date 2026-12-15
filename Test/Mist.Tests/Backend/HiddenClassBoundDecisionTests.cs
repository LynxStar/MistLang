using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class HiddenClassBoundDecisionTests
{
    [Fact]
    public void ClassBoundReturnsTheClosedDeclaringTypeOfTheSelectedBaseOverload()
    {
        var model = new HandBuiltModel();
        var integer = model.Type("Int32");
        var longInteger = model.Type("Int64");
        var ancestor = HandBuiltModel.Class("Base<>");
        ancestor.TypeParametersList.Add(new TypeParameter("T", 0, ancestor.Scope, ancestor));
        var derived = HandBuiltModel.Class("Derived<>");
        var derivedParameter = new TypeParameter("T", 0, derived.Scope, derived);
        derived.TypeParametersList.Add(derivedParameter);
        derived.BaseType = new ConstructedType(ancestor, [derivedParameter]);
        var receiver = new TypeParameter("TReceiver", 0, derived.Scope, derived);
        receiver.ConstraintsList.Add(new TypeConstraint(new ConstructedType(derived, [integer])));
        var modifiers = new MemberModifiers { Accessibility = Accessibility.Public };
        var selected = new Method("Read", integer, [new Parameter("value", integer)], modifiers) { DeclaringType = ancestor };
        ancestor.MethodsList.Add(selected);
        derived.MethodsList.Add(new Method("Read", integer, [new Parameter("value", longInteger)], modifiers) { DeclaringType = derived });

        var cast = Assert.IsType<ConstructedType>(HiddenBaseCall.ReceiverType(receiver, selected));

        Assert.Same(ancestor, cast.Definition);
        Assert.Same(integer, Assert.Single(cast.TypeArguments));
    }
}