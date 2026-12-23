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

[Trait("Tier", "2")]
public sealed class UnionSpecializationBlockTests
{
    private static readonly MemberModifiers Public = new() { Accessibility = Accessibility.Public };

    private readonly HandBuiltModel built = new();

    private readonly ClassType rows = HandBuiltModel.Class("Rows<>");

    private readonly ExtensionBlock block;

    private readonly TypeParameter item;

    private readonly CompilationUnit unit = new() { SourcePath = "extensions.mist" };

    public UnionSpecializationBlockTests()
    {
        rows.TypeParametersList.Add(new TypeParameter("R", 0, rows.Scope, rows));
        _ = built.Model.RegisterType(rows);
        block = new ExtensionBlock("self", "Probe", new Scope(null), new ExtensionBlockDeclarationNode()) { CarrierName = "RowsExtensions" };
        item = new TypeParameter("U", 0, block.Scope, null);
        block.TypeParametersList.Add(item);
        block.ResolvedReceiverType = Construct(rows, item);
        built.Model.AddSelfAssembly("Probe").CompilationUnits.Add(unit);
        unit.Extensions.Add(block);
    }

    [Theory]
    [InlineData("union", true)]
    [InlineData("construction", true)]
    [InlineData("absence", true)]
    [InlineData("optional", false)]
    [InlineData("plain", false)]
    public void AMethodWritingAUnionOverItsBlocksParameterIsEmittedPerClosing_AndItsSiblingIsNot(string written, bool copied)
    {
        var optional = Union(item, built.Type("Void"));
        Expression absence = new VoidLiteralExpression(HandBuiltModel.Node(), VoidReading.Absence, optional);
        var method = Declare("Run", written switch
        {
            "union" => Union(item, built.Type("Boolean")),
            "construction" => Construct(Holder(), item),
            "optional" => optional,
            _ => item,
        }, written == "absence" ? new ReturnStatement(absence, optional) : null);
        var sibling = Declare("Keep", item);
        var called = Closed(method, built.Type("Int32"));
        built.Model.GenericCalls.Record(called, []);
        built.Model.GenericCalls.Record(Closed(sibling, built.Type("Int32")), []);

        var (emitted, call) = Emit(called, []);

        Assert.Equal(copied ? "Run__Standard_Int32" : "Run<int>", call);
        Assert.Contains(copied ? "static void Run__Standard_Int32(this Probe.Rows<int> self, " : "static void Run<U>(this Probe.Rows<U> self, ", emitted, StringComparison.Ordinal);
        Assert.Contains("static void Keep<U>(this Probe.Rows<U> self, U value)", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void AMethodsOwnArgumentsFollowItsBlocksInTheCopy()
    {
        var method = Declare("Pair", Union(item, built.Type("Boolean")));
        method.TypeParametersList.Add(new TypeParameter("V", 0, block.Scope, null) { DeclaringMethod = method });
        var called = Closed(method, built.Type("Int32"));
        built.Model.GenericCalls.Record(called, [built.Type("String")]);

        var (emitted, call) = Emit(called, [built.Type("String")]);

        Assert.Equal("Pair__Standard_Int32__Standard_String", call);
        Assert.Contains($"static void {call}(this Probe.Rows<int> self, ", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AMethodCallingACopiedSiblingAtItsBlocksParameterIsCopiedAtTheSameClosing(bool throughAReceiver)
    {
        var method = Declare("Run", Union(item, built.Type("Boolean")));
        var callee = throughAReceiver ? Closed(method, item) : method;
        var caller = Declare("Forward", item, new ExpressionStatement(new InvocationExpression(
            HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), callee), [], built.Type("Void"), callee, null)));
        built.Model.GenericCalls.Record(callee, []);
        built.Model.GenericCalls.Record(Closed(caller, built.Type("String")), []);

        using var specialization = UnionSpecialization.Enter(built.Model, new DiagnosticBag());

        Assert.Equal(["String"], Instances(caller));
        Assert.Equal(["String"], Instances(method));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnAnswerIsCopiedForTheMemberThatCallsItsSlot_WhereASiblingCallsTheAnswerItself(bool siblingIsCalled)
    {
        var contract = new AbstractType("IHas", "Probe", new Scope(null), null, null) { Modifiers = Public };
        var answering = HandBuiltModel.Class("Answering");
        answering.BaseAbstractTypes.Add(contract);
        var slot = Has(contract, body: null);
        var answer = Has(answering, HandBuiltModel.Block());
        var dispatching = Declare("Dispatching", item, Calling(slot));
        var direct = Declare("Direct", item, Calling(answer));
        built.Model.GenericCalls.Record(Closed(dispatching, built.Type("Int32")), []);
        if(siblingIsCalled)
        {
            built.Model.GenericCalls.Record(Closed(direct, built.Type("String")), []);
        }

        using var specialization = UnionSpecialization.Enter(built.Model, new DiagnosticBag());

        Assert.Equal(["Int32"], Instances(slot));
        Assert.Equal(siblingIsCalled ? ["Int32", "String"] : ["Int32"], Instances(answer).Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("Boolean", "Run__Standard_Boolean__o0", "Run__Standard_Boolean__o1")]
    [InlineData("Int32", "Run__Standard_Int32", "Run__Standard_Int32")]
    public void OverloadsTakingTheSameTypesAtAClosingAreCopiedApart_AndAConditionalCallNamesTheOneItReaches(string closing, string first, string second)
    {
        var argument = built.Type(closing);
        var returned = Union(item, built.Type("String"));
        var calls = new IMistType[] { item, built.Type("Boolean") }.Select(taken =>
        {
            var method = new Method("Run", returned, [new Parameter("value", taken)], Public) { DeclaringBlock = block, Body = HandBuiltModel.Block() };
            block.MethodsList.Add(method);
            return method;
        }).ToList().ConvertAll(method => Closed(method, argument));
        calls.ForEach(call => built.Model.GenericCalls.Record(call, []));
        var receiver = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("rows", Union(Construct(rows, argument), built.Type("Void"))));
        var diagnostics = new DiagnosticBag();

        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);
        var rendered = calls.ConvertAll(call => BodyEmitter.Render(new InvocationExpression(HandBuiltModel.Node(),
            new MemberAccessExpression(HandBuiltModel.Node(), receiver, call.Name, call.ReturnType, isConditional: true), [], call.ReturnType, call, null), diagnostics));

        Assert.Equal([$"rows?.{first}()", $"rows?.{second}()"], rendered);
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData(true, "get_Head__Standard_Int32")]
    [InlineData(false, "get_Head<int>")]
    public void APropertyWritingAUnionOverItsBlocksParameterIsReadFromTheCopyOfItsClosing(bool union, string expected)
    {
        var type = union ? Union(item, built.Type("Boolean")) : item;
        var property = new Property("Head", type, Public) { DeclaringBlock = block, Getter = new PropertyAccessor { Body = HandBuiltModel.Block() } };
        block.PropertiesList.Add(property);
        var closing = TypeSubstitution.ForParameters([item], [built.Type("Int32")]);
        var receiver = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("rows", Construct(rows, built.Type("Int32"))));
        var read = new ExtensionPropertyAccessExpression(HandBuiltModel.Node(), receiver, property, block.CarrierName, closing.Apply(type, built.Interner))
        {
            Block = block,
            BlockClosing = closing,
        };
        built.Model.GenericCalls.Record(read);
        var diagnostics = new DiagnosticBag();

        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);
        var writer = new CSharpWriter();
        var emitted = false;
        ExtensionBlockEmitter.Emit(block, writer, diagnostics, ref emitted);

        Assert.EndsWith($".{expected}(rows)", BodyEmitter.Render(read, diagnostics), StringComparison.Ordinal);
        Assert.Contains(union ? $"{expected}(this Probe.Rows<int> self)" : "get_Head<U>(this Probe.Rows<U> self)", writer.ToString(), StringComparison.Ordinal);
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    private Method Has(MemberType owner, Block? body)
    {
        var taken = new TypeParameter("T", 0, owner.Scope, null);
        var method = new Method("Has", built.Type("Void"), [new Parameter("value", Union(taken, built.Type("Boolean")))], Public)
        {
            DeclaringType = owner,
            Body = body,
        };
        taken.DeclaringMethod = method;
        method.TypeParametersList.Add(taken);
        owner.MethodsList.Add(method);
        unit.Types.Add(owner);
        _ = built.Model.RegisterType(owner);
        return method;
    }

    private ExpressionStatement Calling(Method callee)
    {
        built.Model.GenericCalls.Record(callee, [item]);
        return new ExpressionStatement(new InvocationExpression(
            HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), callee, [item]), [], built.Type("Void"), callee, null));
    }

    private static List<string> Instances(Method method)
    {
        return [.. UnionSpecialization.InstancesOf(method).SelectMany(arguments => arguments).Select(argument => argument.Name)];
    }

    private (string Emitted, string Call) Emit(Method called, IReadOnlyList<IMistType> written)
    {
        var diagnostics = new DiagnosticBag();
        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);
        var writer = new CSharpWriter();
        var emitted = false;
        ExtensionBlockEmitter.Emit(block, writer, diagnostics, ref emitted);
        var (arguments, parameters) = ExtensionBlockEmitter.CallTypeArguments(called, written);
        Assert.Empty(diagnostics.ToImmutableArray());
        return (writer.ToString(), (TypeNameEmitter.SpecializedCallName(arguments, parameters, out _) ?? called.Name) + BodyEmitter.EmitTypeArguments(arguments, parameters));
    }

    private Method Declare(string name, IMistType taken, Statement? statement = null)
    {
        var method = new Method(name, built.Type("Void"), [new Parameter("value", taken)], Public)
        {
            DeclaringBlock = block,
            Body = statement is null ? HandBuiltModel.Block() : HandBuiltModel.Block(statement),
        };
        block.MethodsList.Add(method);
        return method;
    }

    private Method Closed(Method method, IMistType argument)
    {
        return ExtensionSpecialization.Close(method, block, [argument], built.Interner);
    }

    private ClassType Holder()
    {
        var holder = HandBuiltModel.Class("Holder<>");
        var held = new TypeParameter("K", 0, holder.Scope, holder);
        holder.TypeParametersList.Add(held);
        _ = built.Model.RegisterType(holder);
        _ = Union(held, built.Type("Boolean"));
        return holder;
    }

    private IMistType Construct(ClassType definition, IMistType argument)
    {
        return built.Interner.GetOrCreateConstructedType(definition, [argument]);
    }

    private IMistType Union(params IMistType[] constituents)
    {
        return built.Interner.GetOrCreateUnionType([.. constituents]);
    }
}