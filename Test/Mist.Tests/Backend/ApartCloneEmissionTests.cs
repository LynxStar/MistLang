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
    public void ACloneOverAnotherClosing_CallsTheCopyOfThatClosingsPrivateGenericMethodEachCallMeans()
    {
        var (integer, text) = (copies.Built.Type("Int32"), copies.Built.Type("String"));
        var run = copies.Run(copies.Holder, Accessibility.Private, integer);
        copies.Built.Model.GenericCalls.Record(run, [text]);
        var closing = copies.Built.Interner.GetOrCreateConstructedType(copies.Holder, [integer]);
        Declare(copies.Holder, closing, call(integer), call(text));

        var emitted = Emit(copies.Built.Type("Boolean"));

        foreach(var argument in new[] { integer, text })
        {
            Assert.Contains($"Name = \"Run__Standard_{argument.Name}\")]", emitted, StringComparison.Ordinal);
        }

        Assert.Contains("_Run(null, ", emitted, StringComparison.Ordinal);
        Assert.Contains("_Run_2(null, ", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("_Run<", emitted, StringComparison.Ordinal);

        ExpressionStatement call(IMistType argument)
        {
            var callee = new MemberAccessExpression(Node(), new TypeReferenceExpression(Node(), closing), "Run", integer, [argument]);
            return new ExpressionStatement(new InvocationExpression(Node(), callee, [Literal(argument, argument == integer ? 1L : "a")], integer, run, null));
        }
    }

    [Fact]
    public void ACloneOverTheClosingItIsEmittedIn_CallsThatClosingsPrivateMethodDirectly()
    {
        DeclareClone(copies.Built.Type("Int32"));

        var emitted = Emit(copies.Built.Type("Int32"));

        Assert.DoesNotContain("UnsafeAccessor", emitted, StringComparison.Ordinal);
        Assert.Contains(".Bump()", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(Accessibility.Private, "internal class Hidden")]
    [InlineData(Accessibility.Protected, "protected internal class Hidden")]
    public void AStaticOfATypeNestedInTheGeneric_IsEmittedBesideAnEquallyReachableTypeWhoseOwnMembersKeepTheirs(Accessibility access, string expected)
    {
        var integer = copies.Built.Type("Int32");
        var middle = copies.Declare("Middle", copies.Holder, Accessibility.Public);
        var hidden = copies.Declare("Hidden", middle, access);
        hidden.MethodsList.Add(new Method("Self", hidden, [], new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringType = hidden,
            Body = Block(new ReturnStatement(new ThisExpression(Node(), hidden), hidden)),
        });
        var held = new Field("held", hidden, OwnershipKind.Unrestricted, PrivateStatic with { Accessibility = access }) { DeclaringType = middle };
        middle.FieldsList.Add(held);
        var holder = copies.Built.Interner.GetOrCreateConstructedType(copies.Holder, [integer]);
        var closing = copies.Built.Interner.GetOrCreateConstructedType(middle, [], holder);
        var closed = copies.Built.Interner.GetOrCreateConstructedType(hidden, [], holder);
        Declare(middle, closing, new ExpressionStatement(Read(held, closing, closed)));

        var emitted = Emit(copies.Built.Type("Boolean"));

        Assert.Contains($"\n        {expected}", emitted.ReplaceLineEndings("\n"), StringComparison.Ordinal);
        Assert.Contains("internal static Probe.Holder__Standard_Boolean.Middle.Hidden held;", emitted, StringComparison.Ordinal);
        Assert.Contains("public Probe.Holder__Standard_Boolean.Middle.Hidden Self()", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void AHiddenTypeOnlyTheCloneNames_IsEmittedForTheAssembly()
    {
        var hidden = copies.Declare("Hidden", copies.Holder, Accessibility.Private);
        var unnamed = copies.Declare("Unnamed", copies.Holder, Accessibility.Private);
        var closing = copies.Built.Interner.GetOrCreateConstructedType(copies.Holder, [copies.Built.Type("Int32")]);
        var closed = copies.Built.Interner.GetOrCreateConstructedType(hidden, [], closing);
        Declare(copies.Holder, closing, new ExpressionStatement(new TypeLiteralExpression(Node(), closed, copies.Built.Type("Type"))));

        var emitted = Emit(copies.Built.Type("Boolean"));

        Assert.Contains("internal class Hidden", emitted, StringComparison.Ordinal);
        Assert.Contains($"private class {unnamed.Name}", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(Accessibility.Private, false, true)]
    [InlineData(Accessibility.Protected, false, true)]
    [InlineData(Accessibility.Private, true, false)]
    public void ATypeNestedInTheSourceIsGrantedToACloneThatNamesItFromOutside(Accessibility access, bool isWithin, bool granted)
    {
        var named = copies.Declare("Named", copies.Outer, access);
        var unnamed = copies.Declare("Unnamed", copies.Outer, access);
        var clone = Clone(copies.Outer, isWithin ? copies.Outer : null, enclosing: null);
        InPlaceUnionCopies.AddField(clone, "held", named, Accessibility.Private);

        using var specialization = UnionSpecialization.Enter(copies.Built.Model, new DiagnosticBag());

        Assert.Equal(granted, UnionSpecialization.GrantsAssemblyAccess(named));
        Assert.False(UnionSpecialization.GrantsAssemblyAccess(unnamed));
    }

    private static FieldReferenceExpression Read(Field field, ConstructedType closing, IMistType type)
    {
        return new FieldReferenceExpression(Node(), field, type)
        {
            Through = new MemberAccessExpression(Node(), new TypeReferenceExpression(Node(), closing), field.Name, type, member: new FieldResult(field, field.DeclaringType!, [])),
        };
    }

    private void DeclareClone(IMistType argument)
    {
        var integer = copies.Built.Type("Int32");
        var closing = copies.Built.Interner.GetOrCreateConstructedType(copies.Holder, [argument]);
        var call = new InvocationExpression(
            Node(), new MemberAccessExpression(Node(), new TypeReferenceExpression(Node(), closing), "Bump", integer), [], integer, bump, null);
        Declare(copies.Holder, closing, new ExpressionStatement(call), new ExpressionStatement(Read(made, closing, integer)));
    }

    private void Declare(ClassType around, ConstructedType closing, params Statement[] body)
    {
        var far = Clone(copies.Declare("Kin", around, Accessibility.Public), around, closing);
        far.MethodsList.Add(new Method("Count", copies.Built.Type("Void"), [], far.Modifiers) { DeclaringType = far, Body = Block(body) });
    }

    private ClassType Clone(ClassType source, ClassType? around, ConstructedType? enclosing)
    {
        var scope = new CloneScope(source.Scope.Parent, source, around?.Scope ?? new Scope(null)) { Enclosing = enclosing };
        var far = new ClassType("Far", "Probe", scope, around, null) { Assembly = source.Assembly, Modifiers = source.Modifiers, CloneSource = source };
        scope.Clone = far;
        around?.NestedTypes.Add(far);
        _ = copies.Built.Model.RegisterType(far);
        return far;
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