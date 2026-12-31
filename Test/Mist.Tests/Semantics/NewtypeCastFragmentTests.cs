using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class NewtypeCastFragmentTests
{
    [Theory]
    [InlineData("Actor entersAMutableClassByCast = (Actor)entity;", "Probe.Actor", "Probe.Entity")]
    [InlineData("Entity leavesAMutableClassByCast = (Entity)actor;", "Probe.Entity", "Probe.Actor")]
    [InlineData("Crated<int> entersAMutableGenericClassByCast = (Crated<int>)new Crate<int>(1);", "Probe.Crated<Int32>", "Probe.Crate<Int32>")]
    [InlineData("Crate<int> leavesAMutableGenericClassByCast = (Crate<int>)new Crated<int>(1);", "Probe.Crate<Int32>", "Probe.Crated<Int32>")]
    public void ACastBetweenAMutableClassAndItsNewtype_SelectsTheDerivedCopy(string statement, string result, string parameter)
    {
        var fragments = new BindingFragments();
        fragments.Built.Type("Int32").Modifiers = DeclarationFragments.Public with { IsReadonly = true, IsIntrinsic = true, IsOwned = true };
        var entity = fragments.BuildClass("Entity", "public class Entity { public int Id; public Entity(int id) { this.Id = id; } }");
        var crate = fragments.BuildClass("Crate<>", "public class Crate<T> { public T Item; public Crate(T item) { this.Item = item; } }");
        var actor = NewtypeFragments.Clone(fragments, "type Actor = new Entity;");
        var crated = NewtypeFragments.Clone(fragments, "type Crated<C> = new Crate<C>;");
        CloneSynthesis.Run([entity, actor, crate, crated], fragments.Built.Model);
        NewtypeConversions.SynthesizeDerived(actor, fragments.Built.Interner);
        NewtypeConversions.SynthesizeDerived(crated, fragments.Built.Interner);
        _ = fragments.Local("entity", entity);
        _ = fragments.Local("actor", actor);

        var cast = Assert.IsType<CastExpression>(NewtypeFragments.BindLocal(fragments, statement).Initializer);

        Assert.True(cast.Operator is { CopiesClone: true, CopiesDerivedClone: true });
        Assert.Equal(result, cast.Type.FullyQualifiedName);
        Assert.Equal(parameter, cast.ParameterType?.FullyQualifiedName);
        if(statement.Contains("new ", StringComparison.Ordinal))
        {
            _ = Assert.IsType<NewExpression>(cast.Operand);
        }
        else
        {
            _ = Assert.IsType<LocalReferenceExpression>(cast.Operand);
        }
    }

    [Fact]
    public void ACloneOfACloneLeaves_AsItsImmediateSourceFreelyAndForTheRootThroughOneRecordedCopy()
    {
        var fragments = AgainFamily();
        var toSource = NewtypeFragments.BindLocal(fragments, "Kept<int> toTheSource = again;");
        Assert.IsNotType<ImplicitConversionExpression>(toSource.Initializer);

        var toRoot = NewtypeFragments.BindLocal(fragments, "Held<int> toTheRoot = again;");
        var conversion = Assert.IsType<ImplicitConversionExpression>(toRoot.Initializer);

        Assert.True(conversion.Operator?.CopiesClone);
        Assert.Equal("Probe.Kept<Int32>", conversion.Type.FullyQualifiedName);
    }

    [Fact]
    public void ACastIntoACloneOfAClone_CallsItsConversionFromItsImmediateSourceAtThatInstance()
    {
        var fragments = AgainFamily();
        var declaration = NewtypeFragments.BindLocal(fragments, "var entered = (Again<int>)kept;");
        var cast = Assert.IsType<CastExpression>(declaration.Initializer);

        Assert.True(cast.Operator?.CopiesClone);
        Assert.Equal("Probe.Kept<Int32>", cast.ParameterType?.FullyQualifiedName);
        Assert.Equal("Probe.Again<Int32>", cast.Type.FullyQualifiedName);
    }

    [Theory]
    [InlineData("IPriced intoAnAbstractOnlyTheSourceConformsTo = cash;")]
    [InlineData("IPriced? intoAnOptionalAbstract = cash;")]
    public void ALeaveIntoAnAbstractOnlyTheSourceConformsTo_IsRecordedAsTheCopyItCalls(string statement)
    {
        var fragments = new BindingFragments();
        var priced = new AbstractType("IPriced", "Probe", fragments.Types, null, null);
        fragments.Register(priced);
        var money = HandBuiltModel.Class("Money");
        money.Modifiers = DeclarationFragments.Public with { IsReadonly = true };
        money.ConformancesList.Add(new ConformanceDeclaration(money, priced, "Probe", [], [], HandBuiltModel.Node()));
        var cash = NewtypeFragments.Copy(HandBuiltModel.Class("Cash"), money, money, fragments.Built.Interner);
        fragments.Register(money);
        fragments.Register(cash);
        _ = fragments.Local("cash", cash);

        var declaration = NewtypeFragments.BindLocal(fragments, statement);
        var conversion = Assert.IsType<ImplicitConversionExpression>(declaration.Initializer);

        Assert.True(conversion.Operator?.CopiesClone);
        Assert.Equal("Probe.Money", conversion.Type.FullyQualifiedName);
    }

    private static BindingFragments AgainFamily()
    {
        var fragments = new BindingFragments();
        _ = fragments.BuildClass("Held<>", "public readonly class Held<T> { public T Item { get; } public Held(T item) { this.Item = item; } }");
        var again = NewtypeFragments.Clone(fragments, "type Again<A> = new Kept<A>;", "type Kept<K> = new Held<K>;");
        var kept = Assert.IsType<ClassType>(fragments.Built.Model.TypesByFQN["Probe.Kept<>"]);
        NewtypeConversions.Synthesize(kept, fragments.Built.Interner);
        NewtypeConversions.Synthesize(again, fragments.Built.Interner);
        var integer = fragments.Built.Type("Int32");
        _ = fragments.Local("kept", fragments.Built.Interner.GetOrCreateConstructedType(kept, [integer]));
        _ = fragments.Local("again", fragments.Built.Interner.GetOrCreateConstructedType(again, [integer]));
        return fragments;
    }
}