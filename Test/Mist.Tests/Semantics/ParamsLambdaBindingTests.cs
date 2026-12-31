using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class ParamsLambdaBindingTests
{
    [Theory]
    [InlineData("Reader r = Ops.Pick(() => { Clock.Ticks = 1; return 1; }, () => 1);")]
    [InlineData("Reader r = Ops.Pick(() => 1, () => 2);")]
    public void ALambdaPassedThroughAParamsParameter_IsBoundAgainstTheElementType(string statement)
    {
        var fragments = new AllocationBindingFragments().Binding;
        var integer = fragments.Built.Type("Int32");
        var clock = HandBuiltModel.Class("Clock");
        clock.FieldsList.Add(new Field("Ticks", integer, OwnershipKind.Unrestricted, DeclarationFragments.Public with { IsStatic = true })
        {
            DeclaringType = clock,
        });
        fragments.Register(clock);

        var reader = fragments.Built.Interner.GetOrCreateFunctionType([], integer, isPure: true);
        var alias = ParsedSyntax.Parse("type Reader = pure func<int>;", MistParser.WithPositions.ParseTypeAliasDeclaration);
        fragments.Register(new TypeAlias("Reader", "Probe", fragments.Types, null, alias) { AliasedType = reader });
        var array = fragments.Built.Type("Array<,>");
        var interner = fragments.Built.Interner;
        var length = interner.GetOrCreateUnknownValue(array.TypeParametersList[1].Domain!);
        var readers = interner.GetOrCreateConstructedType(array, [reader, length]);
        var ops = HandBuiltModel.Class("Ops");
        ops.MethodsList.Add(new Method("Pick", reader, [new Parameter("rs", readers) { IsFlattened = true }],
            DeclarationFragments.Public with { IsStatic = true })
        {
            DeclaringType = ops,
        });
        fragments.Register(ops);

        var declaration = Assert.IsType<LocalDeclarationStatement>(fragments.BindStatement(statement));
        var call = Assert.IsType<InvocationExpression>(Unwrapped(declaration.Initializer!));

        Assert.Equal(2, call.Arguments.Count);
        Assert.All(call.Arguments, argument => Assert.True(Unwrapped(argument) is LambdaExpression { Type: IFunctionType { IsPure: true } }));
    }

    private static Expression Unwrapped(Expression expression)
    {
        return expression is ImplicitConversionExpression { Operator: null } conversion ? Unwrapped(conversion.Operand) : expression;
    }
}