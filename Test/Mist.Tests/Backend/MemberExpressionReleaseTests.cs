using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Model;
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

    public static TheoryData<string, string, bool> Hosts()
    {
        var rows = new TheoryData<string, string, bool>();
        foreach(var host in new[] { "an instance field initializer", "a static field initializer", "an automatic property initializer", "a static automatic property initializer",
            "a constructor-initializer argument", "a default-block entry", "an expression-bodied getter" })
        {
            foreach(var discipline in new[] { "linear", "relevant" })
            {
                rows.Add(host, discipline, false);
                rows.Add(host, discipline, true);
            }
        }

        return rows;
    }

    [Theory]
    [MemberData(nameof(Hosts))]
    public void EveryHostOfABodilessExpressionReleasesWhatItMakesToRead(string host, string discipline, bool inLambda)
    {
        var made = discipline == "linear" ? f.Token : f.Shared;
        Expression value = inLambda
            ? new LambdaExpression(HandBuiltModel.Node(), [], Read(made), null, false, f.Model.Interner.GetOrCreateFunctionType([], f.Int32))
            : Read(made);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        BodyEmitter.ResetTemporaries();

        Hosted(host, value, writer, diagnostics);

        Assert.Equal(1, writer.ToString().Split(".Drop();").Length - 1);
    }

    private static void Hosted(string host, Expression value, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var owner = HandBuiltModel.Class("Host");
        switch(host)
        {
            case "an instance field initializer" or "a static field initializer":
                var field = new Field("F", value.Type, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = host.StartsWith("a static", StringComparison.Ordinal) })
                {
                    DeclaringType = owner,
                    Initializer = value,
                };
                FieldEmitter.Emit(field, inReadonlyType: false, writer, diagnostics);
                break;
            case "an automatic property initializer" or "a static automatic property initializer":
                var property = new Property("P", value.Type, new MemberModifiers { IsStatic = host.StartsWith("a static", StringComparison.Ordinal) })
                {
                    DeclaringType = owner,
                    Getter = new PropertyAccessor { IsAuto = true },
                    Initializer = value,
                };
                PropertyEmitter.Emit(property, emitReadonly: false, readonlyGetter: false, writer, diagnostics);
                break;
            case "a constructor-initializer argument":
                var target = new Constructor("Host", owner, [new Parameter("v", value.Type)], default) { DeclaringType = owner, Body = HandBuiltModel.Block() };
                var chaining = new Constructor("Host", owner, [], default)
                {
                    DeclaringType = owner,
                    ChainKind = ConstructorChainKind.This,
                    ChainedConstructor = target,
                    ChainParameterTypes = [value.Type],
                    Body = HandBuiltModel.Block(),
                };
                chaining.ChainArgumentsList.Add(value);
                ConstructorEmitter.Emit(chaining, owner, writer, diagnostics);
                break;
            case "a default-block entry":
                owner.FieldsList.Add(new Field("F", value.Type, OwnershipKind.Unrestricted, default) { DeclaringType = owner });
                owner.DefaultBlock = new DefaultBlock([new DefaultValueEntry("F", value)], new DefaultBlockDeclarationNode());
                var anyEmitted = false;
                DefaultEmitter.Emit(owner, writer, diagnostics, ref anyEmitted);
                break;
            default:
                AccessorEmitter.Emit(new PropertyAccessor { ExpressionBody = value }, isSetter: false, isReadonly: false, writer, diagnostics, value.Type);
                break;
        }
    }

    private MemberAccessExpression Read(ClassType? type = null)
    {
        var made = type ?? f.Token;
        var id = new Field("Id", f.Int32, OwnershipKind.Unrestricted, default) { DeclaringType = made };
        return new MemberAccessExpression(HandBuiltModel.Node(), f.New(1, made), "Id", f.Int32, member: new FieldResult(id, made, []));
    }
}