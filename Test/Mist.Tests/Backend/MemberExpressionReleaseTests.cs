using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// A value with no statement of its own -- an initializer, an expression body, a chained argument -- releases a linear value
/// it makes only to read, once it has been evaluated.
/// </summary>
[Trait("Tier", "2")]
public sealed class MemberExpressionReleaseTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void AnInitializerThatReadsAFreshLinearValueReleasesIt(bool reads, int drops)
    {
        Expression value = reads ? Read() : HandBuiltModel.Literal(f.Int32, 1);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        BodyEmitter.ResetTemporaries();

        var hosted = StatementHost.Emit(value, "__InitializeF", f.Int32, [], writer, diagnostics);
        StatementHost.EmitMethods(hosted is null ? [] : [hosted], writer, diagnostics);

        Assert.Equal(reads, hosted is not null);
        Assert.Equal(drops, writer.ToString().Split(".Drop();").Length - 1);
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void AnExpressionBodiedGetterThatReadsAFreshLinearValueReleasesIt(bool reads, int drops)
    {
        var getter = new PropertyAccessor { ExpressionBody = reads ? Read() : HandBuiltModel.Literal(f.Int32, 1) };
        var writer = new CSharpWriter();
        BodyEmitter.ResetTemporaries();

        AccessorEmitter.Emit(getter, isSetter: false, isReadonly: false, writer, new DiagnosticBag(), f.Int32);

        Assert.Equal(drops, writer.ToString().Split(".Drop();").Length - 1);
    }

    [Theory]
    [InlineData("an initializer", "linear")]
    [InlineData("an initializer", "relevant")]
    [InlineData("an expression-bodied getter", "linear")]
    [InlineData("an expression-bodied getter", "relevant")]
    public void ALambdaInAMemberLevelExpressionReleasesWhatItsBodyMakesToRead(string host, string discipline)
    {
        var made = discipline == "linear" ? f.Token : f.Shared;
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [], Read(made), null, false, f.Model.Interner.GetOrCreateFunctionType([], f.Int32));
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        BodyEmitter.ResetTemporaries();

        if(host == "an initializer")
        {
            Assert.Null(StatementHost.Emit(lambda, "__InitializeF", lambda.Type, [], writer, diagnostics));
        }
        else
        {
            AccessorEmitter.Emit(new PropertyAccessor { ExpressionBody = lambda }, isSetter: false, isReadonly: false, writer, diagnostics, lambda.Type);
        }

        Assert.Equal(1, writer.ToString().Split(".Drop();").Length - 1);
    }

    private MemberAccessExpression Read(ClassType? type = null)
    {
        var made = type ?? f.Token;
        var id = new Field("Id", f.Int32, OwnershipKind.Unrestricted, default) { DeclaringType = made };
        return new MemberAccessExpression(HandBuiltModel.Node(), f.New(1, made), "Id", f.Int32, member: new FieldResult(id, made, []));
    }
}