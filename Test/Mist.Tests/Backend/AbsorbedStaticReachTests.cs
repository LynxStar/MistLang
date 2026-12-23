using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// <c>Outer.Basis</c> reads the statics of the generic <c>Outer</c> by their bare names. Each closing of <c>Outer</c>
/// has its own (specs/generics-type-arguments 10), so a struct that absorbs the body reads those of the closing its base
/// clause gives.
/// </summary>
[Trait("Tier", "2")]
public sealed class AbsorbedStaticReachTests
{
    private readonly HandBuiltModel built = new();
    private readonly ClassType outer = new("Outer<>", "Probe", new Scope(null), null, null);
    private readonly StructType basis;

    public AbsorbedStaticReachTests()
    {
        _ = DeclarationFragments.Parameter(outer, outer.Scope, "T");
        basis = Nested("Basis");
        var integer = built.Type("Int32");
        var shared = new MemberModifiers { Accessibility = Accessibility.Internal, IsStatic = true };
        var made = new Field("made", integer, OwnershipKind.Unrestricted, shared) { DeclaringType = outer };
        var bump = new Method("Bump", integer, [], shared) { DeclaringType = outer, Body = DeclarationFragments.Returning(HandBuiltModel.Literal(integer, 1L)) };
        outer.FieldsList.Add(made);
        outer.MethodsList.Add(bump);
        var node = HandBuiltModel.Node();
        Declare("Raw", new FieldReferenceExpression(node, made));
        Declare("Up", new InvocationExpression(node, new FunctionReferenceExpression(node, null, bump, new FunctionType([], integer)), [], integer, bump, []));
    }

    [Fact]
    public void AStructOutsideTheGeneric_NamesTheClosingItsBaseClauseGives()
    {
        var outside = HandBuiltModel.Struct("Outside");
        outside.BaseType = Closed(built.Type("String"));

        AssertReads(outside, "Probe.Outer<string>.made", "Probe.Outer<string>.Bump()");
    }

    [Fact]
    public void AStructInAnotherClosing_NamesTheClosingItsBaseClauseGives()
    {
        var kin = Nested("Kin");
        kin.BaseType = Closed(built.Type("String"));

        AssertReads(kin, "Probe.Outer<string>.made", "Probe.Outer<string>.Bump()");
    }

    [Fact]
    public void AStructInTheSameClosing_StaysInIt()
    {
        var kin = Nested("Kin");
        kin.BaseType = Closed(outer.TypeParametersList[0]);

        AssertReads(kin, "Probe.Outer<T>.made", "Bump()");
    }

    [Theory]
    [InlineData(null, "Char")]
    [InlineData("String", "String")]
    public void APrivateStaticOfAGenericWrittenOncePerClosing_IsReachedInTheClosingTheBodyNames(string? named, string reached)
    {
        DeclareHidden(named);
        var far = HandBuiltModel.Struct("Far");
        far.BaseType = new ConstructedType(basis, [], built.Interner.GetOrCreateConstructedType(outer, [built.Type("Char")]));

        using var copies = UnionSpecialization.Enter(built.Model, new DiagnosticBag());
        var emitted = Emit(far);

        Assert.All(["kept", "get_Size", "Hide"], member => Assert.Contains($"__Absorbed_Probe_Outer{reached}_{member}(Probe.Outer__Standard_{reached}? __target)", emitted, StringComparison.Ordinal));
    }

