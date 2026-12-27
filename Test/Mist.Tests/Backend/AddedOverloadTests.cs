using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class AddedOverloadTests
{
    private readonly DeclarationFragments fragment = new();
    private readonly AbstractType contract;
    private readonly AbstractType promised;
    private readonly AbstractType stronger;
    private readonly Method slot;

    public AddedOverloadTests()
    {
        promised = fragment.Abstract("IPromised");
        stronger = fragment.Abstract("IStronger");
        contract = fragment.Abstract("IDef");
        slot = QualifiedFixture.Default(contract, "F", Integer);
        Constrain(slot, contract, promised);
    }

    private MistType Integer => fragment.Built.Type("Int32");

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AMemberRequiringMoreThanAnInheritedDefault_IsNotItsAnswer(bool structure)
    {
        var type = Derived(structure, stronger);

        Assert.Null(ConformanceAnswers.Method(CloneDerivation.Empty, slot, TypeSubstitution.Empty, [.. ConformanceAnalyzer.Fillers(type)], mappings: null, interner: null, type));
        Assert.Empty(fragment.Run(new ConformanceAnalyzer()));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AMemberRequiringNoMoreThanAnInheritedDefault_AnswersIt(bool structure)
    {
        var type = Derived(structure, promised);

        Assert.NotNull(ConformanceAnswers.Method(CloneDerivation.Empty, slot, TypeSubstitution.Empty, [.. ConformanceAnalyzer.Fillers(type)], mappings: null, interner: null, type));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ATypeListingTheAbstractItself_HasTheMemberJudgedAsItsAnswer(bool structure)
    {
        var type = Derived(structure, stronger);
        type.BaseAbstractTypes.Add(contract);

        Assert.Equal("MIST0185", Assert.Single(fragment.Run(new ConformanceAnalyzer())).Number.Value);
    }

    [Fact]
    public void AStructAddingTheOverload_AnswersItsBasesDefaultWithTheDefault()
    {
        var type = Derived(structure: true, stronger);

        var answer = Assert.Single(DefaultMemberDuplication.For(type, type.MethodsList), entry => entry.AnswersClosing);

        Assert.Same(slot, answer.Method);
        Assert.Contains("IDef.F<T>(T v)", Emit(type), StringComparison.Ordinal);
    }

    [Fact]
    public void AClassListingTheAbstractAgainForAnotherDefault_KeepsTheDefaultTheOverloadStandsBeside()
    {
        _ = QualifiedFixture.Default(contract, "Other", Integer);
        var type = (ClassType)Derived(structure: false, stronger);
        Assert.Empty(InheritedDefaultConformances.ReimplementedBy(type));
        _ = DeclarationFragments.Method(type, "Other", Integer);

        var relisted = InheritedDefaultConformances.ReimplementedBy(type).ToList();
        var kept = Assert.Single(DefaultMemberDuplication.Reimplemented(type, relisted));

        Assert.Equal((slot, true), (kept.Method, kept.Explicit));
        Assert.Contains("IDef.F<T>(T v)", Emit(type), StringComparison.Ordinal);
    }

    private static string Emit(ConcreteType type)
    {
        var writer = new CSharpWriter();
        TypeEmitter.EmitTypeBody(type, new ConstraintClosureMap(), new VariadicUseRegistry(), writer, new DiagnosticBag());
        return writer.ToString();
    }

    private static void Constrain(Method method, MemberType owner, AbstractType required)
    {
        var parameter = DeclarationFragments.Parameter(method, owner.Scope, "T");
        parameter.ConstraintsList.Add(new TypeConstraint(required));
        method.ParametersList.Add(new Parameter("v", parameter));
    }

    private ConcreteType Derived(bool structure, AbstractType required)
    {
        ConcreteType root = structure ? fragment.Struct("Root") : fragment.Class("Root");
        root.BaseAbstractTypes.Add(contract);
        ConcreteType type = structure ? fragment.Struct("Leaf") : fragment.Class("Leaf");
        type.BaseType = root;
        Constrain(DeclarationFragments.Method(type, "F", Integer), type, required);
        return type;
    }
}