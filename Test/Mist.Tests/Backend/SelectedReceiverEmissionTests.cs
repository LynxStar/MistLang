using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using Mist.Tests.ProgramAnalysis;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

/// <summary>
/// A member that may write its receiver runs on the storage of the struct a selection chose
/// (ownership-v3 Requirements 7.2, 7.9 and 7.10).
/// </summary>
[Trait("Tier", "2")]
public sealed class SelectedReceiverEmissionTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData("linear type parameter")]
    [InlineData("linear struct")]
    public void AMemberOfATemporaryRunsWhereTheTemporaryIsStored(string shape)
    {
        var made = Fresh(LendingConventionTests.Type(shape));
        using var lifetime = LifetimeLowering.Enter(LifetimePlan.Empty);
        LifetimeLowering.AdoptLent(made, "held", "owed");

        Assert.Matches(@"^return MistOwnership\.Lent\(ref held, new \w+\(\), ref owed\)\.Add\(7\);$", Emit(Add(made, Seven)));
    }

    private LiteralExpression Seven => HandBuiltModel.Literal(f.Int32, 7L);

    private InvocationExpression Add(Expression receiver, Expression argument)
    {
        var add = new Method("Add", f.Int32, [new Parameter("n", argument.Type)], default) { DeclaringType = receiver.Type as MemberType };
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), receiver, add.Name, f.Int32);
        return new InvocationExpression(HandBuiltModel.Node(), callee, [argument], f.Int32, add, [argument.Type]);
    }

    private static string Emit(Expression value)
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        BodyEmitter.ResetTemporaries();
        BodyEmitter.EmitSequenced(value, "return ", writer, diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString().ReplaceLineEndings("\n").Trim();
    }
}