    [Fact]
    public void ANewtypeOverAnotherClosing_ReachesThatClosingInTheBodyItAbsorbs()
    {
        DeclareHidden(null);
        var integer = built.Type("Int32");
        var own = new Field("own", integer, OwnershipKind.Unrestricted, new MemberModifiers { Accessibility = Accessibility.Private }) { DeclaringType = basis };
        basis.FieldsList.Add(own);
        var node = HandBuiltModel.Node();
        Declare("Owned", new MemberAccessExpression(node, new DefaultExpression(node, basis), "own", integer, member: new FieldResult(own, basis, [])));
        var source = built.Interner.GetOrCreateConstructedType(outer, [built.Type("String")]);
        var copy = built.Interner.GetOrCreateConstructedType(outer, [built.Type("Boolean")]);
        var kin = Nested("Kin");
        var scope = new CloneScope(outer.Scope, kin, outer.Scope) { Enclosing = source };
        var far = new StructType("Far", "Probe", scope, outer, null) { CloneSource = kin, BaseType = new ConstructedType(basis, [], source) };
        scope.Clone = far;
        outer.NestedTypes.Add(far);

        using var copies = UnionSpecialization.Enter(built.Model, new DiagnosticBag());
        using var specializing = TypeEmitter.Specializing(copy);
        var emitted = Emit(far);

        Assert.All(["kept", "Size", "Hide()"], member => Assert.Contains($"return Probe.Outer__Standard_String.{member};", emitted, StringComparison.Ordinal));
        Assert.Contains("return __Absorbed_Probe_OuterString_Basis_own(", emitted, StringComparison.Ordinal);
    }

    private void DeclareHidden(string? named)
    {
        var integer = built.Type("Int32");
        var hidden = new MemberModifiers { Accessibility = Accessibility.Private, IsStatic = true };
        var kept = new Field("kept", integer, OwnershipKind.Unrestricted, hidden) { DeclaringType = outer };
        var size = new Property("Size", integer, hidden) { DeclaringType = outer, Getter = new PropertyAccessor { Body = DeclarationFragments.Returning(HandBuiltModel.Literal(integer, 1L)) } };
        var hide = new Method("Hide", integer, [], hidden) { DeclaringType = outer, Body = DeclarationFragments.Returning(HandBuiltModel.Literal(integer, 1L)) };
        outer.FieldsList.AddRange([kept, new Field("spare", built.Interner.GetOrCreateUnionType([outer.TypeParametersList[0], built.Type("Void")]), OwnershipKind.Unrestricted, hidden) { DeclaringType = outer }]);
        outer.PropertiesList.Add(size);
        outer.MethodsList.Add(hide);
        _ = built.Model.RegisterType(outer);
        var node = HandBuiltModel.Node();
        var other = named is null ? null : new TypeReferenceExpression(node, built.Interner.GetOrCreateConstructedType(outer, [built.Type(named)]));
        Declare("Kept", other is null ? new FieldReferenceExpression(node, kept) : new MemberAccessExpression(node, other, "kept", integer, member: new FieldResult(kept, outer, [])));
        Declare("Sized", other is null ? new PropertyReferenceExpression(node, size) : new MemberAccessExpression(node, other, "Size", integer, member: new PropertyResult(size, outer, [])));
        Declare("Hid", new InvocationExpression(node, other is null ? new MethodReferenceExpression(node, hide) : new MemberAccessExpression(node, other, "Hide", integer), [], integer, hide, []));
    }

    private void AssertReads(StructType absorbing, string field, string call)
    {
        var emitted = Emit(absorbing);

        Assert.Contains($"return {field};", emitted, StringComparison.Ordinal);
        Assert.Contains($"return {call};", emitted, StringComparison.Ordinal);
    }

    private string Emit(StructType absorbing)
    {
        var (writer, diagnostics, anyEmitted) = (new CSharpWriter(), new DiagnosticBag(), false);
        TypeEmitter.Emit(absorbing, ConstraintClosureMap.Build(built.Model, diagnostics), built.Model.VariadicUses, writer, diagnostics, ref anyEmitted);

        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
    }

    private ConstructedType Closed(IMistType argument)
    {
        return new ConstructedType(basis, [], new ConstructedType(outer, [argument]));
    }

    private StructType Nested(string name)
    {
        var nested = new StructType(name, "Probe", new Scope(outer.Scope), outer, null);
        outer.NestedTypes.Add(nested);
        return nested;
    }

    private void Declare(string name, Expression value)
    {
        basis.MethodsList.Add(new Method(name, value.Type, [], DeclarationFragments.Public)
        {
            DeclaringType = basis,
            Body = DeclarationFragments.Returning(value),
        });
    }
}