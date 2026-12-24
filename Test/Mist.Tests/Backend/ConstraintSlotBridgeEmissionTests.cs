using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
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
            _ = Generic(picker, "V", "IShow", Accessibility.Private, closing: (AbstractType)contract);
        }

        Assert.Equal("", Bridge(picker));
    }

    [Theory]
    [InlineData("class", "string Probe.IPicker.Pick<T>(T value) => ((Picker)this).Pick<T>(value);")]
    [InlineData("IShow", "")]
    public void AnInheritedAnswerBehindAnOverloadApartInItsConstraint_IsReachedThroughTheClassThatDeclaresIt(string nearer, string expected)
    {
        var (slot, picker) = Declare("IShow", "IShow");
        var derived = HandBuiltModel.Class("Derived", picker);
        derived.BaseAbstractTypes.Add((AbstractType)slot.DeclaringType!);
        _ = Generic(derived, "V", nearer);

        Assert.Equal(expected, Bridge(derived));
    }

    [Theory]
    [InlineData("class", true)]
    [InlineData("IShow", false)]
    public void AnInheritedMappingBehindAnOverloadApartInItsConstraint_KeepsTheSlotOfAClassThatListsTheAbstractAgain(string nearer, bool bridged)
    {
        var (slot, picker) = Declare("IShow", "IShow");
        var contract = (AbstractType)slot.DeclaringType!;
        picker.BaseAbstractTypes.Clear();
        var other = Generic(picker, "W", "IShow", name: "Other");
        picker.ConformancesList.Add(new ConformanceDeclaration(picker, contract, "Probe", [new MethodMapping(other, slot, contract)], [], HandBuiltModel.Node()));
        var derived = HandBuiltModel.Class("Derived", picker);
        derived.BaseAbstractTypes.Add(contract);
        _ = Generic(derived, "V", nearer);
        var relays = new CSharpWriter();
        var any = false;
        InheritedDefaultBridges.EmitRelays(picker, relays, new DiagnosticBag(), ref any);
        var relay = relays.ToString().Split('<')[0].Split(' ')[^1];

        Assert.True(InheritedDefaultBridges.IsRelay(relay));
        Assert.Equal(bridged ? $"string Probe.IPicker.Pick<T>(T value) => this.{relay}<T>(value);" : "", Bridge(derived));
    }

    [Theory]
    [InlineData("class", true)]
    [InlineData("IShow", false)]
    public void AnInheritedQualifiedMemberBehindAnOverloadApartInItsConstraint_KeepsTheSlotOfAClassThatListsTheAbstractAgain(string nearer, bool bridged)
    {
        var (slot, picker) = Declare("IShow", "IShow");
        var contract = (AbstractType)slot.DeclaringType!;
        var qualified = Generic(picker, "W", "", Accessibility.Private, closing: contract);
        var derived = HandBuiltModel.Class("Derived", picker);
        derived.BaseAbstractTypes.Add(contract);
        _ = Generic(derived, "V", nearer);

        Assert.Equal(bridged ? $"string Probe.IPicker.Pick<T>(T value) => this.{QualifiedCall.HiddenName(qualified)}<T>(value);" : "", Bridge(derived));
    }

    [Theory]
    [InlineData("class", Accessibility.Public, "((Probe.IPicker)this).Pick<Probe.IShow>", "((Probe.IPicker)this).Pick<Probe.IShow>")]
    [InlineData("class", Accessibility.Private, "((Probe.IPicker)this).Pick<Probe.IShow>", "((Probe.IPicker)this).Pick<Probe.IShow>")]
    [InlineData("", Accessibility.Public, "Pick<Probe.IShow>", "this.Pick<Probe.IShow>")]
    [InlineData("IShow", Accessibility.Public, "Pick<Probe.IShow>", "this.Pick<Probe.IShow>")]
    public void ACallInAClassesCopyOfADefault_GoesThroughTheClosingWhereAnOverloadHidesTheInheritedAnswer(
        string nearer, Accessibility access, string bare, string onThis)
    {
        var (slot, picker) = Declare("IShow", "IShow");
        var contract = (AbstractType)slot.DeclaringType!;
        var derived = HandBuiltModel.Class("Derived", picker);
        derived.BaseAbstractTypes.Add(contract);
        _ = Generic(derived, "V", nearer, access);
        var self = new ThisExpression(HandBuiltModel.Node(), contract);

        Assert.Contains($"return {bare}(value);",
            Copy(derived, slot, new MethodReferenceExpression(HandBuiltModel.Node(), slot, [shown])), StringComparison.Ordinal);
        Assert.Contains($"return {onThis}(value);",
            Copy(derived, slot, new MemberAccessExpression(HandBuiltModel.Node(), self, slot.Name, slot.ReturnType, [shown])), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("new(Int32)", "", "")]
    [InlineData("new(Int32)", "new(Int32)", "(__arg0_0) => new Point(__arg0_0), ")]
    [InlineData("default", "", "")]
    [InlineData("default", "default", "() => Point.__CreateDefault(), ")]
    [InlineData("struct", "new()", "() => new Point(), ")]
    public void ACallInACopyOfADefault_PassesTheWitnessesOfTheMemberThatAnswersIt(string promised, string required, string witness)
    {
        var (slot, picker) = Declare(promised, required);
        var structure = HandBuiltModel.Struct("Chooser");
        structure.BaseAbstractTypes.Add((AbstractType)slot.DeclaringType!);
        _ = Generic(structure, "U", required);
        var point = HandBuiltModel.Struct("Point");
        var self = new ThisExpression(HandBuiltModel.Node(), slot.DeclaringType!);

        foreach(var type in new ConcreteType[] { picker, structure })
        {
            Assert.Contains($"return Pick<Point>({witness}value);",
                Copy(type, slot, new MethodReferenceExpression(HandBuiltModel.Node(), slot, [point]), point), StringComparison.Ordinal);
            Assert.Contains($"return this.Pick<Point>({witness}value);",
                Copy(type, slot, new MemberAccessExpression(HandBuiltModel.Node(), self, slot.Name, slot.ReturnType, [point]), point), StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(false, false, false, "")]
    [InlineData(false, true, false, "")]
    [InlineData(true, false, false, "")]
    [InlineData(true, true, false, "")]
    [InlineData(true, true, true, "string Probe.IPicker.Pick<T>(T value) => this.Pick<T>(value);")]
    public void ASlotAMappingAnswers_IsBridgedOnlyOnAStructThatListsTheAbstractAgainAndFillsIt(bool isStruct, bool listed, bool fills, string expected)
    {
        var contract = new AbstractType("IPicker", "Probe", new Scope(null), null, null) { Assembly = Source };
        var slot = Generic(contract, "T", "class");
        ConcreteType mapping = isStruct ? HandBuiltModel.Struct("Picker") : HandBuiltModel.Class("Picker");
        ConcreteType deriving = isStruct ? HandBuiltModel.Struct("Deriving") : HandBuiltModel.Class("Deriving");
        _ = Generic(fills ? deriving : mapping, "U", "");
        var other = DeclarationFragments.Method(mapping, "Other", built.Type("String"));
        mapping.ConformancesList.Add(new ConformanceDeclaration(mapping, contract, "Probe", [new MethodMapping(other, slot, contract)], [], HandBuiltModel.Node()));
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

    private Method Generic(MemberType owner, string typeParameter, string constraints, Accessibility access = Accessibility.Public, string name = "Pick",
        AbstractType? closing = null)
    {
        var parameter = new TypeParameter(typeParameter, 0, new Scope(owner.Scope), declaringType: null);
        var method = new Method(name, built.Type("String"), [new Parameter("value", parameter)], Public with { Accessibility = access })
        {
            DeclaringType = owner,
            DeclarationNode = HandBuiltModel.Node(),
            ImplementedClosing = closing,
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

    private string Copy(ConcreteType derived, Method slot, Expression callee, IMistType? argument = null)
    {
        var value = new Parameter("value", argument ?? shown);
        var call = new InvocationExpression(HandBuiltModel.Node(), callee,
            [new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable(value.Name, value.Type))], slot.ReturnType, slot, [value.Type]);
        var caller = new Method("Call", slot.ReturnType, [value], Public)
        {
            DeclaringType = slot.DeclaringType,
            Body = DeclarationFragments.Returning(call),
        };
        var writer = new CSharpWriter();

        using(AsyncPromotion.Enter(built.Model))
        using(QualifiedCall.Restating(derived, caller, []))
        {
            TypeEmitter.EmitRestatedDefault(caller, writer, new DiagnosticBag(), owner: derived);
        }

        return writer.ToString();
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