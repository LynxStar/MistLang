using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

// An explicit implementation forwards to an answer whose constraints or hidden channels -- witnesses, context
// keys -- C# would not match, passing on only what the answer requires.
[Trait("Tier", "2")]
public sealed class ConstraintSlotBridgeEmissionTests
{
    private static readonly MemberModifiers Public = new() { Accessibility = Accessibility.Public };
    private static readonly MistAssembly Source = new("Probe", MistAssemblyKind.Self);

    private readonly HandBuiltModel built = new();
    private readonly AbstractType shown = new("IShow", "Probe", new Scope(null), null, null) { Assembly = Source };

    [Theory]
    [InlineData("IShow", "", "string Probe.IPicker.Pick<T>(T value) => this.Pick<T>(value);")]
    [InlineData("IShow, class", "class", "string Probe.IPicker.Pick<T>(T value) => this.Pick<T>(value);")]
    [InlineData("IShow", "IShow", "")]
    [InlineData("", "", "")]
    [InlineData("new(Int32)", "", "string Probe.IPicker.Pick<T>(System.Func<int, T> __construct_T_0, T value) => this.Pick<T>(value);")]
    [InlineData("new(Int32)", "new(Int32)", "")]
    [InlineData("default", "", "string Probe.IPicker.Pick<T>(System.Func<T> __default_T, T value) => this.Pick<T>(value);")]
    [InlineData("default", "default", "")]
    [InlineData("struct", "new()", "string Probe.IPicker.Pick<T>(T value) => this.Pick<T>(() => new T(), value);")]
    public void AnAnswerRequiringLessThanItsSlot_IsReachedThroughAnExplicitImplementation(string promised, string required, string expected)
    {
        var (_, picker) = Declare(promised, required);

        Assert.Equal(expected, Bridge(picker));
    }

    [Theory]
    [InlineData("IShow", "", "string Probe.IPicker.Pick<T>(System.Type __context_0, T value) => this.Pick<T>(__context_0, value);")]
    [InlineData("", "", "")]
    public void AnAnswerDeclaringItsSlotsOpenClause_IsHandedTheKeyTheSlotWasGiven(string promised, string required, string expected)
    {
        var (slot, picker) = Declare(promised, required);
        var answer = picker.MethodsList.Single();
        slot.ContextBindingsList.Add(new ContextBinding(slot.TypeParametersList[0], "value"));
        answer.ContextBindingsList.Add(new ContextBinding(answer.TypeParametersList[0], "value"));

        Assert.Equal(expected, Bridge(picker));
    }

    [Fact]
    public void AnAnswerClosingItsSlotsOpenClause_IsBridgedWithoutTheKey()
    {
        var contract = new AbstractType("IBox<>", "Probe", new Scope(null), null, null) { Assembly = Source };
        var parameter = new TypeParameter("T", 0, new Scope(contract.Scope), contract);
        contract.TypeParametersList.Add(parameter);
        var slot = new Method("Read", parameter, [], Public) { DeclaringType = contract };
        slot.ContextBindingsList.Add(new ContextBinding(parameter, "value"));
        contract.MethodsList.Add(slot);
        var optional = new UnionType([built.Type("String"), built.Type("Void")]);
        var box = HandBuiltModel.Class("OptBox");
        box.BaseAbstractTypes.Add(new ConstructedType(contract, [optional]));
        var answer = new Method("Read", optional, [], Public) { DeclaringType = box };
        answer.ContextBindingsList.Add(new ContextBinding(optional, "value"));
        box.MethodsList.Add(answer);

        Assert.Equal("string? Probe.IBox<string?>.Read(System.Type __context_0) => this.Read();", Bridge(box));
    }

