using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.DeclarationFragments;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class UnionSpecializationBlockGetterTests
{
    private readonly HandBuiltModel built = new();
    private readonly ClassType integer;
    private readonly ClassType keep = HandBuiltModel.Class("Keep<>");
    private readonly ClassType rows = HandBuiltModel.Class("Rows<>");
    private readonly ClassType program = HandBuiltModel.Class("Program");
    private readonly CompilationUnit unit = new() { SourcePath = "extensions.mist" };

    public UnionSpecializationBlockGetterTests()
    {
        integer = built.Type("Int32");
        built.Model.AddSelfAssembly("Probe").CompilationUnits.Add(unit);
        var held = Parameter(keep, keep.Scope, "T");
        _ = Parameter(rows, rows.Scope, "R");
        keep.FieldsList.Add(new Field("Held", built.Interner.GetOrCreateUnionType([held, built.Type("String")]), default, Public) { DeclaringType = keep });
        foreach(var type in new[] { keep, rows, program })
        {
            type.Modifiers = Public;
            unit.Types.Add(type);
            _ = built.Model.RegisterType(type);
        }
    }

    [Theory]
    [InlineData("a copied receiver", true)]
    [InlineData("a union", true)]
    [InlineData("nothing", false)]
    public void AGetterIsEmittedPerClosingWhereItWritesOverItsBlocksParameter_AndItsSiblingIsNot(string written, bool copied)
    {
        var block = Block(written == "a copied receiver" ? keep : rows);
        var property = Property(block, "Num", written == "a union"
            ? built.Interner.GetOrCreateUnionType([block.TypeParametersList[0], built.Type("Boolean")]) : integer);
        var read = Read(property, integer);
        Run(read);

        using var specialization = UnionSpecialization.Enter(built.Model, new DiagnosticBag());
        var emitted = Emit(block);

        Assert.Equal(copied, emitted.Contains(" get_Num__Standard_Int32(this ", StringComparison.Ordinal));
        Assert.Equal(!copied, emitted.Contains(" get_Num<U>(this ", StringComparison.Ordinal));
        Assert.Contains(copied ? ".get_Num__Standard_Int32(" : ".get_Num<int>(", BodyEmitter.Render(read, new DiagnosticBag()), StringComparison.Ordinal);
    }

    [Fact]
    public void ASiblingThatWritesNothingOverTheParameterStaysGeneric()
    {
        var block = Block(rows);
        var parameter = block.TypeParametersList[0];
        var copied = Property(block, "Either", built.Interner.GetOrCreateUnionType([parameter, built.Type("Boolean")]));
        var plain = Property(block, "Plain", integer);
        Run(Read(copied, integer), Read(plain, integer));

        using var specialization = UnionSpecialization.Enter(built.Model, new DiagnosticBag());

        Assert.Equal(["Int32"], Closings(copied));
        Assert.False(UnionSpecialization.Specializes(Getter(plain)));
    }

    [Fact]
    public void AGetterReadAtADeeperClosingByItsSiblingIsCopiedOnlyAsDeepAsItIsRead()
    {
        var block = Block(keep);
        var inner = Property(block, "Inner", integer);
        var outer = Property(block, "Outer", integer, Read(inner, Construct(keep, block.TypeParametersList[0])));
        Run(Read(outer, integer));
        var diagnostics = new DiagnosticBag();

        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Equal(["Int32"], Closings(outer));
        Assert.Equal(["Keep<>"], Closings(inner));
    }

    [Fact]
    public void AMethodReadingACopiedSiblingAtItsBlocksParameterIsCopiedAtTheSameClosing()
    {
        var block = Block(rows);
        var parameter = block.TypeParametersList[0];
        var either = Property(block, "Either", built.Interner.GetOrCreateUnionType([parameter, built.Type("Boolean")]));
        var reading = Method(block, "Reading", Read(either, parameter));
        built.Model.GenericCalls.Record(Closed(reading, integer), []);

        using var specialization = UnionSpecialization.Enter(built.Model, new DiagnosticBag());

        Assert.Equal(["Int32"], UnionSpecialization.InstancesOf(reading).Select(arguments => arguments[0].Name));
        Assert.Equal(["Int32"], Closings(either));
    }

    [Fact]
    public void AMethodCalledAtADeeperClosingByItsSiblingIsCopiedOnlyAsDeepAsItIsCalled()
    {
        var block = Block(keep);
        var inner = Method(block, "Inner", HandBuiltModel.Literal(integer, 1L));
        var called = Closed(inner, Construct(keep, block.TypeParametersList[0]));
        var node = HandBuiltModel.Node();
        var outer = Method(block, "Outer", new InvocationExpression(node, new MethodReferenceExpression(node, called), [], integer, called, []));
        built.Model.GenericCalls.Record(called, []);
        built.Model.GenericCalls.Record(Closed(outer, integer), []);
        var diagnostics = new DiagnosticBag();

        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Equal(["Keep<>"], UnionSpecialization.InstancesOf(inner).Select(arguments => ((ConstructedType)arguments[0]).Definition.Name));
    }

    [Fact]
    public void AGetterThatReadsItselfAtADeeperClosingIsRefusedByItsOwnName()
    {
        var block = Block(keep);
        var parameter = block.TypeParametersList[0];
        var body = new PropertyAccessor();
        var deep = new Property("DeeperThanTheTypeItIsReadFrom", integer, Public) { DeclaringBlock = block, DeclarationNode = HandBuiltModel.Node(), Getter = body };
        block.PropertiesList.Add(deep);
        body.ExpressionBody = Read(deep, Construct(keep, parameter));
        Run(Read(deep, integer));
        var diagnostics = new DiagnosticBag();

        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);

        var error = Assert.Single(diagnostics.ToImmutableArray());
        Assert.Equal(BackendDiagnostics.UnboundedSpecialization.Number, error.Number);
        Assert.Contains("'DeeperThanTheTypeItIsReadFrom'", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("get_", error.Message, StringComparison.Ordinal);
    }

    private static ExtensionGetter Getter(Property property)
    {
        return ExtensionPropertyCalls.Getter(property, property.DeclaringBlock!, property.Type, closing: null);
    }

    private static List<string> Closings(Property property)
    {
        return [.. UnionSpecialization.InstancesOf(Getter(property))
            .Select(arguments => arguments[0] is ConstructedType { Definition.Name: var name } ? name : arguments[0].Name)];
    }

    private IMistType Construct(ClassType definition, IMistType argument)
    {
        return built.Interner.GetOrCreateConstructedType(definition, [argument]);
    }

    private ExtensionBlock Block(ClassType receiver)
    {
        var block = new ExtensionBlock("self", "Probe", new Scope(null), new ExtensionBlockDeclarationNode()) { CarrierName = "Extensions" };
        var parameter = new TypeParameter("U", 0, block.Scope, null);
        block.TypeParametersList.Add(parameter);
        block.ResolvedReceiverType = Construct(receiver, parameter);
        unit.Extensions.Add(block);
        return block;
    }

    private static Property Property(ExtensionBlock block, string name, IMistType type, Expression? value = null)
    {
        var property = new Property(name, type, Public)
        {
            DeclaringBlock = block,
            DeclarationNode = HandBuiltModel.Node(),
            Getter = new PropertyAccessor { ExpressionBody = value ?? HandBuiltModel.Literal(type, 1L) },
        };
        block.PropertiesList.Add(property);
        return property;
    }

    private Method Method(ExtensionBlock block, string name, Expression value)
    {
        var method = new Method(name, integer, [], Public) { DeclaringBlock = block, Body = Returning(value) };
        block.MethodsList.Add(method);
        return method;
    }

    private static Method Closed(Method method, IMistType argument)
    {
        return new Method(method.Name, method.ReturnType, [], Public)
        {
            DeclaringBlock = method.DeclaringBlock,
            SourceDeclaration = method,
            BlockClosing = TypeSubstitution.ForParameters(method.DeclaringBlock!.TypeParametersList, [argument]),
        };
    }

    private ExtensionPropertyAccessExpression Read(Property property, IMistType argument)
    {
        var block = property.DeclaringBlock!;
        var closing = TypeSubstitution.ForParameters(block.TypeParametersList, [argument]);
        var receiver = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("held", closing.Apply(block.ResolvedReceiverType!, built.Interner)));
        var read = new ExtensionPropertyAccessExpression(HandBuiltModel.Node(), receiver, property, block.CarrierName, closing.Apply(property.Type, built.Interner))
        {
            Block = block,
            BlockClosing = closing,
        };
        built.Model.GenericCalls.Record(read);
        return read;
    }

    private void Run(params Expression[] reads)
    {
        program.MethodsList.AddRange(reads.Select((read, index) => new Method($"Run{index}", read.Type, [], Public) { DeclaringType = program, Body = Returning(read) }));
    }

    private static string Emit(ExtensionBlock block)
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        var anyEmitted = false;
        ExtensionBlockEmitter.Emit(block, writer, diagnostics, ref anyEmitted);
        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
    }
}