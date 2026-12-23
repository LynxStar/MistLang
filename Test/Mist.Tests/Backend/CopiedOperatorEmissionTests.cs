using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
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

/// <summary>
/// The operators of <c>V</c>, which holds an optional over its parameter and is emitted once per closing.
/// </summary>
[Trait("Tier", "2")]
public sealed class CopiedOperatorEmissionTests
{
    private static readonly MemberModifiers Static = new() { Accessibility = Accessibility.Public, IsStatic = true };

    private readonly HandBuiltModel built = new();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnOperatorIsTheMethodACallOutsideTheCopyNames(bool isStruct)
    {
        var (owner, parameter, closed) = Copied(isStruct);
        var text = built.Type("String");
        var negation = new Operator(OperatorKind.Minus, text, [new Parameter("a", Self(owner))], Static)
        {
            DeclaringType = owner,
            Body = HandBuiltModel.Block(new ReturnStatement(HandBuiltModel.Literal(text, "neg"), text)),
        };
        var use = new UnaryExpression(HandBuiltModel.Node(), UnaryOperatorKind.Negate, Local("value", closed), text)
        {
            Operator = negation,
            OperatorClosing = TypeSubstitution.ForParameters([parameter], closed.TypeArguments),
            ParameterTypes = [closed],
        };

        using var specialization = UnionSpecialization.Enter(built.Model, new DiagnosticBag());

        Assert.Contains("static string __op_Subtraction(Probe.V__Standard_Int32 a)", Declared(closed, negation), StringComparison.Ordinal);
        Assert.Equal("Probe.V__Standard_Int32.__op_Subtraction(value)", BodyEmitter.Render(use, new DiagnosticBag()));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AConversionIsTheMethodACastOutsideTheCopyNames(bool isStruct)
    {
        var (owner, _, closed) = Copied(isStruct);
        var integer = built.Type("Int32");
        var conversion = new CastOperator(Self(owner), new Parameter("x", integer), isImplicit: true, Static)
        {
            DeclaringType = owner,
            Body = HandBuiltModel.Block(new ReturnStatement(Local("kept", Self(owner)), Self(owner))),
        };
        var use = new CastExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(integer, 6L), closed, [new ConversionFunction(conversion, integer, closed)], closed);

        using var specialization = UnionSpecialization.Enter(built.Model, new DiagnosticBag());

        Assert.Contains("static Probe.V__Standard_Int32 __Implicit(int x)", Declared(closed, conversion), StringComparison.Ordinal);
        Assert.Equal("Probe.V__Standard_Int32.__Implicit(6)", BodyEmitter.Render(use, new DiagnosticBag()));
    }

    private (ConcreteType Owner, TypeParameter Parameter, ConstructedType Closed) Copied(bool isStruct)
    {
        ConcreteType owner = isStruct
            ? new StructType("V<>", "Probe", new Scope(null), null, null)
            : new ClassType("V<>", "Probe", new Scope(null), null, null);
        owner.Assembly = new MistAssembly("Probe", MistAssemblyKind.Self);
        owner.Modifiers = new MemberModifiers { Accessibility = Accessibility.Public };
        _ = built.Model.RegisterType(owner);
        var parameter = new TypeParameter("T", 0, owner.Scope, owner);
        owner.TypeParametersList.Add(parameter);
        owner.FieldsList.Add(new Field("Held", built.Interner.GetOrCreateUnionType([parameter, built.Type("Void")]), OwnershipKind.Unrestricted, default)
        {
            DeclaringType = owner,
        });
        return (owner, parameter, built.Interner.GetOrCreateConstructedType(owner, [built.Type("Int32")]));
    }

    private ConstructedType Self(ConcreteType owner)
    {
        return built.Interner.GetOrCreateConstructedType(owner, [.. owner.TypeParametersList]);
    }

    private static LocalReferenceExpression Local(string name, IMistType type)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable(name, type));
    }

    private static string Declared(ConstructedType closed, Method operation)
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        using var copy = TypeEmitter.Specializing(closed);

        if(operation is CastOperator conversion)
        {
            CastOperatorEmitter.Emit(conversion, writer, diagnostics);
        }
        else
        {
            OperatorEmitter.Emit((Operator)operation, writer, diagnostics);
        }

        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
    }
}