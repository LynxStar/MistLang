using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.DeclarationFragments;

namespace Mist.Tests.Backend;

/// <summary>
/// <c>Outer.Middle.Inner</c> closed over the private <c>Outer.Token</c> is written in <c>Outer</c>, outside the class that
/// derives from <c>Far</c> (full-accessibility-model Requirement 15.5).
/// </summary>
[Trait("Tier", "2")]
public sealed class RelocatedProtectedReachTests
{
    private readonly HandBuiltModel built = new();

    [Theory]
    [InlineData("Middle", false)]
    [InlineData("Outer", true)]
    [InlineData("Inner", true)]
    public void AMovedBodyNamesAProtectedStaticOnlyWhereATypeAroundItStillDerivesFromItsOwner(string alsoDeriving, bool named)
    {
        var integer = built.Type("Int32");
        var (outer, far) = (Declare("Outer"), Declare("Far"));
        var (token, middle) = (Declare("Token", outer), Declare("Middle", outer));
        token.Modifiers = Public with { Accessibility = Accessibility.Private };
        var inner = Declare("Inner<>", middle);
        middle.BaseType = far;
        (alsoDeriving == "Outer" ? outer : alsoDeriving == "Inner" ? inner : middle).BaseType = far;
        var parameter = new TypeParameter("A", 0, inner.Scope, inner);
        inner.TypeParametersList.Add(parameter);
        inner.FieldsList.Add(new Field("Held", built.Interner.GetOrCreateUnionType([parameter, built.Type("String")]), OwnershipKind.Unrestricted, Public) { DeclaringType = inner });
        var size = new Method("Size", integer, [], Public with { Accessibility = Accessibility.Protected, IsStatic = true }) { DeclaringType = far };
        far.MethodsList.Add(size);
        var call = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), size), [], integer, size, []);
        inner.MethodsList.Add(new Method("Go", integer, [], Public) { DeclaringType = inner, Body = HandBuiltModel.Block(new ReturnStatement(call, integer)) });
        var copy = built.Interner.GetOrCreateConstructedType(inner, [token]);

        var diagnostics = new DiagnosticBag();
        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);
        var writer = new CSharpWriter();
        var anyEmitted = false;
        TypeEmitter.Emit(outer, new ConstraintClosureMap(), new VariadicUseRegistry(), writer, diagnostics, ref anyEmitted);

        Assert.StartsWith("Probe.Outer.__MistUnion", TypeNameEmitter.Emit(copy), StringComparison.Ordinal);
        Assert.Equal(!named, writer.ToString().Contains("UnsafeAccessorKind.StaticMethod, Name = \"Size\"", StringComparison.Ordinal));
    }

    private ClassType Declare(string name, ClassType? declaring = null)
    {
        var type = new ClassType(name, "Probe", new Scope(declaring?.Scope), declaring, null) { Modifiers = Public };
        declaring?.NestedTypes.Add(type);
        _ = built.Model.RegisterType(type);
        return type;
    }
}