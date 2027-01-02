using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

public sealed partial class ExplicitCastBindingTests
{
    private sealed class Value(IMistType type) : IFailureValue
    {
        public bool RejectTypeRead { get; set; }
        public IMistType Type => RejectTypeRead ? throw new InvalidOperationException("The selected result bypasses built-in typing.") : type;
    }

    private sealed class Candidate(IMistType parameter, IMistType result) : ICastCandidate
    {
        public ICastOperator Declared => throw new NotSupportedException();
        public IMistType Parameter { get; } = parameter;
        public IMistType Result { get; } = result;
    }

    private sealed class Steps : IExplicitCastSteps
    {
        public List<string> Events { get; } = [];
        public bool FlagsLiteral { get; init; }
        public bool HasFlagsTarget { get; init; }
        public bool RegexAdmitted { get; init; }
        public bool Tuple { get; init; }
        public bool Deferred { get; init; }
        public bool DirectTuple { get; init; }
        public bool Copy { get; init; }
        public bool Enum { get; init; }
        public bool Packed { get; init; }
        public bool Integral { get; init; }
        public ExplicitCastConversion Conversion { get; init; }
        public IReadOnlyList<ICastCandidate> Candidates { get; set; } = [];
        public IMistType? ExpectedContext { get; set; }
        public IMistType Target { get; } = HandBuiltModel.Class("Target");
        public IMistType FlagType { get; } = HandBuiltModel.Class("Flags");
        public IMistType Parameter { get; } = HandBuiltModel.Class("Parameter");
        public IMistType OperatorResult { get; } = HandBuiltModel.Class("OperatorResult");
        public IMistType Lifted { get; } = HandBuiltModel.Class("Lifted");
        public IFailureValue Operand { get; } = new Value(HandBuiltModel.Class("Operand"));
        public IFailureValue Settled { get; } = new Value(HandBuiltModel.Class("Settled"));
        public IFailureValue Converted { get; } = new Value(HandBuiltModel.Class("Converted"));
        public IFailureValue RegexValue { get; } = new Value(HandBuiltModel.Class("Regex"));
        public IFailureValue Published { get; } = new Value(HandBuiltModel.Class("Published"));
        public IFailureValue? PublishedOperand { get; private set; }
        public IMistType? ResultType { get; private set; }
        public IReadOnlyList<ICastCandidate>? PublishedCandidates { get; private set; }
        public int Resolutions { get; private set; }
        public bool FullTrials { get; private set; }

        public bool IsFlagsLiteral(PostfixNode written)
        {
            Events.Add("literal");
            return FlagsLiteral;
        }

        public IMistType Resolve(TypeReferenceNode written)
        {
            Events.Add("resolve");
            Resolutions++;
            return Target;
        }

        public IMistType? FlagsTarget(IMistType target)
        {
            Assert.Same(Target, target);
            Events.Add("flags");
            return HasFlagsTarget ? FlagType : null;
        }

        public TupleLiteralExpressionPrimaryNode? TupleOperand(UnaryNode written)
        {
            Events.Add("tupleOperand");
            return Tuple ? new TupleLiteralExpressionPrimaryNode() : null;
        }

        public IFailureValue BindTuple(TupleLiteralExpressionPrimaryNode written, IMistType? target)
        {
            Assert.Same(ExpectedContext, target);
            Events.Add("bindTuple");
            return Operand;
        }

        public IFailureValue BindUnary(UnaryNode written, IMistType? target)
        {
            Assert.Same(ExpectedContext, target);
            Events.Add("unary");
            return Operand;
        }

        public IFailureValue? Regex(IFailureValue operand, IMistType target)
        {
            Assert.Same(Operand, operand);
            Assert.Same(Target, target);
            Events.Add("regex");
            return RegexAdmitted ? RegexValue : null;
        }

        public bool IsTuple(IFailureValue operand)
        {
            Assert.Same(Operand, operand);
            Events.Add("tuple");
            return Tuple;
        }

        public bool IsDeferred(IFailureValue operand)
        {
            Assert.Same(Operand, operand);
            Events.Add("deferred");
            return Deferred;
        }

        public void DeferredTrials()
        {
            Events.Add("trials");
            FullTrials = true;
        }

        public void TaskTrials()
        {
            Events.Add("trials");
            FullTrials = false;
        }

        public bool TupleTarget(IFailureValue operand, IMistType target)
        {
            Assert.Same(Operand, operand);
            Assert.Same(Target, target);
            Events.Add("tupleTarget");
            return DirectTuple;
        }

        public IFailureValue SettleTuple(IFailureValue operand, IMistType? target)
        {
            Assert.Same(Operand, operand);
            Assert.Same(DirectTuple ? Target : null, target);
            Events.Add(target is null ? "settleNone" : "settleTarget");
            return Settled;
        }

        public IFailureValue SettleTupleValue(IFailureValue operand, IMistType target)
        {
            Assert.Same(Operand, operand);
            Assert.Same(Parameter, target);
            Events.Add("settleValue");
            return Settled;
        }

        public IFailureValue ConvertTuple(IFailureValue operand, IMistType target)
        {
            Assert.Same(Deferred ? Settled : Operand, operand);
            Assert.Same(Target, target);
            Events.Add("convertTuple");
            return Converted;
        }

        public IReadOnlyList<ICastCandidate> Best(IFailureValue operand, IMistType target)
        {
            Assert.Same(Operand, operand);
            Assert.Same(Target, target);
            Events.Add("best");
            return Candidates;
        }

        public void MarkCalled(ICastCandidate selected)
        {
            Assert.Same(Assert.Single(Candidates), selected);
            Events.Add("called");
        }

        public void RecordClosing(ICastCandidate selected, CastExpressionUnaryNode node)
        {
            Assert.Same(Assert.Single(Candidates), selected);
            Events.Add("closing");
        }

        public IFailureValue Convert(IFailureValue operand, IMistType target)
        {
            Assert.Same(Deferred ? Settled : Operand, operand);
            Assert.Same(Parameter, target);
            Events.Add("convert");
            return Converted;
        }

        public bool HasCopyParameter(IMistType operand, IMistType target)
        {
            Assert.Same(Deferred ? Settled.Type : Operand.Type, operand);
            Assert.Same(Target, target);
            Events.Add("copy");
            return Copy;
        }

        public bool IsEnum(IMistType target)
        {
            Events.Add("enum");
            return Enum;
        }

        public bool IsPacked(IMistType target)
        {
            Events.Add("packed");
            return Packed;
        }

        public bool IsIntegralUnwrapped(IMistType operand)
        {
            Events.Add("integral");
            return Integral;
        }

        public ExplicitCastConversion BuiltInCast(IMistType operand, IMistType target)
        {
            Events.Add("classify");
            return Conversion;
        }

        public IMistType Lift(IMistType target)
        {
            Assert.Same(Target, target);
            Events.Add("lift");
            return Lifted;
        }

        public IFailureValue Publish(CastExpressionUnaryNode node, IFailureValue operand, IMistType target,
            IReadOnlyList<ICastCandidate> called, IMistType result)
        {
            Assert.Same(Target, target);
            Events.Add("publish");
            PublishedOperand = operand;
            PublishedCandidates = called;
            ResultType = result;
            return Published;
        }
    }
}