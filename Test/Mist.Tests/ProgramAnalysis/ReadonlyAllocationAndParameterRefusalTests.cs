using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ReadonlyAllocationAndParameterRefusalTests
{
    private readonly HandBuiltModel model = new();
    private readonly ClassType strip = HandBuiltModel.Class("Strip");
    private readonly ClassType clock = HandBuiltModel.Class("Clock");
    private readonly ClassType integer;
    private readonly Field ticks;
    private readonly Field inner;
    private readonly Property count;
    private readonly Method mutableSlice;
    private readonly Method readonlySlice;

    public ReadonlyAllocationAndParameterRefusalTests()
    {
        integer = model.Type("Int32");
        ticks = new Field("Ticks", integer, default, new MemberModifiers { IsStatic = true }) { DeclaringType = clock };
        clock.FieldsList.Add(ticks);
        inner = new Field("Inner", strip, default, default) { DeclaringType = strip };
        strip.FieldsList.Add(inner);
        count = new Property("Count", integer, new MemberModifiers { IsReadonly = true })
        {
            Getter = new PropertyAccessor { IsAuto = true },
            DeclaringType = strip,
        };
        strip.PropertiesList.Add(count);
        mutableSlice = Slice(new MemberModifiers(), HandBuiltModel.Block(Tick(), new ReturnStatement(HandBuiltModel.Literal(integer, 1L), integer)));
        readonlySlice = Slice(new MemberModifiers { IsReadonly = true }, HandBuiltModel.Block(new ReturnStatement(HandBuiltModel.Literal(integer, 1L), integer)));
    }

    [Theory]
    [InlineData(ParameterKind.Readonly, false, "MIST0253: Cannot call 'Slice' on readonly parameter 's': it is not readonly.")]
    [InlineData(ParameterKind.Readonly, true, "MIST0253: Cannot call 'Slice' on 's.Inner', reached through readonly parameter 's': it is not readonly.")]
    [InlineData(ParameterKind.ReadonlyRef, false, "MIST0253: Cannot call 'Slice' on readonly parameter 's': it is not readonly.")]
    public void ASliceOfAReadonlyParameterThroughAMutableSliceIsRefusedAtTheSliceNamingTheReceiver(ParameterKind kind, bool throughInner, string expected)
    {
        var finding = Assert.Single(AnalyzeSlice(kind, mutableSlice, throughInner, readonlyMember: false));

        Assert.Equal(expected, $"{finding.Number.Value}: {finding.Message}");
        Assert.Equal(38, finding.Position().Start.Column);
    }

    [Theory]
    [InlineData(ParameterKind.Plain, false)]
    [InlineData(ParameterKind.ReadonlyRef, true)]
    [InlineData(ParameterKind.Readonly, true)]
    public void ASliceTheReadonlyParameterRuleDoesNotOwnIsAdmitted(ParameterKind kind, bool sliceIsReadonly)
    {
        Assert.Empty(AnalyzeSlice(kind, sliceIsReadonly ? readonlySlice : mutableSlice, throughInner: false, readonlyMember: false));
    }

    [Fact]
    public void InAReadonlyMemberAMutableSliceNamesTheReadonlyParameterOnce()
    {
        var finding = Assert.Single(AnalyzeSlice(ParameterKind.Readonly, mutableSlice, throughInner: false, readonlyMember: true));

        Assert.Equal("MIST0253: Cannot call 'Slice' on readonly parameter 's': it is not readonly.", $"{finding.Number.Value}: {finding.Message}");
    }

    [Theory]
    [InlineData(false, "MIST0260: Cannot allocate 'Cell' from readonly method 'Make': its constructor is not readonly.")]
    [InlineData(true, "MIST0260: Cannot allocate 'Cell' from readonly block in method 'Make': its constructor is not readonly.")]
    public void AnAllocationThroughAMutableConstructorIsRefusedAtTheNewNamingTheTypeAndTheScope(bool inBlock, string expected)
    {
        var finding = Assert.Single(AnalyzeMake(Allocation(mutableConstructor: true), readonlyMember: !inBlock, inBlock));

        Assert.Equal(expected, $"{finding.Number.Value}: {finding.Message}");
        Assert.Equal(38, finding.Position().Start.Column);
    }

    [Fact]
    public void ADefaultOfADefaultConstrainedTypeParameterIsRefusedAtTheDefaultNamingTheTypeAndTheScope()
    {
        var finding = Assert.Single(AnalyzeDefault(readonlyMember: true));

        Assert.Equal("MIST0260: Cannot allocate 'T' from readonly method 'Make': its constructor is not readonly.", $"{finding.Number.Value}: {finding.Message}");
        Assert.Equal(38, finding.Position().Start.Column);
    }

    [Fact]
    public void ADefaultTheTypeArgumentDoesNotChooseIsAdmittedInAReadonlyMember()
    {
        Assert.Empty(AnalyzeMake(new DefaultExpression(HandBuiltModel.Node(37), integer), readonlyMember: true, inBlock: false));
        Assert.Empty(AnalyzeDefault(readonlyMember: true, constraint: null));
        Assert.Empty(AnalyzeDefault(readonlyMember: true, constraint: TypeParameterConstraintKind.Struct));
    }

    [Fact]
    public void AnAllocationThroughAConstructorInferredReadonlyIsAdmitted()
    {
        Assert.Empty(AnalyzeMake(Allocation(mutableConstructor: false), readonlyMember: true, inBlock: false));
    }

    [Fact]
    public void OutsideAReadonlyContextAMutableAllocationAndAConstrainedDefaultAreAdmitted()
    {
        Assert.Empty(AnalyzeMake(Allocation(mutableConstructor: true), readonlyMember: false, inBlock: false));
        Assert.Empty(AnalyzeDefault(readonlyMember: false));
    }

    public enum ParameterKind
    {
        Plain,
        Readonly,
        ReadonlyRef,
    }

    private Method Slice(MemberModifiers modifiers, Block body)
    {
        var slice = new Method("Slice", integer, [new Parameter("start", integer), new Parameter("length", integer)], modifiers)
        {
            Body = body,
            DeclaringType = strip,
        };
        strip.MethodsList.Add(slice);
        return slice;
    }

    private IReadOnlyList<Diagnostic> AnalyzeSlice(ParameterKind kind, Method slice, bool throughInner, bool readonlyMember)
    {
        var isRef = kind == ParameterKind.ReadonlyRef;
        var modifier = new ParameterModifier(kind != ParameterKind.Plain, isRef, OwnershipKind.Unrestricted, isRef ? ByRefDirection.In : ByRefDirection.None);
        var s = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("s", strip) { IsRef = isRef, Parameter = new Parameter("s", strip, modifier) });
        Expression receiver = throughInner
            ? new MemberAccessExpression(HandBuiltModel.Node(), s, inner.Name, strip, member: new FieldResult(inner, strip, []))
            : s;
        var range = new RangeExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(integer, 0L), HandBuiltModel.Literal(integer, 1L), model.Type("Range"));
        var sliced = new IndexExpression(HandBuiltModel.Node(37), receiver, range, integer) { Slice = new CountedSlice(count, null, slice) };
        var body = HandBuiltModel.Block(new ReturnStatement(sliced, integer));
        var cut = new Method("Cut", integer, [], new MemberModifiers { IsReadonly = readonlyMember, IsStatic = true })
        {
            Body = body,
            DeclaringType = strip,
        };

        return model.Analyze(new ReadonlyAnalyzer(), body, owner: strip, member: cut);
    }

    private NewExpression Allocation(bool mutableConstructor)
    {
        var cell = HandBuiltModel.Class("Cell");
        var value = new Field("Value", integer, default, default) { DeclaringType = cell };
        cell.FieldsList.Add(value);
        var body = mutableConstructor
            ? HandBuiltModel.Block(Tick())
            : HandBuiltModel.Block(new ExpressionStatement(new AssignmentExpression(
                HandBuiltModel.Node(), new FieldReferenceExpression(HandBuiltModel.Node(), value), HandBuiltModel.Literal(integer, 1L), integer)));
        var constructor = new Constructor("Cell", cell, [], default) { Body = body, DeclaringType = cell };
        cell.ConstructorsList.Add(constructor);
        return new NewExpression(HandBuiltModel.Node(37), cell, [], constructor, [], []);
    }

    private IReadOnlyList<Diagnostic> AnalyzeDefault(bool readonlyMember, TypeParameterConstraintKind? constraint = TypeParameterConstraintKind.Default)
    {
        var parameter = new TypeParameter("T", 0, strip.Scope, strip);
        if(constraint is { } kind)
        {
            parameter.ConstraintsList.Add(new KeywordConstraint(kind));
        }

        var made = new LocalVariable("made", parameter);
        return AnalyzeMake(new DefaultExpression(HandBuiltModel.Node(37), parameter), readonlyMember, inBlock: false, made, parameter);
    }

    private IReadOnlyList<Diagnostic> AnalyzeMake(Expression made, bool readonlyMember, bool inBlock, LocalVariable? local = null, TypeParameter? typeParameter = null)
    {
        Statement statement = new LocalDeclarationStatement(local ?? new LocalVariable("made", made.Type), made);
        if(inBlock)
        {
            var guarded = HandBuiltModel.Block(statement);
            guarded.IsReadonly = true;
            statement = guarded;
        }

        var body = HandBuiltModel.Block(statement);
        var make = new Method("Make", integer, [], new MemberModifiers { IsReadonly = readonlyMember, IsStatic = true })
        {
            Body = body,
            DeclaringType = strip,
        };
        if(typeParameter is not null)
        {
            make.TypeParametersList.Add(typeParameter);
        }

        return model.Analyze(new ReadonlyAnalyzer(), body, owner: strip, member: make);
    }

    private ExpressionStatement Tick()
    {
        var target = new MemberAccessExpression(
            HandBuiltModel.Node(), new TypeReferenceExpression(HandBuiltModel.Node(), clock), ticks.Name, integer, member: new FieldResult(ticks, clock, []));
        return new ExpressionStatement(new AssignmentExpression(HandBuiltModel.Node(), target, HandBuiltModel.Literal(integer, 1L), integer));
    }
}