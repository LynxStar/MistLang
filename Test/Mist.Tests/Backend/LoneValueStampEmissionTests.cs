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
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Tests.Backend;

[Trait("Tier", "3")]
public sealed class LoneValueStampEmissionTests
{
    private const string Registration = "MistDefault<Hidden>.Ensure(() => Hidden.__CreateDefault());";

    private readonly GenericDefaultShapes shapes = new();

    private readonly ProgramModelClass model = new();

    private readonly ClassType program = HandBuiltModel.Class("Program");

    [Fact]
    public void AStaticFieldInitializer_RegistersThePrivateNestedDefaultBeforeItsValue()
    {
        var field = new Field("Early", shapes.Integer, OwnershipKind.Unrestricted, Static())
        {
            DeclaringType = program,
            DeclarationNode = HandBuiltModel.Node(40),
            Initializer = BlankOf(Hidden()),
        };

        var emitted = Emit(writer => FieldEmitter.Emit(field, inReadonlyType: false, writer, new DiagnosticBag()));

        Assert.Contains("Early = __InitializeEarly();", emitted, StringComparison.Ordinal);
        AssertRegisteredBefore("return Blank<Hidden>();", emitted);
    }

    [Fact]
    public void AStaticFieldInitializerNamingNoHiddenType_KeepsItsValueInPlace()
    {
        _ = BlankOf(Hidden());
        var field = new Field("Early", shapes.Integer, OwnershipKind.Unrestricted, Static())
        {
            DeclaringType = program,
            DeclarationNode = HandBuiltModel.Node(40),
            Initializer = BlankOf(shapes.Type("Open", isStruct: true)),
        };

        var emitted = Emit(writer => FieldEmitter.Emit(field, inReadonlyType: false, writer, new DiagnosticBag()));

        Assert.EndsWith("Early = Blank<Open>();", emitted.TrimEnd(), StringComparison.Ordinal);
    }

    [Fact]
    public void AnExpressionBodiedGetter_RegistersThePrivateNestedDefaultBeforeItsValue()
    {
        var getter = new PropertyAccessor { ExpressionBody = BlankOf(Hidden()) };
        var property = new Property("Late", shapes.Integer, Static()) { DeclaringType = program, Getter = getter };

        var emitted = Emit(writer => AccessorEmitter.Emit(
            getter, property, isSetter: false, isReadonly: false, writer, new DiagnosticBag(), shapes.Integer));

        AssertRegisteredBefore("return Blank<Hidden>();", emitted);
    }

    private static void AssertRegisteredBefore(string value, string emitted)
    {
        var registered = emitted.IndexOf(Registration, StringComparison.Ordinal);

        Assert.InRange(registered, 0, emitted.Length);
        Assert.InRange(emitted.IndexOf(value, StringComparison.Ordinal), registered, emitted.Length);
    }

    private string Emit(Action<CSharpWriter> emit)
    {
        var writer = new CSharpWriter();

        using(StorageStamping.Enter(model))
        {
            using(FieldReceiver.Holding(program, program.Name, []))
            {
                emit(writer);
            }
        }

        return writer.ToString();
    }

    private StructType Hidden()
    {
        var hidden = new StructType("Hidden", "Probe", new Scope(null), program, null)
        {
            Modifiers = new MemberModifiers { Accessibility = Accessibility.Private },
        };
        _ = GenericDefaultShapes.Slot(hidden, "Y", shapes.Integer, HandBuiltModel.Literal(shapes.Integer, 9L));
        return hidden;
    }

    private InvocationExpression BlankOf(IMistType element)
    {
        var blank = new Method("Blank", shapes.Integer, [], Static()) { DeclaringType = program };
        var parameter = new TypeParameter("T", 0, new Scope(null), null) { DeclaringMethod = blank };
        parameter.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Stampable));
        blank.TypeParametersList.Add(parameter);
        model.GenericCalls.Record(blank, [element]);
        var node = HandBuiltModel.Node();
        return new InvocationExpression(node, new MethodReferenceExpression(node, blank, [element]), [], shapes.Integer, blank, []);
    }

    private static MemberModifiers Static()
    {
        return new MemberModifiers { IsStatic = true, Accessibility = Accessibility.Private };
    }
}