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
        _ = fixture.CloseWith(discipline);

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

    [Theory]
    [InlineData(SubstructuralDiscipline.Linear, false)]
    [InlineData(SubstructuralDiscipline.Affine, false)]
    [InlineData(SubstructuralDiscipline.Linear, true)]
    [InlineData(SubstructuralDiscipline.Affine, true)]
    public void AClassClosingExposesAnArrayInsideAnOpenGenericMember(SubstructuralDiscipline discipline, bool callMember)
    {
        var fixture = new ArrayBody(onMethod: false, literal: true);
        var unrelated = DeclarationFragments.Parameter(fixture.Method, fixture.Method.Scope, "U");
        unrelated.DeclaringMethod = fixture.Method;
        var argument = fixture.CloseWith(discipline);
        if(callMember)
        {
            var receiver = fixture.Built.Interner.GetOrCreateConstructedType(fixture.Owner, [argument]);
            var closing = TypeSubstitution.ForReceiver(receiver).Extend(TypeSubstitution.ForMethod(fixture.Method, [fixture.Int]));
            fixture.Built.Model.ConstructorConstraintClosures.RecordMethod(fixture.Method, [fixture.Int], closing, HandBuiltModel.Node(70));
        }

        Assert.Equal(61, Assert.Single(fixture.Diagnostics()).Position().Start.Column);
    }

    [Fact]
    public void SeparateClassClosingsCanExposeTheSameArrayInAnOpenGenericMember()
    {
        var fixture = new ArrayBody(onMethod: false, literal: true);
        _ = DeclarationFragments.Parameter(fixture.Owner, fixture.Owner.Scope, "Unused");
        var unrelated = DeclarationFragments.Parameter(fixture.Method, fixture.Method.Scope, "U");
        unrelated.DeclaringMethod = fixture.Method;
        var argument = HandBuiltModel.Struct("Token");
        argument.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear };
        var registry = fixture.Built.Model.ConstructorConstraintClosures;
        registry.RecordType(fixture.Owner, [argument, fixture.Int], HandBuiltModel.Node(60));
        registry.RecordType(fixture.Owner, [argument, fixture.Built.Type("String")], HandBuiltModel.Node(70));

        Assert.Equal([61, 71], fixture.Diagnostics().Select(diagnostic => diagnostic.Position().Start.Column));
    }

    [Fact]
    public void AnOpenMemberCanForwardAnElementFromItsClosedClass()
    {
        var fixture = new ArrayBody(onMethod: true, literal: true);
        var owner = HandBuiltModel.Class("Forwarder<>");
        var element = DeclarationFragments.Parameter(owner, owner.Scope, "T");
        var forward = DeclarationFragments.Method(owner, "Forward", fixture.Int);
        var unrelated = DeclarationFragments.Parameter(forward, forward.Scope, "U");
        unrelated.DeclaringMethod = forward;
        var argument = HandBuiltModel.Struct("Token");
        argument.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear };
        var receiver = fixture.Built.Interner.GetOrCreateConstructedType(owner, [argument]);
        var registry = fixture.Built.Model.ConstructorConstraintClosures;
        registry.RecordMethod(fixture.Method, [element], TypeSubstitution.ForMethod(fixture.Method, [element]), HandBuiltModel.Node(30), forward.Scope);
        registry.RecordType(owner, [argument], HandBuiltModel.Node(60));
        var closing = TypeSubstitution.ForReceiver(receiver).Extend(TypeSubstitution.ForMethod(forward, [fixture.Int]));
        registry.RecordMethod(forward, [fixture.Int], closing, HandBuiltModel.Node(70));

        Assert.Equal(61, Assert.Single(fixture.Diagnostics()).Position().Start.Column);
    }

    [Theory]
    [InlineData(SubstructuralDiscipline.Linear, false)]
    [InlineData(SubstructuralDiscipline.Affine, false)]
    [InlineData(SubstructuralDiscipline.Linear, true)]
    [InlineData(SubstructuralDiscipline.Affine, true)]
    public void APartiallyClosedTypeReferenceCanExposeAnArray(SubstructuralDiscipline discipline, bool callMember)
    {
        var fixture = new ArrayBody(onMethod: false, literal: true);
        _ = DeclarationFragments.Parameter(fixture.Owner, fixture.Owner.Scope, "Unrelated");
        var owner = HandBuiltModel.Class("Forwarder<>");
        var element = DeclarationFragments.Parameter(owner, owner.Scope, "T");
        var forward = DeclarationFragments.Method(owner, "Forward", fixture.Int);
        var unrelated = DeclarationFragments.Parameter(forward, forward.Scope, "U");
        unrelated.DeclaringMethod = forward;
        var argument = HandBuiltModel.Struct("Token");
        argument.Modifiers = new MemberModifiers { Discipline = discipline };
        var registry = fixture.Built.Model.ConstructorConstraintClosures;
        registry.RecordType(fixture.Owner, [element, unrelated], HandBuiltModel.Node(30), boundIn: forward.Scope);
        registry.RecordType(owner, [argument], HandBuiltModel.Node(60));
        if(callMember)
        {
            var receiver = fixture.Built.Interner.GetOrCreateConstructedType(owner, [argument]);
            var closing = TypeSubstitution.ForReceiver(receiver).Extend(TypeSubstitution.ForMethod(forward, [fixture.Int]));
            registry.RecordMethod(forward, [fixture.Int], closing, HandBuiltModel.Node(70));
        }

        Assert.Equal(61, Assert.Single(fixture.Diagnostics()).Position().Start.Column);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void SeparateReceiverClosingsCanExposeTheSameForwardedArray(bool openMember, bool reverse)
    {
        var fixture = new ArrayBody(onMethod: true, literal: true);
        var owner = HandBuiltModel.Class("Forwarder<,>");
        var element = DeclarationFragments.Parameter(owner, owner.Scope, "T");
        _ = DeclarationFragments.Parameter(owner, owner.Scope, "Unrelated");
        var forward = DeclarationFragments.Method(owner, "Forward", fixture.Int);
        if(openMember)
        {
            var unrelated = DeclarationFragments.Parameter(forward, forward.Scope, "U");
            unrelated.DeclaringMethod = forward;
        }

        var argument = HandBuiltModel.Struct("Token");
        argument.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear };
        var registry = fixture.Built.Model.ConstructorConstraintClosures;
        registry.RecordMethod(fixture.Method, [element], TypeSubstitution.ForMethod(fixture.Method, [element]), HandBuiltModel.Node(30), forward.Scope);
        var text = fixture.Built.Type("String");
        var first = reverse ? text : fixture.Int;
        var second = reverse ? fixture.Int : text;
        registry.RecordType(owner, [argument, first], HandBuiltModel.Node(60));
        registry.RecordType(owner, [argument, second], HandBuiltModel.Node(70));
        registry.RecordType(owner, [argument, first], HandBuiltModel.Node(80));

        Assert.Equal([61, 71], fixture.Diagnostics().Select(diagnostic => diagnostic.Position().Start.Column));
    }

    [Fact]
    public void IndependentDeclarationsAreJudgedWhenTheyCloseToTheSameArrayType()
    {
        var fixture = new ArrayBody(onMethod: true, literal: false);
        var other = DeclarationFragments.Method(fixture.Owner, "Other", fixture.Int);
        var parameter = DeclarationFragments.Parameter(other, other.Scope, "T");
        parameter.DeclaringMethod = other;
        var otherBody = fixture.CreateBody(other, parameter, literal: false, offset: 25);
        var argument = fixture.CloseWith(SubstructuralDiscipline.Linear);
        fixture.Built.Model.ConstructorConstraintClosures.RecordMethod(
            other, [argument], TypeSubstitution.ForMethod(other, [argument]), HandBuiltModel.Node(70));

        Assert.Equal([61, 71], fixture.Diagnostics(otherBody).Select(diagnostic => diagnostic.Position().Start.Column));
    }

    [Theory]
    [InlineData(false, 30, 60, 61)]
    [InlineData(true, 30, 60, 31)]
    [InlineData(true, 60, 30, 61)]
    public void AForwardedArrayIsJudgedWhereTheElementDisciplineFirstBecomesKnown(
        bool constrained, int innerSite, int outerSite, int expectedColumn)
    {
        var fixture = new ArrayBody(onMethod: true, literal: true);
        var outer = DeclarationFragments.Method(fixture.Owner, "Forward", fixture.Int);
        var forwarded = DeclarationFragments.Parameter(outer, outer.Scope, "U");
        forwarded.DeclaringMethod = outer;
        if(constrained)
        {
            forwarded.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Linear));
        }

        fixture.Built.Model.ConstructorConstraintClosures.RecordMethod(
            fixture.Method, [forwarded], TypeSubstitution.ForMethod(fixture.Method, [forwarded]), HandBuiltModel.Node(innerSite), outer.Scope);
        var argument = HandBuiltModel.Struct("Token");
        argument.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear };
        fixture.Built.Model.ConstructorConstraintClosures.RecordMethod(
            outer, [argument], TypeSubstitution.ForMethod(outer, [argument]), HandBuiltModel.Node(outerSite));

        Assert.Equal(expectedColumn, Assert.Single(fixture.Diagnostics()).Position().Start.Column);
    }

    [Theory]
    [InlineData(true, false, SubstructuralDiscipline.Linear)]
    [InlineData(true, true, SubstructuralDiscipline.Linear)]
    [InlineData(false, false, SubstructuralDiscipline.Affine)]
    [InlineData(false, true, SubstructuralDiscipline.Affine)]
    public void ConvergingArrayClosingsAreJudgedOnBothForwardingPaths(bool onMethod, bool reverse, SubstructuralDiscipline discipline)
    {
        var fixture = new ArrayBody(onMethod, literal: !onMethod);
        var host = HandBuiltModel.Class("Forwarder");
        var outer = DeclarationFragments.Method(host, "Forward", fixture.Int);
        var known = DeclarationFragments.Parameter(outer, outer.Scope, "Known");
        known.DeclaringMethod = outer;
        known.ConstraintsList.Add(new KeywordConstraint(discipline == SubstructuralDiscipline.Linear
            ? TypeParameterConstraintKind.Linear : TypeParameterConstraintKind.Affine));
        var pending = DeclarationFragments.Parameter(outer, outer.Scope, "Pending");
        pending.DeclaringMethod = outer;

        var registry = fixture.Built.Model.ConstructorConstraintClosures;
        recordForwarding(reverse ? pending : known, 30);
        recordForwarding(reverse ? known : pending, 40);
        var argument = HandBuiltModel.Struct("Token");
        argument.Modifiers = new MemberModifiers { Discipline = discipline };
        registry.RecordMethod(outer, [argument, argument], TypeSubstitution.ForMethod(outer, [argument, argument]), HandBuiltModel.Node(60));

        Assert.Equal([reverse ? 41 : 31, 61], fixture.Diagnostics().Select(diagnostic => diagnostic.Position().Start.Column));

        void recordForwarding(TypeParameter parameter, int offset)
        {
            var site = HandBuiltModel.Node(offset);
            if(onMethod)
            {
                registry.RecordMethod(fixture.Method, [parameter], TypeSubstitution.ForMethod(fixture.Method, [parameter]), site, outer.Scope);
            }
            else
            {
                registry.RecordType(fixture.Owner, [parameter], site, boundIn: outer.Scope);
            }
        }
    }

    [Theory]
    [InlineData(SubstructuralDiscipline.Linear, 0, false)]
    [InlineData(SubstructuralDiscipline.Linear, 1, false)]
    [InlineData(SubstructuralDiscipline.Linear, 3, false)]
    [InlineData(SubstructuralDiscipline.Affine, 3, false)]
    [InlineData(SubstructuralDiscipline.Linear, 0, true)]
    [InlineData(SubstructuralDiscipline.Linear, 3, true)]
    public void RecursiveArrayForwardingKeepsRotatingWhenTheClosedElementsAreEqual(
        SubstructuralDiscipline discipline, int growingArguments, bool allConstrained)
    {
        var fixture = new ArrayBody(onMethod: true, literal: discipline == SubstructuralDiscipline.Linear);
        var rotate = DeclarationFragments.Method(fixture.Owner, "Rotate", fixture.Int);
        var first = parameter(rotate, "A");
        var second = parameter(rotate, "B");
        var third = parameter(rotate, "C");
        var wrap = HandBuiltModel.Class("Wrap<>");
        _ = DeclarationFragments.Parameter(wrap, wrap.Scope, "Value");
        var extra = Enumerable.Range(0, growingArguments).Select(index => parameter(rotate, $"Extra{index}")).ToArray();
        var stopGrowth = fixture.Built.Type("String");
        IMistType[] growth = extra switch
        {
            [] => [],
            [var recurring] => [wrapped(recurring)],
            _ => [.. extra.Skip(1).Select(wrapped), stopGrowth],
        };
        var outer = DeclarationFragments.Method(fixture.Owner, "Forward", fixture.Int);
        var knownFirst = parameter(outer, "KnownFirst");
        var knownSecond = parameter(outer, "KnownSecond");
        var constraint = discipline == SubstructuralDiscipline.Linear ? TypeParameterConstraintKind.Linear : TypeParameterConstraintKind.Affine;
        knownFirst.ConstraintsList.Add(new KeywordConstraint(constraint));
        knownSecond.ConstraintsList.Add(new KeywordConstraint(constraint));
        var last = parameter(outer, "Last");
        if(allConstrained)
        {
            last.ConstraintsList.Add(new KeywordConstraint(constraint));
        }

        var argument = HandBuiltModel.Struct("Token");
        argument.Modifiers = new MemberModifiers { Discipline = discipline };

        record(fixture.Method, [first], 25, rotate);
        record(rotate, [second, third, first, .. growth], 30, rotate);
        record(rotate, [knownFirst, knownSecond, last, .. extra.Select(_ => fixture.Int)], 50, outer);
        record(outer, [argument, argument, argument], 60);

        Assert.Equal([51, 51, allConstrained ? 51 : 61], fixture.Diagnostics().Select(diagnostic => diagnostic.Position().Start.Column));

        IMistType wrapped(TypeParameter next)
        {
            return fixture.Built.Interner.GetOrCreateConstructedType(wrap, [next]);
        }

        static TypeParameter parameter(Method method, string name)
        {
            var parameter = DeclarationFragments.Parameter(method, method.Scope, name);
            parameter.DeclaringMethod = method;
            return parameter;
        }

        void record(Method target, IReadOnlyList<IMistType> arguments, int offset, Method? caller = null)
        {
            fixture.Built.Model.ConstructorConstraintClosures.RecordMethod(
                target, arguments, TypeSubstitution.ForMethod(target, arguments), HandBuiltModel.Node(offset), caller?.Scope);
        }
    }

    [Fact]
    public void ATypeForwardedThroughItsOwnGenericArgumentKeepsTheFirstExposure()
    {
        var fixture = new ArrayBody(onMethod: false, literal: true);
        var holder = HandBuiltModel.Class("Holder<>");
        var slot = DeclarationFragments.Parameter(holder, holder.Scope, "Slot");
        var read = DeclarationFragments.Method(holder, "Read", fixture.Int);
        var body = new SourceRoot(HandBuiltModel.Block(new ExpressionStatement(HandBuiltModel.Literal(slot))), holder, MistAssembly.Synthetic, read);
        var self = fixture.Built.Interner.GetOrCreateConstructedType(fixture.Owner, [Assert.Single(fixture.Owner.TypeParametersList)]);

        var outer = DeclarationFragments.Method(HandBuiltModel.Class("Forwarder"), "Forward", fixture.Int);
        var known = DeclarationFragments.Parameter(outer, outer.Scope, "Known");
        known.DeclaringMethod = outer;
        known.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Linear));
        var argument = HandBuiltModel.Struct("Token");
        argument.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear };

        var registry = fixture.Built.Model.ConstructorConstraintClosures;
        registry.RecordType(holder, [self], HandBuiltModel.Node(25), boundIn: fixture.Owner.Scope);
        registry.RecordType(fixture.Owner, [known], HandBuiltModel.Node(30), boundIn: outer.Scope);
        registry.RecordMethod(outer, [argument], TypeSubstitution.ForMethod(outer, [argument]), HandBuiltModel.Node(60));

        Assert.Equal(31, Assert.Single(fixture.Diagnostics(body)).Position().Start.Column);
    }

    [Fact]
    public void ARefStructClosingRetainsTheRefStructRefusal()
    {
        var fixture = new ArrayBody(onMethod: true, literal: true);
        _ = fixture.CloseWith(SubstructuralDiscipline.Linear, isRef: true);

        Assert.Empty(fixture.Diagnostics());
        var diagnostic = Assert.Single(fixture.Built.Analyze(new RefStructPositionAnalyzer(), [fixture.Root]));
        Assert.Equal("MIST0244", diagnostic.Number.Value);
        Assert.Equal(61, diagnostic.Position().Start.Column);
    }

    private sealed class ArrayBody
    {
        private readonly ClassType array;
        private readonly TypeParameter parameter;

        public ArrayBody(bool onMethod, bool literal)
        {
            Owner = HandBuiltModel.Class(onMethod ? "Host" : "Host<>");
            Method = DeclarationFragments.Method(Owner, "Make", Int);
            parameter = onMethod
                ? DeclarationFragments.Parameter(Method, Method.Scope, "T")
                : DeclarationFragments.Parameter(Owner, Owner.Scope, "T");
            parameter.DeclaringMethod = onMethod ? Method : null;

            array = Built.Type("Array<,>");
            _ = DeclarationFragments.Parameter(array, array.Scope, "Element");
            _ = DeclarationFragments.Parameter(array, array.Scope, "Length");
            Root = CreateBody(Method, parameter, literal, offset: 20);
        }

        public HandBuiltModel Built { get; } = new();

        public IMistType Int => Built.Type("Int32");

        public ClassType Owner { get; }

        public Method Method { get; }

        public SourceRoot Root { get; }

        public SourceRoot CreateBody(Method method, TypeParameter element, bool literal, int offset)
        {
            var type = Built.Interner.GetOrCreateConstructedType(array, [element, Built.Interner.GetOrCreateUnknownValue(Int)]);
            var at = HandBuiltModel.Node(offset);
            Expression expression = literal
                ? new ArrayLiteralExpression(at, element, [HandBuiltModel.Literal(element)], type)
                : new ArrayCreationExpression(at, element, HandBuiltModel.Literal(Int, 1), type);
            return new SourceRoot(HandBuiltModel.Block(new ExpressionStatement(expression)), Owner, MistAssembly.Synthetic, method);
        }

        public StructType CloseWith(SubstructuralDiscipline discipline, bool isRef = false)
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

            return argument;
        }

        public List<Diagnostic> Diagnostics(params SourceRoot[] otherBodies)
        {
            return [.. Built.Analyze(new OwnedTypeArgumentAnalyzer(), [Root, .. otherBodies]).Where(diagnostic => diagnostic.Number.Value == "MIST0458")];
        }
    }
}