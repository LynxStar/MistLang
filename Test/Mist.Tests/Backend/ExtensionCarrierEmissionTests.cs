using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

public sealed class ExtensionCarrierEmissionTests
{
    private static readonly MistAssembly Source = new("Probe", MistAssemblyKind.Self);

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false, "Probe.Dog")]
    [InlineData(true, "Probe.Animal")]
    public void AGenericCarrierCallWritesTheBlockArgumentBeforeTheMethodArgument(bool widened, string argument)
    {
        var integer = new HandBuiltModel().Type("Int32");
        var animal = HandBuiltModel.Class("Animal");
        animal.Assembly = Source;
        var dog = HandBuiltModel.Class("Dog", animal);
        dog.Assembly = Source;
        var box = HandBuiltModel.Class("Box<>");
        var block = Block(box, "BoxExtensions");
        var blockParameter = new TypeParameter("T", 0, block.Scope, null);
        var methodParameter = new TypeParameter("U", 0, block.Scope, null);
        block.TypeParametersList.Add(blockParameter);
        block.ResolvedReceiverType = new ConstructedType(box, [blockParameter]);
        var method = new Method("Put", integer, [new Parameter("item", methodParameter)], default)
        {
            DeclaringBlock = block,
            ClosedBlock = block,
            BlockClosing = TypeSubstitution.ForParameters([blockParameter], [animal]),
        };
        method.TypeParametersList.Add(methodParameter);
        var receiver = new LocalReferenceExpression(HandBuiltModel.Node(),
            new LocalVariable("box", new ConstructedType(box, [animal])));
        var closedArgument = widened ? animal : dog;
        var member = new MemberAccessExpression(HandBuiltModel.Node(), receiver, method.Name, integer, [closedArgument]);
        var item = new NewExpression(HandBuiltModel.Node(), dog, [], null, [], []);
        var call = new InvocationExpression(HandBuiltModel.Node(), member, [item], integer, method, [closedArgument]);
        var diagnostics = new DiagnosticBag();

        Assert.Equal($"Probe.BoxExtensions.Put<Probe.Animal, {argument}>(box, new Probe.Dog())",
            BodyEmitter.Render(call, diagnostics));
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("block", "Put<T, U>(this Probe.Box<T> self, U item)", "where U : T")]
    [InlineData("type", "Count<U>(this Probe.Holder self, U item)", "where U : Probe.IShape")]
    [InlineData("value", "Plus<TN>(this Probe.Holder self, int item)", "where TN : IConstIntegral")]
    [InlineData("default", "Blank<U>(this Probe.Holder self, System.Func<U> __default_U)", "{")]
    public void AMethodConstraintIsWrittenOnItsCarrier(string kind, string signature, string clause)
    {
        var integer = new HandBuiltModel().Type("Int32");
        var receiver = HandBuiltModel.Class(kind == "block" ? "Box<>" : "Holder");
        receiver.Assembly = Source;
        var block = Block(receiver, "Extensions");
        var parameter = new TypeParameter(kind == "value" ? "N" : "U", 0, block.Scope, null);
        var argument = new Parameter("item", parameter);
        var name = "Count";
        IMistType result = integer;
        List<Parameter> parameters = [argument];

        switch(kind)
        {
            case "block":
                var outer = new TypeParameter("T", 0, block.Scope, null);
                block.TypeParametersList.Add(outer);
                block.ResolvedReceiverType = new ConstructedType(receiver, [outer]);
                parameter.ConstraintsList.Add(new TypeConstraint(outer));
                name = "Put";
                break;
            case "type":
                var shape = HandBuiltModel.Class("IShape");
                shape.Assembly = Source;
                parameter.ConstraintsList.Add(new TypeConstraint(shape));
                break;
            case "value":
                parameter.Domain = integer;
                parameter.IsDependent = true;
                parameters = [new Parameter("item", integer)];
                name = "Plus";
                break;
            case "default":
                parameter.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Default));
                result = parameter;
                parameters = [];
                name = "Blank";
                break;
        }

        var method = new Method(name, result, parameters, new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringBlock = block,
            Body = HandBuiltModel.Block(),
        };
        method.TypeParametersList.Add(parameter);
        block.MethodsList.Add(method);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        var anyEmitted = false;

        ExtensionBlockEmitter.Emit(block, writer, diagnostics, ref anyEmitted);

        var lines = writer.ToString().Split('\n').Select(line => line.Trim()).ToList();
        var at = lines.IndexOf($"public static {TypeNameEmitter.Emit(result)} {signature}");
        Assert.True(at >= 0, writer.ToString());
        Assert.Equal(clause, lines[at + 1]);
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true, "Count(dynamic self)")]
    [InlineData(false, "Count(this Probe.Box<int> self)")]
    public void ACarrierTakesAViewWithoutTheThisCSharpRefusesOnIt(bool isView, string signature)
    {
        var integer = new HandBuiltModel().Type("Int32");
        var box = HandBuiltModel.Class("Box<>");
        box.Assembly = Source;
        var block = Block(box, "Extensions");
        block.ResolvedReceiverType = new ConstructedType(box, [isView ? UnknownType.Instance : integer]);
        block.MethodsList.Add(new Method("Count", integer, [], new MemberModifiers { Accessibility = Accessibility.Public }) { DeclaringBlock = block, Body = HandBuiltModel.Block() });
        var writer = new CSharpWriter();
        var anyEmitted = false;

        ExtensionBlockEmitter.Emit(block, writer, new DiagnosticBag(), ref anyEmitted);

        Assert.Contains($"public static int {signature}", writer.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ACarrierMethodReadsItsClausesAtEntryIncludingAnUnreadClause(bool isStatic, bool hasContext)
    {
        var receiver = new ClassType("Box<>", "Probe", null, null, null);
        var block = new ExtensionBlock("self", "Probe", new Scope(null), null)
        {
            CarrierName = "BoxExtensions",
        };
        var blockParameter = new TypeParameter("T", 0, block.Scope, null);
        block.TypeParametersList.Add(blockParameter);
        receiver.TypeParametersList.Add(new TypeParameter("T", 0, receiver.Scope, receiver));
        block.ResolvedReceiverType = new ConstructedType(receiver, [blockParameter]);
        var methodParameter = new TypeParameter("U", 0, new Scope(block.Scope), null);
        var body = new Block(null!);
        var method = new Method("Read", hasContext ? methodParameter : new ClassType("Void", "Standard", null, null, null), [], new MemberModifiers { IsStatic = isStatic })
        {
            Body = body,
            DeclaringBlock = block,
        };
        method.TypeParametersList.Add(methodParameter);

        if(hasContext)
        {
            method.ContextBindingsList.Add(new ContextBinding(methodParameter, "value"));
            method.ContextBindingsList.Add(new ContextBinding(blockParameter, "ignored"));
            body.Statements = [new ReturnStatement(
                new LocalReferenceExpression(null!, new LocalVariable("value", methodParameter)), methodParameter)];
        }

        block.MethodsList.Add(method);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        var anyEmitted = false;
        ContextLowering.Reset();

        ExtensionBlockEmitter.Emit(block, writer, diagnostics, ref anyEmitted);

        var text = writer.ToString();
        var keys = hasContext ? "System.Type __context_0, System.Type __context_1" : "";
        Assert.Contains(isStatic ? $"Read<T, U>({keys})" : $"Read<T, U>(this Probe.Box<T> self{(hasContext ? ", " + keys : "")})", text);
        Assert.Equal(hasContext, ContextLowering.Used());

        if(hasContext)
        {
            Assert.Contains("var value = (U)MistContext.Peek(__context_0);", text);
            Assert.Contains("var ignored = (T)MistContext.Peek(__context_1);", text);
            Assert.True(text.IndexOf("MistContext.Peek(__context_0)", StringComparison.Ordinal)
                < text.IndexOf("return value;", StringComparison.Ordinal));
        }
        else
        {
            Assert.DoesNotContain("MistContext.Peek", text);
        }

        Assert.Empty(diagnostics.ToImmutableArray());
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AContextCarrierKeepsItsReceiverAndParameterNamesAndDropsTheOwnedParameter()
    {
        var handle = new ClassType("Handle", "Probe", null, null, null)
        {
            Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear },
        };
        var unit = new ClassType("Void", "Standard", null, null, null);
        handle.MethodsList.Add(new Method("Drop", unit, [], default));
        var receiver = new ClassType("Holder", "Probe", null, null, null);
        var block = new ExtensionBlock("self", "Probe", new Scope(null), null)
        {
            CarrierName = "HolderExtensions",
            ResolvedReceiverType = receiver,
        };
        var body = new Block(null!)
        {
            Statements = [new Block(null!)
            {
                Statements = [
                    new LocalDeclarationStatement(new LocalVariable("self", receiver), null),
                    new LocalDeclarationStatement(new LocalVariable("held", handle), null),
                    new LocalDeclarationStatement(new LocalVariable("ambient", receiver), null),
                ],
            }],
        };
        var method = new Method("Borrow", unit, [new Parameter("held", handle)], default) { Body = body };
        method.ContextBindingsList.Add(new ContextBinding(receiver, "ambient"));
        block.MethodsList.Add(method);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        var anyEmitted = false;

        ExtensionBlockEmitter.Emit(block, writer, diagnostics, ref anyEmitted);

        var text = writer.ToString();
        Assert.Contains("Borrow(this Holder self, Handle held)", text);
        Assert.Contains("Holder self_1;", text);
        Assert.Contains("Handle held_1;", text);
        Assert.Contains("Holder ambient_1;", text);
        Assert.Contains("finally", text);
        Assert.Contains("held.Drop();", text);
        Assert.DoesNotContain("self.Drop();", text);
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("class", "Probe.Hidden")]
    [InlineData("struct", "Probe.Hidden")]
    [InlineData("generic", "Probe.Hidden<T>")]
    [InlineData("argument", "Probe.List<Probe.Hidden>")]
    [InlineData("alias", "Probe.Hidden")]
    [InlineData("enclosed", "Probe.Hidden.Inner")]
    public void AMemberOnAReceiverThatIsNotPublicIsWrittenInternalUnlessStatic(string kind, string spelled)
    {
        var hidden = Hidden(kind);
        var block = Block(hidden, "HiddenExtensions");

        switch(kind)
        {
            case "generic":
                var parameter = new TypeParameter("T", 0, block.Scope, null);
                block.TypeParametersList.Add(parameter);
                block.ResolvedReceiverType = new ConstructedType(hidden, [parameter]);
                break;
            case "argument":
                block.ResolvedReceiverType = new ConstructedType(Shown("List<>"), [hidden]);
                break;
            case "alias":
                block.ResolvedReceiverType = Alias(hidden, Accessibility.Public);
                break;
            case "enclosed":
                block.ResolvedReceiverType = new ClassType("Inner", "Probe", new Scope(null), hidden, null) { Assembly = Source };
                break;
        }

        var integer = new HandBuiltModel().Type("Int32");
        AddMembers(block, integer, [], Accessibility.Public, isStatic: false);
        AddMembers(block, integer, [], Accessibility.Public, isStatic: true);
        var generic = kind == "generic" ? "<T>" : "";

        Assert.Equal(
            ["public static class HiddenExtensions",
                $"internal static int Call{generic}(this {spelled} self)", $"public static int SharedCall{generic}()",
                $"internal static int get_Read{generic}(this {spelled} self)", $"public static int get_SharedRead{generic}()"],
            Declarations(block));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("return", "Probe.Hidden Call(this string self)")]
    [InlineData("parameter", "int Call(this string self, Probe.Hidden item)")]
    [InlineData("function", "int Call(this string self, System.Func<Probe.Hidden, int> item)")]
    [InlineData("constraint", "int Call<U>(this string self)")]
    [InlineData("property", "Probe.Hidden get_Read(this string self)")]
    public void AMemberNamingATypeThatIsNotPublicIsWrittenInternal(string position, string signature)
    {
        var built = new HandBuiltModel();
        var integer = built.Type("Int32");
        var hidden = Hidden("class");
        var block = Block(built.Type("String"), "StringExtensions");
        IMistType item = position == "function" ? built.Interner.GetOrCreateFunctionType([hidden], integer) : hidden;

        AddMembers(block, position is "return" or "property" ? hidden : integer,
            position is "parameter" or "function" ? [new Parameter("item", item)] : [], Accessibility.Internal, isStatic: false);

        if(position == "constraint")
        {
            var parameter = new TypeParameter("U", 0, block.Scope, null);
            parameter.ConstraintsList.Add(new TypeConstraint(hidden));
            block.MethodsList[0].TypeParametersList.Add(parameter);
        }

        Assert.Contains($"internal static {signature}", Declarations(block));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(Accessibility.Internal, false)]
    [InlineData(Accessibility.Private, false)]
    [InlineData(Accessibility.Internal, true)]
    public void AMemberThatIsNotPublicStaysReachableWhereItsEmittedTypesArePublic(Accessibility access, bool aliased)
    {
        var text = new HandBuiltModel().Type("String");
        IMistType named = aliased ? Alias(text, Accessibility.Internal) : text;
        var block = Block(named, "StringExtensions");
        AddMembers(block, named, [new Parameter("item", named)], access, isStatic: false);

        Assert.Equal(
            ["public static class StringExtensions", "public static string Call(this string self, string item)", "public static string get_Read(this string self)"],
            Declarations(block));
    }

    private static MemberType Hidden(string kind)
    {
        var name = kind == "generic" ? "Hidden<>" : "Hidden";
        MemberType hidden = kind == "struct" ? HandBuiltModel.Struct(name) : HandBuiltModel.Class(name);
        hidden.Assembly = Source;
        hidden.Modifiers = new MemberModifiers { Accessibility = Accessibility.Internal };
        return hidden;
    }

    private static ClassType Shown(string name)
    {
        var shown = HandBuiltModel.Class(name);
        shown.Assembly = Source;
        return shown;
    }

    private static TypeAlias Alias(IMistType aliased, Accessibility access)
    {
        return new TypeAlias("Named", "Probe", new Scope(null), null, new TypeAliasDeclarationNode())
        {
            AliasedType = aliased,
            Modifiers = new MemberModifiers { Accessibility = access },
        };
    }

    private static void AddMembers(ExtensionBlock block, IMistType type, List<Parameter> parameters, Accessibility access, bool isStatic)
    {
        var modifiers = new MemberModifiers { Accessibility = access, IsStatic = isStatic };
        var prefix = isStatic ? "Shared" : "";
        block.MethodsList.Add(new Method($"{prefix}Call", type, parameters, modifiers) { DeclaringBlock = block, Body = HandBuiltModel.Block() });
        block.PropertiesList.Add(new Property($"{prefix}Read", type, modifiers)
        {
            DeclaringBlock = block,
            Getter = new PropertyAccessor { Body = HandBuiltModel.Block() },
        });
    }

    private static List<string> Declarations(ExtensionBlock block)
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        var anyEmitted = false;
        ExtensionBlockEmitter.Emit(block, writer, diagnostics, ref anyEmitted);
        Assert.Empty(diagnostics.ToImmutableArray());
        return [.. writer.ToString().Split('\n').Select(line => line.Trim()).Where(line => line.Contains(" static "))];
    }

    private static ExtensionBlock Block(IMistType receiver, string carrierName)
    {
        return new ExtensionBlock("self", "Probe", new Scope(null), new ExtensionBlockDeclarationNode())
        {
            CarrierName = carrierName,
            ResolvedReceiverType = receiver,
        };
    }
}