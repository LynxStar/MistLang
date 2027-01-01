using Mist.Backends.CSharpTranspiler.Emitter.Storage;
using Mist.Backends.CSharpTranspiler.Emitter.Tree;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend.Emitter.Tree;

[Trait("Tier", "1")]
public sealed class ValueDisplayTests
{
    [Fact]
    public void TheDisplayedArityAndArgumentsExcludeRuntimeValues()
    {
        var grid = HandBuiltModel.Struct("Grid<,>");
        var number = new HandBuiltModel().Type("Int32");
        grid.TypeParametersList.Add(new TypeParameter("T", 0, grid.Scope, grid));
        grid.TypeParametersList.Add(new TypeParameter("N", 1, grid.Scope, grid) { IsDependent = true, Domain = number });
        var closing = new ConstructedType(grid, [number, new UnknownValueType(number)]);
        var represented = new CsNamed("System", "Int32");

        var display = TreeBuilder.ClosingText(closing, type => type == number ? represented : throw new InvalidOperationException());

        Assert.True(display is CsBinary
        {
            Kind: CsBinaryKind.Add,
            Left: CsBinary { Kind: CsBinaryKind.Add, Left: CsLiteral { Value: "Probe.Grid`1[" }, Right: CsTypeOf { Type: var argument } },
            Right: CsLiteral { Value: "]" },
        } && argument == represented);
    }

    [Fact]
    public void InvariantFormattingRestoresTheCallersCultureEvenOnFailure()
    {
        var format = new CsReturn(new CsLiteral("result", new CsNamed("System", "String")));

        var body = TreeBuilder.InvariantBody(format);

        var saved = Assert.IsType<CsDeclarationStatement>(body.Statements[0]);
        Assert.Equal("CurrentCulture", Assert.IsType<CsMember>(saved.Initial).Name);
        var scope = Assert.IsType<CsTry>(body.Statements[1]);
        var change = Assert.IsType<CsAssign>(scope.Body.Statements[0]);
        Assert.Equal(saved.Initial, change.Target);
        Assert.Equal("InvariantCulture", Assert.IsType<CsMember>(change.Value).Name);
        Assert.Same(format, scope.Body.Statements[1]);
        Assert.Equal(new CsAssign(change.Target, new CsVariable(saved.Local)), Assert.Single(scope.Finally.Statements));
    }
}