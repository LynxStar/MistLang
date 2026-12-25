using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class AbstractDefaultEmitterTests
{
    private readonly GenericDefaultShapes shapes = new();
    private readonly AbstractType maker = new("IMaker<>", "Probe", new Scope(null), null, null) { Modifiers = DeclarationFragments.Public };
    private readonly TypeParameter made;

    public AbstractDefaultEmitterTests()
    {
        made = new TypeParameter("T", 0, maker.Scope, maker);
        made.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Default));
        maker.TypeParametersList.Add(made);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnAbstractAsksForADefaultOnlyWhereItsOwnBodyReadsOne(bool reads)
    {
        Make(reads);
        var conformer = Conformer(shapes.Integer);

        Assert.Equal(reads ? "System.Func<T> __default_T { get; }" : "", Emit(maker).Trim());
        Assert.Equal(reads ? "System.Func<int> Probe.IMaker<int>.__default_T => () => default(int);" : "", Emit(conformer).Trim());
    }

    [Fact]
    public void AConformerAnswersWithTheDefaultOfItsOwnClosing()
    {
        Make(reads: true);

        Assert.Contains("__default_T => () => \"\";", Emit(Conformer(shapes.String)), StringComparison.Ordinal);
    }

    [Fact]
    public void AGenericConformerHandsOnTheDefaultItWasBuiltWith()
    {
        Make(reads: true);
        var conformer = shapes.Type("Maker");
        var own = GenericDefaultShapes.Parameter(conformer, "U", defaultConstrained: true);
        conformer.BaseAbstractTypes.Add(new ConstructedType(maker, [own]));

        Assert.Contains("System.Func<U> Probe.IMaker<U>.__default_T => __default_U;", Emit(conformer), StringComparison.Ordinal);
    }

    private void Make(bool reads)
    {
        Expression value = reads ? new DefaultExpression(HandBuiltModel.Node(), made) : new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("given", made));
        maker.MethodsList.Add(new Method("Make", made, [], DeclarationFragments.Public)
        {
            DeclaringType = maker,
            Body = HandBuiltModel.Block(new ReturnStatement(value, made)),
        });
    }

    private ConcreteType Conformer(IMistType closing)
    {
        var conformer = shapes.Type("Maker");
        conformer.BaseAbstractTypes.Add(new ConstructedType(maker, [closing]));
        return conformer;
    }

    private static string Emit(MemberType type)
    {
        var writer = new CSharpWriter();
        var anyEmitted = false;
        AbstractDefaultEmitter.Emit(type, writer, ref anyEmitted);
        return writer.ToString();
    }
}