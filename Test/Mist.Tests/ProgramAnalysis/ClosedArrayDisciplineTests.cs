using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ClosedArrayDisciplineTests
{
    [Theory]
    [InlineData(false, false, SubstructuralDiscipline.Linear)]
    [InlineData(false, false, SubstructuralDiscipline.Affine)]
    [InlineData(false, true, SubstructuralDiscipline.Linear)]
    [InlineData(false, true, SubstructuralDiscipline.Affine)]
    [InlineData(true, false, SubstructuralDiscipline.Linear)]
    [InlineData(true, false, SubstructuralDiscipline.Affine)]
    [InlineData(true, true, SubstructuralDiscipline.Linear)]
    [InlineData(true, true, SubstructuralDiscipline.Affine)]
    [InlineData(true, true, SubstructuralDiscipline.None)]
    [InlineData(false, false, SubstructuralDiscipline.Relevant)]
    public void AnArrayIsJudgedWithTheTypeThatClosesItsGenericBody(bool onMethod, bool literal, SubstructuralDiscipline discipline)
    {
        var fixture = new ArrayBody(onMethod, literal);
        fixture.CloseWith(discipline);

        var diagnostics = fixture.Diagnostics();
        if(discipline is SubstructuralDiscipline.Linear or SubstructuralDiscipline.Affine)
        {
            Assert.Equal(61, Assert.Single(diagnostics).Position().Start.Column);
        }
        else
        {
            Assert.Empty(diagnostics);
        }
    }

    [Fact]
    public void AnOpenCallForwardingItsParameterIsJudgedAtTheOuterClosing()
    {
        var fixture = new ArrayBody(onMethod: true, literal: true);
        var outer = DeclarationFragments.Method(fixture.Owner, "Forward", fixture.Int);
        var forwarded = DeclarationFragments.Parameter(outer, outer.Scope, "U");
        forwarded.DeclaringMethod = outer;
        fixture.Built.Model.ConstructorConstraintClosures.RecordMethod(
            fixture.Method, [forwarded], TypeSubstitution.ForMethod(fixture.Method, [forwarded]), HandBuiltModel.Node(30), outer.Scope);
        var argument = HandBuiltModel.Struct("Token");
        argument.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Affine };
        fixture.Built.Model.ConstructorConstraintClosures.RecordMethod(
            outer, [argument], TypeSubstitution.ForMethod(outer, [argument]), HandBuiltModel.Node(60));

        Assert.Equal(61, Assert.Single(fixture.Diagnostics()).Position().Start.Column);
    }

    [Fact]
    public void ARefStructClosingRetainsTheRefStructRefusal()
    {
        var fixture = new ArrayBody(onMethod: true, literal: true);
        fixture.CloseWith(SubstructuralDiscipline.Linear, isRef: true);

        Assert.Empty(fixture.Diagnostics());
        var diagnostic = Assert.Single(fixture.Built.Analyze(new RefStructPositionAnalyzer(), [fixture.Root]));
        Assert.Equal("MIST0244", diagnostic.Number.Value);
        Assert.Equal(61, diagnostic.Position().Start.Column);
    }

    private sealed class ArrayBody
    {
        private readonly TypeParameter parameter;

        public ArrayBody(bool onMethod, bool literal)
        {
            Owner = HandBuiltModel.Class(onMethod ? "Host" : "Host<>");
            Method = DeclarationFragments.Method(Owner, "Make", Int);
            parameter = onMethod
                ? DeclarationFragments.Parameter(Method, Method.Scope, "T")
                : DeclarationFragments.Parameter(Owner, Owner.Scope, "T");
            parameter.DeclaringMethod = onMethod ? Method : null;

            var array = Built.Type("Array<,>");
            _ = DeclarationFragments.Parameter(array, array.Scope, "Element");
            _ = DeclarationFragments.Parameter(array, array.Scope, "Length");
            var type = Built.Interner.GetOrCreateConstructedType(array, [parameter, Built.Interner.GetOrCreateUnknownValue(Int)]);
            var at = HandBuiltModel.Node(20);
            Expression expression = literal
                ? new ArrayLiteralExpression(at, parameter, [HandBuiltModel.Literal(parameter)], type)
                : new ArrayCreationExpression(at, parameter, HandBuiltModel.Literal(Int, 1), type);
            Root = new SourceRoot(HandBuiltModel.Block(new ExpressionStatement(expression)), Owner, MistAssembly.Synthetic, Method);
        }

        public HandBuiltModel Built { get; } = new();

        public IMistType Int => Built.Type("Int32");

        public ClassType Owner { get; }

        public Method Method { get; }

        public SourceRoot Root { get; }

        public void CloseWith(SubstructuralDiscipline discipline, bool isRef = false)
        {
            var argument = HandBuiltModel.Struct("Token");
            argument.Modifiers = new MemberModifiers { Discipline = discipline, IsRef = isRef };
            var registry = Built.Model.ConstructorConstraintClosures;
            var at = HandBuiltModel.Node(60);
            if(parameter.DeclaringMethod is not null)
            {
                registry.RecordMethod(Method, [argument], TypeSubstitution.ForMethod(Method, [argument]), at);
            }
            else
            {
                registry.RecordType(Owner, [argument], at);
            }
        }

        public List<Diagnostic> Diagnostics()
        {
            return [.. Built.Analyze(new OwnedTypeArgumentAnalyzer(), [Root]).Where(diagnostic => diagnostic.Number.Value == "MIST0458")];
        }
    }
}