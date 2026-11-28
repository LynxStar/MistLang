using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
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

    private MemberAccessExpression Read()
    {
        var id = new Field("Id", f.Int32, OwnershipKind.Unrestricted, default) { DeclaringType = f.Token };
        return new MemberAccessExpression(HandBuiltModel.Node(), f.New(1), "Id", f.Int32, member: new FieldResult(id, f.Token, []));
    }
}