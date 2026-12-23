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

/// <summary>
/// <c>Outer.Id</c> divides to a <c>Box</c> closed over itself. The box holds a union over its parameter, so it is
/// emitted as an internal copy at the top level (newtypes Requirement 5.5).
/// </summary>
public sealed class ConfinedOperatorTests
{
    private readonly HandBuiltModel built = new();
    private readonly MistAssembly self;
    private readonly CompilationUnit unit = new() { SourcePath = "outer.mist" };

    public ConfinedOperatorTests()
    {
        self = built.Model.AddSelfAssembly("probe");
        self.CompilationUnits.Add(unit);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(Accessibility.Protected, false, true)]
    [InlineData(Accessibility.Protected, true, true)]
    [InlineData(Accessibility.Private, false, false)]
    [InlineData(Accessibility.Private, true, false)]
    [InlineData(Accessibility.Internal, true, false)]
    [InlineData(Accessibility.Public, true, false)]
    public void AnOperatorIsAMethodWhereItsTypeIsReachedFurtherThanTheCopyItReturns(Accessibility access, bool intrinsic, bool method)
    {
        var (divide, add) = Declare(access, intrinsic);

        using var specialization = UnionSpecialization.Enter(built.Model, new DiagnosticBag());

        Assert.Equal(method, CarriedOperator.Applies(divide));
        Assert.Equal(method ? Accessibility.Internal : Accessibility.Public, OperatorMethods.Modifiers(divide).Accessibility);
        Assert.False(CarriedOperator.Applies(add));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void TheMethodIsEmittedNoWiderThanTheCopy()
    {
        var (divide, add) = Declare(Accessibility.Protected, intrinsic: false);
        var writer = new CSharpWriter();

        using var specialization = UnionSpecialization.Enter(built.Model, new DiagnosticBag());
        OperatorEmitter.Emit(divide, writer, new DiagnosticBag());
        OperatorEmitter.Emit(add, writer, new DiagnosticBag());

        var code = writer.ToString();
        Assert.Contains("internal static ", code, StringComparison.Ordinal);
        Assert.Contains(" __op_Division(", code, StringComparison.Ordinal);
        Assert.DoesNotContain("operator /", code, StringComparison.Ordinal);
        Assert.Contains("operator +", code, StringComparison.Ordinal);
    }

    private (Operator Divide, Operator Add) Declare(Accessibility access, bool intrinsic)
    {
        var box = Register(new ClassType("Box<>", "Probe", new Scope(null), null, null), Accessibility.Public);
        var parameter = new TypeParameter("T", 0, box.Scope, box);
        box.TypeParametersList.Add(parameter);
        box.FieldsList.Add(new Field("Held", built.Interner.GetOrCreateUnionType([parameter, built.Type("String")]), OwnershipKind.Unrestricted, Public)
        {
            DeclaringType = box,
        });
        var outer = Register(new ClassType("Outer", "Probe", new Scope(null), null, null), Accessibility.Public);
        unit.Types.AddRange([box, outer]);
        var id = Register(new StructType("Id", "Probe", new Scope(outer.Scope), outer, null), access);
        outer.NestedTypes.Add(id);

        if(intrinsic)
        {
            id.CloneSource = new StructType("Number", "Standard", new Scope(null), null, null) { Modifiers = Public with { IsIntrinsic = true } };
        }

        var closed = built.Interner.GetOrCreateConstructedType(box, [id]);
        return (binary(OperatorKind.Slash, closed), binary(OperatorKind.Plus, id));

        Operator binary(OperatorKind kind, IMistType returns)
        {
            var op = new Operator(kind, returns, [new Parameter("a", id), new Parameter("b", id)], Public with { IsStatic = true, IsIntrinsic = intrinsic })
            {
                DeclaringType = id,
            };
            id.OperatorsList.Add(op);
            return op;
        }
    }

    private static MemberModifiers Public => new() { Accessibility = Accessibility.Public };

    private T Register<T>(T type, Accessibility access) where T : MemberType
    {
        type.Assembly = self;
        type.Modifiers = Public with { Accessibility = access };
        _ = built.Model.RegisterType(type);
        return type;
    }
}