using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class IntrinsicCloneEmissionTests
{
    private static readonly MistAssembly Source = new("Probe", MistAssemblyKind.Self);
    private static readonly MemberModifiers Intrinsic = new() { Accessibility = Accessibility.Public, IsIntrinsic = true };
    private readonly HandBuiltModel built = new();

    [Fact]
    public void AnIntrinsicClone_HoldsTheBackingValueAndPrintsIt()
    {
        var emitted = EmitDeclaration("Age");

        Assert.Contains("readonly struct Age", emitted);
        Assert.Contains("public readonly int Value;", emitted);
        Assert.Contains("public Age(int value)", emitted);
        Assert.Contains("public override string ToString() => Value.ToString(global::System.Globalization.CultureInfo.InvariantCulture);", emitted);
    }

    [Fact]
    public void AnIntrinsicMember_ForwardsToTheBackingValueAndWrapsTheNewtype()
    {
        var age = EmitDeclaration("Age");
        var label = EmitDeclaration("Label");

        Assert.Contains("=> new global::Probe.Age((a.Value + b.Value));", age);
        Assert.Contains("=> (a.Value < b.Value);", age);
        Assert.Contains("=> new global::Probe.Age(Value);", age);
        Assert.Contains("=> new global::Probe.Label(Value.ToUpperInvariant());", label);
        Assert.Contains("Length => Value.Length;", label);
    }

    [Fact]
    public void ArithmeticOverANarrowIntegral_IsSpelledBackIntoTheSourceBeforeItIsWrapped()
    {
        var tiny = emit("Byte", "Tiny", OperatorKind.Plus);
        var compared = emit("Byte", "Tiny", OperatorKind.LessThan);
        var offset = emit("SByte", "Offset", OperatorKind.Minus);
        Assert.Contains("((byte)((a.Value + b.Value)))", tiny);
        Assert.Matches(@"new (?:Probe\.)?Tiny\(", tiny);
        Assert.Contains("=> (a.Value < b.Value);", compared);
        Assert.Contains("((sbyte)((-a.Value)))", offset);

        static string emit(string sourceName, string cloneName, OperatorKind kind)
        {
            var model = new HandBuiltModel();
            var source = model.Type(sourceName);
            source.Modifiers = new() { IsIntrinsic = true };
            var clone = new StructType(cloneName, "Probe", null, null, null) { CloneSource = source };
            var parameters = new List<Parameter> { new("a", clone) };
            if(kind != OperatorKind.Minus)
            {
                parameters.Add(new Parameter("b", clone));
            }

            var returns = kind == OperatorKind.LessThan ? model.Type("Boolean") : (IMistType)clone;
            var op = new Operator(kind, returns, parameters, new() { IsStatic = true, IsIntrinsic = true }) { DeclaringType = clone };
            var writer = new CSharpWriter();
            IntrinsicCloneEmitter.EmitOperator(op, writer, new DiagnosticBag());
            return writer.ToString();
        }
    }

    [Fact]
    public void AGenericClone_WrapsAResultAsItselfOverItsOwnParameters()
    {
        var emitted = EmitDeclaration("Id<>");

        Assert.Contains("readonly struct Id<T>", emitted);
        Assert.Contains("=> new global::Probe.Id<T>((a.Value + b.Value));", emitted);
        Assert.Contains("explicit operator global::Probe.Id<T>(int value)", emitted);
    }

    [Fact]
    public void AClassWrappersCopyOut_LeavesAnAbsentValueAbsent()
    {
        Assert.Contains("=> value is null ? null! : value.Value;", EmitDeclaration("Label"));
    }

    [Fact]
    public void TheCopyConversions_UnwrapAndWrap()
    {
        var emitted = EmitDeclaration("Age");

        Assert.Contains("implicit operator int(global::Probe.Age value)", emitted);
        Assert.Contains("=> value.Value;", emitted);
        Assert.Contains("explicit operator global::Probe.Age(int value)", emitted);
        Assert.Contains("=> new global::Probe.Age(value);", emitted);
    }

    [Fact]
    public void ShortCircuitingOperators_EmitAsBitwiseBesideTrueAndFalse()
    {
        var emitted = EmitDeclaration("Flag");

        Assert.Contains("operator &(global::Probe.Flag a, global::Probe.Flag b)", emitted);
        Assert.Contains("operator |(global::Probe.Flag a, global::Probe.Flag b)", emitted);
        Assert.Contains("public static bool operator true(global::Probe.Flag value) => value.Value;", emitted);
        Assert.DoesNotContain("operator &&", emitted);
    }

    private string EmitDeclaration(string name)
    {
        var integer = built.Type("Int32");
        var boolean = built.Type("Boolean");
        var source = name switch
        {
            "Label" => built.Type("String"),
            "Flag" => boolean,
            _ => integer,
        };
        source.Modifiers = Intrinsic;
        ConcreteType clone = name == "Label" ? HandBuiltModel.Class(name) : HandBuiltModel.Struct(name);
        clone.Assembly = Source;
        clone.Modifiers = new MemberModifiers { IsReadonly = true };
        clone.CloneSource = source;
        clone.CloneSourceType = source;

        if(name == "Id<>")
        {
            clone.TypeParametersList.Add(new TypeParameter("T", 0, clone.Scope, clone));
        }

        IMistType self = clone.TypeParametersList.Count == 0 ? clone : new ConstructedType(clone, [.. clone.TypeParametersList]);
        clone.FieldsList.Add(new Field("Value", source, OwnershipKind.Unrestricted, new MemberModifiers
        {
            Accessibility = Accessibility.Public,
            IsReadonly = true,
        })
        {
            DeclaringType = clone,
        });
        AddCopy(clone, self, source, isImplicit: true);
        AddCopy(clone, source, self, isImplicit: false);

        switch(name)
        {
            case "Label":
                clone.MethodsList.Add(new Method("ToUpperInvariant", self, [], Intrinsic) { DeclaringType = clone });
                clone.PropertiesList.Add(new Property("Length", integer, Intrinsic) { DeclaringType = clone, Getter = new PropertyAccessor() });
                break;
            case "Flag":
                AddOperator(clone, OperatorKind.LogicalAnd, self, self);
                AddOperator(clone, OperatorKind.LogicalOr, self, self);
                break;
            default:
                AddOperator(clone, OperatorKind.Plus, self, self);
                AddOperator(clone, OperatorKind.LessThan, self, boolean);
                var declaration = HandBuiltModel.Node();
                source.MethodsList.Add(new Method("Clone", source, [], Intrinsic) { DeclaringType = source, DeclarationNode = declaration });
                clone.MethodsList.Add(new Method("Clone", self, [], Intrinsic) { DeclaringType = clone, DeclarationNode = declaration });
                break;
        }

        var model = built.Model;
        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();
        TypeEmitter.EmitTypeBody(clone, ConstraintClosureMap.Build(model, diagnostics), model.VariadicUses, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
    }

    private static void AddCopy(ConcreteType clone, IMistType from, IMistType to, bool isImplicit)
    {
        clone.CastOperatorsList.Add(new CastOperator(to, new Parameter("value", from), isImplicit,
            new MemberModifiers { Accessibility = Accessibility.Public, IsStatic = true })
        {
            DeclaringType = clone,
            CopiesClone = true,
        });
    }

    private static void AddOperator(ConcreteType clone, OperatorKind kind, IMistType argument, IMistType result)
    {
        clone.OperatorsList.Add(new Operator(kind, result, [new Parameter("a", argument), new Parameter("b", argument)],
            Intrinsic with { IsStatic = true })
        {
            DeclaringType = clone,
        });
    }
}