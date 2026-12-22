using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class FlagsLoopBindingTests
{
    private readonly BindingFragments f = new();

    [Theory]
    [InlineData(null)]
    [InlineData("Access")]
    public void ALoopOverAFlagsEnum_GivesItsVariableTheEnumItself(string? written)
    {
        var access = Access(isFlags: true);
        var loop = Bind(access, written);

        Assert.Same(access, loop.Variable.Type);
        Assert.Null(loop.ElementConversion);
        Assert.Null(loop.GetEnumerator);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void ALoopOverARefinementOfAFlagsEnum_GivesTheEnumRatherThanTheRefinement()
    {
        var access = Access(isFlags: true);

        Assert.Same(access, Bind(HandBuiltModel.Refined(access, "Chosen"), null).Variable.Type);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData("ordinary")]
    [InlineData("optional")]
    public void AnOrdinaryEnumOrAnOptionalCombination_HasNoElementToInfer(string shape)
    {
        var access = Access(isFlags: shape == "optional");

        Assert.True(Bind(shape == "optional" ? f.Built.Interner.GetOrCreateUnionType([access, f.Built.Type("Void")]) : access, null).Variable.IsFailed);
        Assert.Equal("MIST0373", Assert.Single(f.Diagnostics.ToImmutableArray()).Number.Value);
    }

    [Fact]
    public void OneMemberPassedToAParamsArrayOfItsEnum_IsOneElement()
    {
        var access = Access(isFlags: true);
        var array = f.Built.Interner.GetOrCreateConstructedType(f.Built.Type("Array<,>"), [access, f.Built.Interner.GetOrCreateUnknownValue(f.Built.Type("Int32"))]);
        var many = f.Function("Many", f.Built.Type("Void"), array);
        many.ParametersList[0].IsFlattened = true;
        f.Scope.DeclareLocalFunction(new LocalFunctionDeclarationNode(), many, f.Diagnostics);
        _ = f.Local("one", access);

        var call = Assert.IsType<InvocationExpression>(f.Bind(
            BindingFragments.Identifier("Many"),
            new InvocationSuffixPostfixSuffixNode { Arguments = BindingFragments.Arguments(BindingFragments.Expression(BindingFragments.Identifier("one"))) }));

        Assert.Same(many, call.Method);
        Assert.Same(access, Assert.Single(call.Arguments).Type);
        Assert.False(ParamsCollection.IsHandedWhole(call.Arguments[0].Type));
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    private EnumType Access(bool isFlags)
    {
        var integer = f.Built.Type("Int32");
        var access = HandBuiltModel.Enum("Access", integer);
        access.Assembly = new MistAssembly("Probe", MistAssemblyKind.Ambient);
        access.IsFlags = isFlags;
        access.MembersList.Add(new EnumMember("Read", isDefault: false, HandBuiltModel.Literal(integer, 1)));
        f.Register(access);
        return access;
    }

    private ForEachStatement Bind(IMistType collection, string? written)
    {
        _ = f.Local("held", collection);
        var name = BindingFragments.Token("one");
        var source = BindingFragments.Expression(BindingFragments.Identifier("held"));
        var body = new BlockNode { Statements = [] };
        ForeachStatementNode loop = written is null
            ? new VarForeachForeachStatementNode { Name = name, Collection = source, Body = body }
            : new TypedForeachForeachStatementNode { Type = BindingFragments.TypeName(written), Name = name, Collection = source, Body = body };

        return Assert.IsType<ForEachStatement>(StatementBinder.BindStatement(new ForeachStatementStatementNode { ForeachStatement = loop }, f.Binding, f.Builder));
    }
}