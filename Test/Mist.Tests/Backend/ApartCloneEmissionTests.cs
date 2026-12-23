using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class ApartCloneEmissionTests
{
    private static readonly MemberModifiers PrivateStatic = new() { Accessibility = Accessibility.Private, IsStatic = true };

    private readonly InPlaceUnionCopies copies = new();
    private readonly Field made;
    private readonly Method bump;

    // Holder<T> is emitted per instantiation, holds `private static int made`, `private static int Bump()` and `private static int other`.
    public ApartCloneEmissionTests()
    {
        var integer = copies.Built.Type("Int32");
        made = new Field("made", integer, OwnershipKind.Unrestricted, PrivateStatic) { DeclaringType = copies.Holder };
        copies.Holder.FieldsList.Add(made);
        copies.Holder.FieldsList.Add(new Field("other", integer, OwnershipKind.Unrestricted, PrivateStatic) { DeclaringType = copies.Holder });
        bump = new Method("Bump", integer, [], PrivateStatic)
        {
            DeclaringType = copies.Holder,
            Body = Block(new ReturnStatement(Literal(integer, 1L), integer)),
        };
        copies.Holder.MethodsList.Add(bump);
        copies.Close(copies.Holder, copies.Built.Type("Boolean"));
        copies.Close(copies.Holder, integer);
    }

    [Fact]
    public void AStaticFieldAnotherClosingsCloneReaches_IsEmittedForTheAssemblyAndItsSiblingsStayPrivate()
    {
        DeclareClone(copies.Built.Type("Int32"));

        var emitted = Emit(copies.Built.Type("Int32"));

        Assert.Contains("internal static int made", emitted, StringComparison.Ordinal);
        Assert.Contains("private static int other", emitted, StringComparison.Ordinal);
        Assert.Contains("private static int Bump()", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void ACloneOverAnotherClosing_CallsThatClosingsPrivateMethodThroughAnAccessor()
    {
        DeclareClone(copies.Built.Type("Int32"));

        var emitted = Emit(copies.Built.Type("Boolean"));

        Assert.Contains("UnsafeAccessorKind.StaticMethod, Name = \"Bump\")]", emitted, StringComparison.Ordinal);
        Assert.Contains("_Bump(null)", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain(".Bump()", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void ACloneOverTheClosingItIsEmittedIn_CallsThatClosingsPrivateMethodDirectly()
    {
        DeclareClone(copies.Built.Type("Int32"));

        var emitted = Emit(copies.Built.Type("Int32"));

        Assert.DoesNotContain("UnsafeAccessor", emitted, StringComparison.Ordinal);
        Assert.Contains(".Bump()", emitted, StringComparison.Ordinal);
    }

    // type Far = new Holder<argument>.Kin, whose Count reads `made` and calls `Bump()`.
    private void DeclareClone(IMistType argument)
    {
        var integer = copies.Built.Type("Int32");
        var closing = copies.Built.Interner.GetOrCreateConstructedType(copies.Holder, [argument]);
        var kin = copies.Declare("Kin", copies.Holder, Accessibility.Public);
        var scope = new CloneScope(copies.Holder.Scope, kin, copies.Holder.Scope) { Enclosing = closing };
        var far = new ClassType("Far", "Probe", scope, copies.Holder, null) { Assembly = kin.Assembly, Modifiers = kin.Modifiers, CloneSource = kin };
        scope.Clone = far;
        copies.Holder.NestedTypes.Add(far);
        _ = copies.Built.Model.RegisterType(far);

        var receiver = new TypeReferenceExpression(Node(), closing);
        var read = new FieldReferenceExpression(Node(), made, integer)
        {
            Through = new MemberAccessExpression(Node(), receiver, "made", integer, member: new FieldResult(made, copies.Holder, [])),
        };
        var call = new InvocationExpression(Node(), new MemberAccessExpression(Node(), receiver, "Bump", integer), [], integer, bump, null);
        far.MethodsList.Add(new Method("Count", integer, [], kin.Modifiers)
        {
            DeclaringType = far,
            Body = Block(new ExpressionStatement(call), new ReturnStatement(read, integer)),
        });
    }

    private string Emit(IMistType argument)
    {
        var diagnostics = new DiagnosticBag();
        using var specialization = UnionSpecialization.Enter(copies.Built.Model, diagnostics);
        using var specializing = TypeEmitter.Specializing(copies.Built.Interner.GetOrCreateConstructedType(copies.Holder, [argument]));
        var writer = new CSharpWriter();
        TypeEmitter.EmitTypeBody(copies.Holder, new ConstraintClosureMap(), new VariadicUseRegistry(), writer, diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
    }
}