    [Theory]
    [InlineData("", "IShow", "", "")]
    [InlineData("IShow", "class", "", "string Probe.IPicker.Pick<T>(T value) => this.Pick\u02b91<T>(value);")]
    public void AnOverloadRequiringMoreThanTheSlot_IsPassedOverForTheOneThatAnswersIt(string promised, string strict, string open, string expected)
    {
        var (_, picker) = Declare(promised, strict);
        _ = Generic(picker, "V", open);
        for(var i = 0; i < picker.MethodsList.Count; i++)
        {
            picker.MethodsList[i].ConstraintOverloadName = $"Pick\u02b9{i}";
        }

        Assert.Equal(expected, Bridge(picker));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASlotAnsweredByItsOwnExplicitMember_IsNotBridgedToALooserPublicOne(bool mapped)
    {
        var (slot, picker) = Declare("IShow", "");
        var contract = slot.DeclaringType!;
        if(mapped)
        {
            var source = picker.MethodsList.Single();
            picker.ConformancesList.Add(new ConformanceDeclaration(picker, contract, "Probe", [new MethodMapping(source, slot, contract)], [], HandBuiltModel.Node()));
        }
        else
        {
            _ = Generic(picker, "V", "IShow", contract);
        }

        Assert.Equal("", Bridge(picker));
    }

    [Theory]
    [InlineData(false, false, "")]
    [InlineData(false, true, "")]
    [InlineData(true, false, "")]
    [InlineData(true, true, "string Probe.IPicker.Pick<T>(T value) => this.Pick<T>(value);")]
    public void ASlotAMappingAnswers_IsBridgedOnlyOnAStructThatListsTheAbstractAgain(bool isStruct, bool listed, string expected)
    {
        var contract = new AbstractType("IPicker", "Probe", new Scope(null), null, null) { Assembly = Source };
        var slot = Generic(contract, "T", "class");
        ConcreteType mapping = isStruct ? HandBuiltModel.Struct("Picker") : HandBuiltModel.Class("Picker");
        _ = Generic(mapping, "U", "");
        var other = DeclarationFragments.Method(mapping, "Other", built.Type("String"));
        mapping.ConformancesList.Add(new ConformanceDeclaration(mapping, contract, "Probe", [new MethodMapping(other, slot, contract)], [], HandBuiltModel.Node()));
        ConcreteType deriving = isStruct ? HandBuiltModel.Struct("Deriving") : HandBuiltModel.Class("Deriving");
        deriving.BaseType = mapping;
        deriving.BaseAbstractTypes.Add(contract);

        Assert.Equal(expected, Bridge(listed ? deriving : mapping));
    }

    [Fact]
    public void AnInterfaceSlotDeclaresItsMethodTypeParametersConstraints()
    {
        var (slot, _) = Declare("IShow, class", "");
        var writer = new CSharpWriter();

        TypeEmitter.EmitInterfaceMethod(slot, writer, new DiagnosticBag());

        Assert.Equal(["string Pick<T>(T value)", "where T : class, Probe.IShow;"], writer.ToString().Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0));
    }

    private (Method Slot, ClassType Picker) Declare(string promised, string required)
    {
        var contract = new AbstractType("IPicker", "Probe", new Scope(null), null, null) { Assembly = Source };
        var slot = Generic(contract, "T", promised);
        var picker = HandBuiltModel.Class("Picker");
        picker.BaseAbstractTypes.Add(contract);
        _ = Generic(picker, "U", required);
        return (slot, picker);
    }

    private Method Generic(MemberType owner, string name, string constraints, MemberType? qualifier = null)
    {
        var parameter = new TypeParameter(name, 0, new Scope(owner.Scope), declaringType: null);
        var method = new Method("Pick", built.Type("String"), [new Parameter("value", parameter)], Public)
        {
            DeclaringType = owner,
            DeclarationNode = HandBuiltModel.Node(),
            ImplementedClosing = qualifier,
        };
        method.TypeParametersList.Add(parameter);
        owner.MethodsList.Add(method);

        foreach(var constraint in constraints.Split(", ", StringSplitOptions.RemoveEmptyEntries))
        {
            parameter.ConstraintsList.Add(constraint switch
            {
                "class" => new KeywordConstraint(TypeParameterConstraintKind.Class),
                "struct" => new KeywordConstraint(TypeParameterConstraintKind.Struct),
                "default" => new KeywordConstraint(TypeParameterConstraintKind.Default),
                "new()" => new ConstructorConstraint([]),
                "new(Int32)" => new ConstructorConstraint([built.Type("Int32")]),
                _ => new TypeConstraint(shown),
            });
        }

        return method;
    }

    private string Bridge(ConcreteType picker)
    {
        var writer = new CSharpWriter();
        var any = false;

        using(AsyncPromotion.Enter(built.Model))
        {
            ConstraintSlotBridgeEmitter.Emit(picker, writer, new DiagnosticBag(), ref any);
        }

        return writer.ToString().Trim();
    }
}