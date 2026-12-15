using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// What <see cref="ReadonlyInference"/> infers for an unmarked member whose operations run another
/// type's static initializers: the purity design's <c>TypeInitializer</c> counts a type's static
/// initializers as one member that reading a static field runs, and that any use runs once the type
/// declares a static constructor; readonly-contexts Requirement 10.8 then judges it by its status.
/// A member of the type itself has already run that constructor for its own instantiation.
/// </summary>
[Trait("Tier", "2")]
public sealed class ReadonlyInferenceStaticInitializerTests
{
    private readonly HandBuiltModel model = new();
    private readonly ClassType integer;
    private readonly ClassType reader = HandBuiltModel.Class("Reader");
    private readonly ClassType noisy = HandBuiltModel.Class("Noisy");
    private readonly Field hits;

    public ReadonlyInferenceStaticInitializerTests()
    {
        integer = model.Type("Int32");
        var ledger = HandBuiltModel.Class("Ledger");
        hits = new Field("Hits", integer, default, new MemberModifiers { IsStatic = true }) { DeclaringType = ledger };
        ledger.FieldsList.Add(hits);
    }

    [Theory]
    [InlineData("other-type", true, false)]
    [InlineData("other-type", false, true)]
    [InlineData("own-type", true, false)]
    public void ReadingAStaticFieldRunsItsTypesStaticInitializers(string caller, bool writingInitializer, bool expected)
    {
        var seed = Seeded(writingInitializer);
        Expression read = caller == "own-type"
            ? new FieldReferenceExpression(HandBuiltModel.Node(), seed)
            : new MemberAccessExpression(HandBuiltModel.Node(), Named(noisy), seed.Name, integer, member: new FieldResult(seed, noisy, []));

        Assert.Equal(expected, new ReadonlyInference().IsReadonly(Look(caller == "own-type" ? noisy : reader, read)));
    }

    [Theory]
    [InlineData("other-type", "plain", false, true)]
    [InlineData("other-type", "plain", true, false)]
    [InlineData("own-type", "plain", true, true)]
    [InlineData("own-type", "same-instantiation", true, true)]
    [InlineData("own-type", "other-instantiation", true, false)]
    public void CallingAStaticMethodRunsTheInitializersOnlyOnceAStaticConstructorIsDeclared_ExceptFromTheSameInstantiation(
        string caller, string receiver, bool staticConstructor, bool expected)
    {
        _ = Seeded(writingInitializer: true);

        if(staticConstructor)
        {
            noisy.ConstructorsList.Add(new Constructor(noisy.Name, noisy, [], new MemberModifiers { IsStatic = true }) { Body = HandBuiltModel.Block(), DeclaringType = noisy });
        }

        IMistType named = noisy;

        if(receiver != "plain")
        {
            var parameter = new TypeParameter("T", 0, noisy.Scope, noisy);
            noisy.TypeParametersList.Add(parameter);
            named = model.Interner.GetOrCreateConstructedType(noisy, [receiver == "same-instantiation" ? parameter : integer]);
        }

        var peek = new Method("Peek", integer, [], new MemberModifiers { IsStatic = true, IsReadonly = true })
        {
            Body = HandBuiltModel.Block(new ReturnStatement(HandBuiltModel.Literal(integer, 1L), integer)),
            DeclaringType = noisy,
        };
        noisy.MethodsList.Add(peek);
        var call = new InvocationExpression(HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), Named(named), peek.Name, integer), [], integer, peek, []);

        Assert.Equal(expected, new ReadonlyInference().IsReadonly(Look(caller == "own-type" ? noisy : reader, call)));
    }

    private Field Seeded(bool writingInitializer)
    {
        Expression initializer = writingInitializer
            ? new AssignmentExpression(
                HandBuiltModel.Node(),
                new MemberAccessExpression(HandBuiltModel.Node(), Named(hits.DeclaringType!), hits.Name, integer, member: new FieldResult(hits, hits.DeclaringType!, [])),
                HandBuiltModel.Literal(integer, 1L),
                integer)
            : HandBuiltModel.Literal(integer, 1L);
        var seed = new Field("Seed", integer, default, new MemberModifiers { IsStatic = true }) { Initializer = initializer, DeclaringType = noisy };
        noisy.FieldsList.Add(seed);
        return seed;
    }

    private Method Look(ClassType owner, Expression used)
    {
        var look = new Method("Look", integer, [], default)
        {
            Body = HandBuiltModel.Block(new LocalDeclarationStatement(new LocalVariable("seen", used.Type), used)),
            DeclaringType = owner,
        };
        owner.MethodsList.Add(look);
        return look;
    }

    private static TypeReferenceExpression Named(IMistType type)
    {
        return new TypeReferenceExpression(HandBuiltModel.Node(), type);
    }
}