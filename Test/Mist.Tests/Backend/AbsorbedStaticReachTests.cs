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

    private void AssertReads(StructType absorbing, string field, string call)
    {
        var (writer, diagnostics, anyEmitted) = (new CSharpWriter(), new DiagnosticBag(), false);
        TypeEmitter.Emit(absorbing, ConstraintClosureMap.Build(built.Model, diagnostics), built.Model.VariadicUses, writer, diagnostics, ref anyEmitted);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains($"return {field};", writer.ToString(), StringComparison.Ordinal);
        Assert.Contains($"return {call};", writer.ToString(), StringComparison.Ordinal);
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