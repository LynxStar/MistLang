using System.Reflection;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class CompoundUpdateDecisionTests
{
    private readonly BindingFragments f = new();

    [Fact]
    public void TheDecisionsComeFromTheSelectedAssembly()
    {
        var expected = typeof(CompoundUpdateDecisionTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;

        Assert.Equal(expected, typeof(WriteTargets).Assembly.GetName().Name);
        Assert.Equal(expected, typeof(CompoundUpdates).Assembly.GetName().Name);
    }

    [Theory]
    [InlineData("SByte", true)]
    [InlineData("Byte", true)]
    [InlineData("Int16", true)]
    [InlineData("UInt16", true)]
    [InlineData("Int32", true)]
    [InlineData("UInt32", true)]
    [InlineData("Int64", true)]
    [InlineData("UInt64", true)]
    [InlineData("Single", true)]
    [InlineData("Double", true)]
    [InlineData("Char", false)]
    [InlineData("Decimal", false)]
    [InlineData("String", false)]
    [InlineData("Boolean", false)]
    [InlineData("unknown", false)]
    [InlineData("error", true)]
    [InlineData("parameter", true)]
    [InlineData("refined", true)]
    public void OnlyTheIncrementFamiliesAreAdmitted(string name, bool admitted)
    {
        IMistType type = name switch
        {
            "unknown" => UnknownType.Instance,
            "error" => ErrorType.Instance,
            "parameter" => new TypeParameter("T", 0, new Scope(null), null),
            "refined" => HandBuiltModel.Refined(f.Built.Type("Int32"), "Positive"),
            _ => f.Built.Type(name),
        };

        Assert.Equal(admitted, CompoundAssignmentBinder.Increments(type));
    }

    [Theory]
    [InlineData("SByte", typeof(sbyte))]
    [InlineData("Byte", typeof(byte))]
    [InlineData("Int16", typeof(short))]
    [InlineData("UInt16", typeof(ushort))]
    [InlineData("Int32", typeof(int))]
    [InlineData("UInt32", typeof(uint))]
    [InlineData("Int64", typeof(long))]
    [InlineData("UInt64", typeof(ulong))]
    [InlineData("Double", null)]
    public void OwnOneKeepsTheBoxedPrimitiveAndSyntax(string name, Type? primitive)
    {
        var type = f.Built.Type(name);
        var node = HandBuiltModel.Node();
        var one = CompoundAssignmentBinder.OwnOne(node, type);

        if(primitive is null)
        {
            Assert.Null(one);
            return;
        }

        Assert.NotNull(one);
        Assert.Same(node, one.Node);
        Assert.Same(type, one.Type);
        Assert.Equal(primitive, one.Value!.GetType());
        Assert.Equal(1L, Convert.ToInt64(one.Value, System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public void ARefinedTargetsOneUsesItsUnderlyingType()
    {
        var underlying = f.Built.Type("Byte");
        var refined = HandBuiltModel.Refined(underlying, "Small");

        var one = CompoundAssignmentBinder.OwnOne(HandBuiltModel.Node(), refined);

        Assert.NotNull(one);
        Assert.Same(underlying, one.Type);
    }

    [Fact]
    public void ARejectedTargetStopsBeforeTheValueAndOperator()
    {
        var target = ParsedSyntax.Expression("x").AsAssignment().Target;
        var site = Site();
        site.RejectedTypeArguments = true;

        Assert.Same(site.Target, CompoundUpdates.Bind(target, "+=", site));
        Assert.Equal(["target"], site.Calls);
        Assert.Same(AssignmentTargets.AccessNodeOf(target), site.Access);
    }

    [Fact]
    public void TheValueUsesTheDeclaredStorageBeforeTheNarrowedReadIsDispatched()
    {
        var integer = f.Built.Type("Int32");
        var optional = f.Built.Interner.GetOrCreateUnionType([integer, f.Built.Type("Void")]);
        var local = new LocalVariable("x", optional) { IsFailed = true };
        var read = new LocalReferenceExpression(HandBuiltModel.Node(), local, integer);
        var site = Site(read);

        var result = Assert.IsType<CompoundAssignmentExpression>(CompoundUpdates.Bind(ParsedSyntax.Expression("x").AsAssignment().Target, "+=", site));

        Assert.Equal(["target", "value", "+", "binary", "project"], site.Calls);
        Assert.Same(optional, site.ValueTarget);
        Assert.False(site.ValueFailed);
        Assert.Same(read, result.TargetRead);
        var slot = Assert.IsType<LocalReferenceExpression>(result.Target);
        Assert.Same(local, slot.Local);
        Assert.Same(read.Node, slot.Node);
        Assert.False(slot.IsNarrowed);
        Assert.Same(optional, result.Type);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFailedTargetKeepsItsContextualStorageTypeForTheValue(bool failedAccess)
    {
        var integer = f.Built.Type("Int32");
        Expression target = failedAccess
            ? new ErrorExpression(HandBuiltModel.Node()) { FailedStorageType = integer }
            : new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("x", integer) { TypeIsFailed = true });
        var site = Site(target);

        _ = CompoundUpdates.Bind(ParsedSyntax.Expression("x").AsAssignment().Target, "+=", site);

        Assert.Same(integer, site.ValueTarget);
        Assert.True(site.ValueFailed);
    }

    [Fact]
    public void AHelperProjectionKeepsTheNarrowedReadBesideTheDeclaredSlot()
    {
        var integer = f.Built.Type("Int32");
        var optional = f.Built.Interner.GetOrCreateUnionType([integer, f.Built.Type("Void")]);
        var local = new LocalVariable("x", optional);
        var read = new LocalReferenceExpression(HandBuiltModel.Node(), local, integer);
        var site = Site(read);
        site.Operation = new InvocationExpression(HandBuiltModel.Node(), read, [read, site.Value], integer, null, null);

        var result = Assert.IsType<CompoundAssignmentExpression>(CompoundUpdates.Make(read, BinaryOperatorKind.Modulo, site.Value, site));

        Assert.Same(read, result.TargetRead);
        Assert.Same(optional, result.Target.Type);
        Assert.NotSame(read, result.Target);
    }

    [Theory]
    [InlineData("binary", false)]
    [InlineData("helper", true)]
    [InlineData("helper", false)]
    [InlineData("one argument", true)]
    [InlineData("three arguments", true)]
    [InlineData("fallback", true)]
    public void ProjectionKeepsOnlyTheMetadataOfItsSelectedResultPath(string shape, bool guarded)
    {
        var site = Site();
        var type = f.Built.Type("Int64");
        var converted = HandBuiltModel.Literal(type, 2L);
        var selected = new Operator(OperatorKind.Plus, type, [], new MemberModifiers());
        var closing = TypeSubstitution.ForParameters([new TypeParameter("T", 0, new Scope(null), null)], [type]);
        IReadOnlyList<IMistType> parameters = [site.Target.Type, type];
        IReadOnlyList<ClosedOperator> tied = [new ClosedOperator(selected, type, closing, parameters, type)];
        Expression operation = shape switch
        {
            "binary" => new BinaryExpression(HandBuiltModel.Node(), site.Target, BinaryOperatorKind.Add, converted, type)
            {
                Operator = selected,
                OperatorClosing = closing,
                ParameterTypes = parameters,
                AmbiguousOperators = tied,
            },
            "helper" => new InvocationExpression(HandBuiltModel.Node(), site.Target, [site.Target, converted], type, null, null),
            "one argument" => new InvocationExpression(HandBuiltModel.Node(), site.Target, [converted], type, null, null),
            "three arguments" => new InvocationExpression(HandBuiltModel.Node(), site.Target, [site.Target, converted, converted], type, null, null),
            _ => new DefaultExpression(HandBuiltModel.Node(), type),
        };
        site.Operation = operation;
        site.GuardsRemainder = guarded;

        var result = Assert.IsType<CompoundAssignmentExpression>(CompoundUpdates.Make(site.Target, BinaryOperatorKind.Modulo, site.Value, site));

        Assert.Same(site.Target, result.Target);
        Assert.Same(site.Target, result.TargetRead);
        Assert.Same(shape is "binary" or "helper" ? converted : site.Value, result.Value);
        Assert.Same(type, result.ResultType);
        Assert.Equal(shape == "helper" && guarded, result.GuardsRemainder);
        Assert.Same(shape == "binary" ? selected : null, result.Operator);
        Assert.Same(shape == "binary" ? closing : TypeSubstitution.Empty, result.OperatorClosing);
        Assert.Same(shape == "binary" ? parameters : null, result.ParameterTypes);
        if(shape == "binary")
        {
            Assert.Same(tied, result.AmbiguousOperators);
        }
        else
        {
            Assert.Empty(result.AmbiguousOperators);
        }
    }

    [Theory]
    [InlineData("Int32", "++", 1, false)]
    [InlineData("Double", "--", 2, true)]
    [InlineData("String", "++", 2, true)]
    public void IncrementPlansItsOneBeforeAdmissionAndPreservesItsForm(string name, string lexeme, int formValue, bool fallback)
    {
        var form = (IncrementForm)formValue;
        var site = Site(HandBuiltModel.Literal(f.Built.Type(name), 4L), form);

        var result = Assert.IsType<CompoundAssignmentExpression>(CompoundUpdates.Increment(site.Target, lexeme, site));

        Assert.Equal(form, result.IncrementForm);
        Assert.Equal(lexeme == "++" ? BinaryOperatorKind.Add : BinaryOperatorKind.Subtract, result.OperatorKind);
        Assert.Equal(fallback, site.Calls.Contains("fallback"));
        Assert.Equal(name != "String", site.Calls.Contains("binary"));
        Assert.Same(name == "String" ? ErrorType.Instance : site.Operation.Type, result.ResultType);
    }

    [Fact]
    public void ARefusedIncrementUsesTheDeclaredSlotForItsTypeAndRead()
    {
        var text = f.Built.Type("String");
        var optional = f.Built.Interner.GetOrCreateUnionType([text, f.Built.Type("Void")]);
        var local = new LocalVariable("x", optional);
        var read = new LocalReferenceExpression(HandBuiltModel.Node(), local, text);
        var site = Site(read);

        var result = Assert.IsType<CompoundAssignmentExpression>(CompoundUpdates.Increment(read, "++", site));

        Assert.Same(optional, result.Type);
        Assert.Same(result.Target, result.TargetRead);
    }

    private RecordingSite Site(Expression? target = null, IncrementForm form = IncrementForm.None)
    {
        return new RecordingSite(f, target ?? HandBuiltModel.Literal(f.Built.Type("Int32"), 0L), form);
    }

    private sealed class RecordingSite(BindingFragments f, Expression target, IncrementForm form) : ICompoundUpdateSite
    {
        public List<string> Calls { get; } = [];
        public Expression Target { get; } = target;
        public Expression Value { get; } = HandBuiltModel.Literal(f.Built.Type("Int32"), 1L);
        public Expression Operation { get; set; } = target;
        public object? Access { get; private set; }
        public IMistType? ValueTarget { get; private set; }
        public bool ValueFailed { get; private set; }
        public ICompoundUpdateFacts Facts => CompoundUpdateFacts.Instance;
        public IAssignmentSyntaxFacts Syntax => AssignmentSyntaxFacts.Instance;
        public IAssignmentTargetFacts Targets => AssignmentTargetFacts.Instance;
        public IMistType ErrorType => ProgramModel.Model.Types.ErrorType.Instance;
        public bool RejectedTypeArguments { get; set; }
        public bool GuardsRemainder { get; set; }

        public IFailureValue BindTarget(object? access)
        {
            Calls.Add("target");
            Access = access;
            return Target;
        }

        public IFailureValue BindValue(IMistType type, bool failed)
        {
            Calls.Add("value");
            ValueTarget = type;
            ValueFailed = failed;
            return Value;
        }

        public BinaryOperatorKind MapOperator(string lexeme)
        {
            Calls.Add(lexeme);
            return OperatorBinder.MapOperator(lexeme);
        }

        public object? BoxOne(IMistType type)
        {
            Calls.Add("box");
            return new CompoundLiteralSite(Target.Node).BoxOne(type);
        }

        public IFailureValue Literal(object value, IMistType type)
        {
            Calls.Add("literal");
            return new LiteralExpression(Target.Node, value, type);
        }

        public IFailureValue FallbackOne()
        {
            Calls.Add("fallback");
            return Value;
        }

        public IFailureValue Binary(IFailureValue read, BinaryOperatorKind op, IFailureValue value)
        {
            Calls.Add("binary");
            Assert.Same(Target, read);
            return Operation;
        }

        public IFailureValue Project(IFailureValue slot, IFailureValue? read, BinaryOperatorKind op,
            IFailureValue value, IMistType resultType, IFailureValue? binary, bool guarded)
        {
            Calls.Add("project");
            return new CompoundUpdateSite(Target.Node, f.Binding, f.Builder, form, null, null)
                .Project(slot, read, op, value, resultType, binary, guarded);
        }
    }
}