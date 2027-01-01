using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class AbsorbedAbstractsTests
{
    private readonly HandBuiltModel model = new();

    [Fact]
    public void AClosingListedAgain_IsAnsweredByTheNearestStructThatFillsIt()
    {
        var hold = Contract("IHold");
        var root = Struct("Root", null, hold);
        var qualified = Held(root, hold);
        var middle = Struct("Middle", root);
        _ = Held(middle);

        Assert.Same(qualified, answer(middle));
        Assert.Null(answer(Struct("Leaf", middle, hold)));
        Assert.Same(qualified, answer(Struct("Other", root, hold)));

        Method? answer(StructType type)
        {
            return QualifiedAnswers.Method(CloneDerivation.Empty, type, hold, hold.MethodsList[0], TypeSubstitution.Empty, interner: null);
        }
    }

    private AbstractType Contract(string name, bool answered = false)
    {
        var contract = Abstract(name);
        contract.MethodsList.Add(new Method("Held", model.Type("Int32"), [], DeclarationFragments.Public)
        {
            DeclaringType = contract,
            Body = answered ? HandBuiltModel.Block(new ReturnStatement(HandBuiltModel.Literal(model.Type("Int32"), 6L), model.Type("Int32"))) : null,
        });
        contract.PropertiesList.Add(new Property("Size", model.Type("Int32"), DeclarationFragments.Public)
        {
            DeclaringType = contract,
            Getter = new PropertyAccessor { IsAuto = true, Accessibility = Accessibility.Public },
        });
        return contract;
    }

    private Method Held(StructType owner, IMistType? closing = null, string name = "Held")
    {
        var method = new Method(name, model.Type("Int32"), [], Declared(closing))
        {
            DeclaringType = owner,
            ImplementedClosing = closing,
            Body = HandBuiltModel.Block(new ReturnStatement(HandBuiltModel.Literal(model.Type("Int32"), 4L), model.Type("Int32"))),
        };
        owner.MethodsList.Add(method);
        return method;
    }

    private static MemberModifiers Declared(IMistType? closing)
    {
        return closing is null ? DeclarationFragments.Public : new MemberModifiers { Accessibility = Accessibility.Private };
    }

    private static AbstractType Abstract(string name)
    {
        return new AbstractType(name, "Probe", new Scope(null), null, null) { Modifiers = DeclarationFragments.Public };
    }

    private static StructType Struct(string name, MistType? baseType = null, params MistType[] abstracts)
    {
        var type = HandBuiltModel.Struct(name);
        type.BaseType = baseType;
        type.BaseAbstractTypes.AddRange(abstracts);
        return type;
    }
}