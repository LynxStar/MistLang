using System.Reflection;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.Tests.Helpers;
using Storm.Runtime;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class ExchangeBindingTests
{
    [Fact]
    public void OnlyTheSelectedAssemblySuppliesExchangeBinding()
    {
        var target = typeof(ExchangeBindingTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;
        var compiler = typeof(ExchangeBinder).Assembly;
        foreach(var type in new[] { typeof(ExchangeBinding), typeof(ExchangeOperand), typeof(IExchangeSteps) })
        {
            Assert.Equal(target, type.Assembly.GetName().Name);
            Assert.Equal(target == compiler.GetName().Name, compiler.GetType(type.FullName!) is not null);
        }
    }

    [Theory]
    [InlineData(true, "read declared")]
    [InlineData(false, "read declared value widen target admit convert displaced replace")]
    public void ReplacementStopsAtRejectedStorageOrUsesBothLoanTypes(bool rejected, string expected)
    {
        var steps = new Steps(rejected);
        var result = ExchangeBinding.Replace(steps.Node, steps.Source, steps.ValueNode, steps);

        Assert.Equal(expected, string.Join(' ', steps.Events));
        Assert.Same(rejected ? steps.Storage : steps.Displaced, result);
    }

    [Fact]
    public void FailedAnnotationStillTakesAndPublishesWithoutInspectingPriorFailure()
    {
        var steps = new Steps(false);
        var declaration = new TypedTakeDeclarationTakeDeclarationStatementNode
        {
            Name = BindingFragments.Token("_"),
            OwnershipSpecifier = new ReadonlyRefSpecifierOwnershipSpecifierNode(),
            Source = steps.Source,
            Type = new TypeReferenceNode(),
        };

        var result = ExchangeBinding.Declaration(declaration, steps);

        Assert.Same(declaration, result);
        Assert.Equal("resolve read declared absence take widen declare", string.Join(' ', steps.Events));
    }

    private sealed class Value(IMistType type) : IFailureValue
    {
        public IMistType Type { get; } = type;
    }

    private sealed class Steps(bool rejected) : IExchangeSteps
    {
        public List<string> Events { get; } = [];
        public SyntaxNode Node { get; } = HandBuiltModel.Node();
        public VoidCoalescingNode Source { get; } = new();
        public ExpressionNode ValueNode { get; } = new AssignmentFormExpressionNode();
        public IFailureValue Storage { get; } = new Value(HandBuiltModel.Class("Storage"));
        public IFailureValue Displaced { get; } = new Value(HandBuiltModel.Class("Displaced"));
        private readonly Value narrowed = new(HandBuiltModel.Class("Narrowed"));
        private readonly Value replacement = new(HandBuiltModel.Class("Replacement"));
        private readonly Value admitted = new(HandBuiltModel.Class("Admitted"));

        public ExchangeOperand ReadWrite(VoidCoalescingNode node)
        {
            Assert.Same(Source, node);
            Events.Add("read");
            return new ExchangeOperand(narrowed, rejected);
        }

        public bool IsNarrowed(IFailureValue operand)
        {
            return operand == narrowed;
        }

        public IFailureValue DeclaredRead(IFailureValue operand)
        {
            Events.Add("declared");
            return Storage;
        }

        public void WidenLocal(IFailureValue operand)
        {
            Assert.Same(Storage, operand);
            Events.Add("widen");
        }

        public IFailureValue BindValue(ExpressionNode node, IFailureValue slot)
        {
            Assert.Same(ValueNode, node);
            Assert.Same(Storage, slot);
            Events.Add("value");
            return replacement;
        }

        public IMistType ReplacementType(IFailureValue slot, IFailureValue value)
        {
            Assert.Same(Storage, slot);
            Assert.Same(replacement, value);
            Events.Add("target");
            return replacement.Type;
        }

        public IMistType? DisplacedType(IFailureValue slot)
        {
            Assert.Same(Storage, slot);
            Events.Add("displaced");
            return Displaced.Type;
        }

        public IFailureValue Admit(IFailureValue value, IMistType target)
        {
            Assert.Same(replacement, value);
            Assert.Same(replacement.Type, target);
            Events.Add("admit");
            return admitted;
        }

        public IFailureValue Convert(IFailureValue value, IMistType target)
        {
            Assert.Same(admitted, value);
            Assert.Same(replacement.Type, target);
            Events.Add("convert");
            return replacement;
        }

        public IFailureValue Replacement(SyntaxNode node, IFailureValue slot, IFailureValue value, IMistType result, bool isTake)
        {
            Assert.Same(isTake ? Source : Node, node);
            Assert.Same(Storage, slot);
            Assert.Same(isTake ? Storage.Type : Displaced.Type, result);
            Assert.Same(replacement, value);
            Events.Add(isTake ? "take" : "replace");
            return Displaced;
        }

        public bool ContainsVoid(IMistType subject)
        {
            return subject == Storage.Type;
        }

        public IFailureValue Absence(SyntaxNode node, IMistType subject)
        {
            Assert.Same(Source, node);
            Assert.Same(Storage.Type, subject);
            Events.Add("absence");
            return replacement;
        }

        public TypeResolution Resolve(TypeReferenceNode node)
        {
            Events.Add("resolve");
            return new TypeResolution(narrowed.Type, true);
        }

        public object Declare(SyntaxNode node, Token name, IMistType localType, bool isDiscard, bool isRef, bool isReadonly,
            OwnershipKind ownership, bool infersOwnership, bool isFailed, IFailureValue taken)
        {
            Assert.Same(narrowed.Type, localType);
            Assert.True(isDiscard);
            Assert.True(isRef);
            Assert.True(isReadonly);
            Assert.False(infersOwnership);
            Assert.True(isFailed);
            Assert.Same(Displaced, taken);
            Events.Add("declare");
            return node;
        }

        public bool Failed(IFailureValue value)
        {
            throw new NotSupportedException();
        }

        public IFailureValue DefaultValue(SyntaxNode node, IMistType subject)
        {
            throw new NotSupportedException();
        }

        public IMistType VoidType()
        {
            throw new NotSupportedException();
        }

        public object Swap(SyntaxNode node, IFailureValue left, IFailureValue right, IMistType result)
        {
            throw new NotSupportedException();
        }

        public object Assign(SyntaxNode node, IFailureValue target, IFailureValue value)
        {
            throw new NotSupportedException();
        }

        public object UnknownDeclaration(SyntaxNode node)
        {
            throw new NotSupportedException();
        }
    }
}