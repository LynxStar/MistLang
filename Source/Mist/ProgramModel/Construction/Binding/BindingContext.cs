using System.Collections.Immutable;
using Mist.Generated;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramModel.Construction.Binding;

internal sealed class BindingContext
{
    /// <summary>
    /// The lexical scope in effect. Always a body scope: binding only ever happens inside a
    /// member body or a block within one, and typing it so means a statement can declare a
    /// local without first proving where it is.
    /// </summary>
    public BodyScope Scope { get; set; }

    public IMistType? ReturnType { get; set; }

    public bool ReturnTypeIsFailed { get; set; }

    /// <summary>
    /// What a valued <c>return</c> in the top-level statements answers to instead of <see cref="ReturnType"/>:
    /// the exit code's int. Inherited by a nested block like everything else, and cleared by the lambda,
    /// local function and async block binders, whose returns answer to the body they start.
    /// </summary>
    public IMistType? ExitCodeType { get; set; }

    public IMistType? TargetType { get; set; }

    public bool TargetTypeIsFailed { get; private set; }

    public IReadOnlyList<TypeResolution>? TupleTargetElements { get; private set; }

    public bool IsErrorPattern { get; set; }

    public ResultTypes? ResultMatch { get; set; }

    public bool InLambda { get; set; }

    /// <summary>
    /// The member whose body is being bound, or null outside one. Carried so an await can be recorded
    /// against the body that contains it, which is the only place that knows.
    /// </summary>
    public Method? EnclosingMethod { get; set; }

    /// <summary>
    /// Whether the body being bound is an ASYNC context, which changes what a call to a task-returning
    /// member MEANS: in a sync context it yields the result and the await is inserted, in an async one
    /// it yields the task and the author writes the await. The same call site therefore has two types
    /// depending only on where it sits, which is why this is carried rather than derived at emission.
    /// </summary>
    public bool IsAsyncContext { get; set; }

    /// <summary>
    /// Set for an initializer and a constructor chain's arguments, which stand outside every body. Nothing there can wait
    /// for a task, so a conditional call keeps the one it yields. A lambda there is a body: ask <see cref="InLambda"/> too.
    /// </summary>
    public bool IsOutsideBody { get; init; }

    /// <summary>
    /// The property whose accessor is being bound, or null anywhere else. What <c>field</c> resolves
    /// against, and the reason it is carried here rather than looked up: <c>field</c> is its own
    /// token, so it never reaches a scope as a name to resolve.
    /// </summary>
    public Property? EnclosingProperty { get; set; }

    /// <summary>
    /// The postfix whose value IS an argument to a call that has not chosen its overload yet, which makes
    /// the call the thing that converts a method group it yields. Carried rather than passed, because the
    /// group surfaces at the bottom of the expression recursion and the call that settles it sits at the
    /// top. A node rather than a flag, so that a group nested in the argument -- an operand of `??`, a
    /// switch arm -- is converted where it stands, against its own target.
    /// </summary>
    public PostfixNode? SettledMethodGroup { get; set; }

    /// <summary>
    /// The one access the enclosing assignment writes through -- see
    /// <see cref="Expressions.AssignmentTargets"/> -- and whether it also reads it, as <c>??=</c> does.
    /// Null outside an assignment's target, where every access is a read. A node rather than a flag so
    /// that the receivers an access is reached through, which the same assignment binds, stay reads.
    /// </summary>
    public Storm.Runtime.SyntaxNode? WriteTargetNode { get; private set; }

    public StorageAccess WriteAccess { get; private set; }

    public StorageAccess AccessAt(Storm.Runtime.SyntaxNode node)
    {
        return ReferenceEquals(node, WriteTargetNode) ? WriteAccess : StorageAccess.Read;
    }

    public WriteTargetScope PushWriteTarget(Storm.Runtime.SyntaxNode? node, StorageAccess access)
    {
        return new WriteTargetScope(this, node, access);
    }

    internal struct WriteTargetScope : IDisposable
    {
        private readonly BindingContext ctx;
        private readonly Storm.Runtime.SyntaxNode? previous;
        private readonly StorageAccess previousAccess;

        public WriteTargetScope(BindingContext ctx, Storm.Runtime.SyntaxNode? node, StorageAccess access)
        {
            this.ctx = ctx;
            previous = ctx.WriteTargetNode;
            previousAccess = ctx.WriteAccess;
            ctx.WriteTargetNode = node;
            ctx.WriteAccess = access;
        }

        public void Dispose()
        {
            ctx.WriteTargetNode = previous;
            ctx.WriteAccess = previousAccess;
        }
    }

    /// <summary>
    /// The binding-time operand facts (<see cref="OperandFacts"/>) for this whole body, keyed by the
    /// scope that recorded them. One store is shared down the nested-block contexts so a fact a guard
    /// proves reaches the block it guards, which binds under a context of its own.
    /// </summary>
    public BindingFacts<(BodyScope, LocalVariable), Admitted> ArithmeticFacts { get; }

    public BindingFacts<(BodyScope, LocalVariable), RealSet> DecimalFacts { get; }

    public BindingFacts<LocalVariable, Int128> IntegerConstants { get; }

    public IReadOnlySet<string> AssignedLocals { get; set; } = EmptyNames;

    public IndexReadings IndexReadings { get; }

    public ExtensionReadings ExtensionReadings { get; }

    public LambdaReadings LambdaReadings { get; }

    private static readonly IReadOnlySet<string> EmptyNames = ImmutableHashSet<string>.Empty;

    public BindingContext(BodyScope scope, IMistType? returnType)
    {
        Scope = scope;
        ReturnType = returnType;
        Flags = new FlagsReading();
        Enums = new();
        IndexReadings = new(collecting: false);
        LambdaReadings = new();
        ExtensionReadings = new();
        IntegerConstants = new();
        DecimalFacts = new();
        ArithmeticFacts = new();
    }

    /// <summary>
    /// A nested block's context. The inherited state is copied HERE rather than at each call site, so a
    /// property added to this class reaches a nested block only once it is copied here.
    /// </summary>
    public BindingContext(BodyScope scope, IMistType? returnType, BindingContext enclosing)
    {
        Scope = scope;
        ReturnType = returnType ?? enclosing.ReturnType;
        Flags = enclosing.Flags;
        Enums = enclosing.Enums;
        ArithmeticFacts = enclosing.ArithmeticFacts;
        DecimalFacts = enclosing.DecimalFacts;
        IntegerConstants = enclosing.IntegerConstants;
        AssignedLocals = enclosing.AssignedLocals;
        IndexReadings = enclosing.IndexReadings;
        ExtensionReadings = enclosing.ExtensionReadings;
        LambdaReadings = enclosing.LambdaReadings;
        ReturnTypeIsFailed = ReferenceEquals(ReturnType, enclosing.ReturnType) && enclosing.ReturnTypeIsFailed;
        ExitCodeType = enclosing.ExitCodeType;
        EnclosingProperty = enclosing.EnclosingProperty;
        EnclosingMethod = enclosing.EnclosingMethod;
        IsAsyncContext = enclosing.IsAsyncContext;
        InLambda = enclosing.InLambda;
    }

    internal BindingContext Replaying(IndexReadings trial)
    {
        return new BindingContext(this, Scope, IndexReadings.Replaying(trial));
    }

    private BindingContext(BindingContext parent, BodyScope scope, IndexReadings indexes)
        : this(scope, null, parent)
    {
        IsOutsideBody = parent.IsOutsideBody;
        IsErrorPattern = parent.IsErrorPattern;
        ResultMatch = parent.ResultMatch;
        TargetType = parent.TargetType;
        TargetTypeIsFailed = parent.TargetTypeIsFailed;
        TupleTargetElements = parent.TupleTargetElements;
        SettledMethodGroup = parent.SettledMethodGroup;
        WriteTargetNode = parent.WriteTargetNode;
        WriteAccess = parent.WriteAccess;
        IsOperand = parent.IsOperand;
        IndexReadings = indexes;
    }

    internal BindingContext Fork(out BodyScope.Changes changes, bool nestedScope = false, bool replayIndexes = false)
    {
        changes = new BodyScope.Changes(Scope, nestedScope);
        return new BindingContext(this, changes.Fork(), replayIndexes);
    }

    private BindingContext(BindingContext parent, BodyScope scope, bool replayIndexes)
        : this(parent, scope, parent.IndexReadings.Fork(replayIndexes))
    {
        ArithmeticFacts = new(parent.ArithmeticFacts);
        DecimalFacts = new(parent.DecimalFacts);
        IntegerConstants = new(parent.IntegerConstants);
        Flags = parent.Flags.Fork();
        Enums = parent.Enums.Fork();
    }

    public FlagsReading Flags { get; }

    public EnumReading Enums { get; }

    /// <summary>
    /// Whether what is being bound is a part of the value the target type is for rather than that value. The
    /// target stays in <see cref="TargetType"/> under an operator, a suffix or an index, so an array literal
    /// standing there has to be told that it is not the thing expected.
    /// </summary>
    public bool IsOperand { get; private set; }

    public OperandScope PushOperand(bool isOperand)
    {
        return new OperandScope(this, isOperand);
    }

    public TargetTypeScope PushTargetType(IMistType? type, bool isFailed = false, IReadOnlyList<TypeResolution>? tupleElements = null)
    {
        return new TargetTypeScope(this, type, isFailed, tupleElements);
    }

    public MethodGroupSettlementScope PushMethodGroupSettlement(PostfixNode? settled)
    {
        return new MethodGroupSettlementScope(this, settled);
    }

    internal struct TargetTypeScope : IDisposable
    {
        private readonly BindingContext ctx;
        private readonly IMistType? previous;

        private readonly bool previousFailure;
        private readonly bool previousOperand;
        private readonly IReadOnlyList<TypeResolution>? previousTupleElements;

        public TargetTypeScope(BindingContext ctx, IMistType? type, bool isFailed, IReadOnlyList<TypeResolution>? tupleElements)
        {
            this.ctx = ctx;
            previous = ctx.TargetType;
            previousFailure = ctx.TargetTypeIsFailed;
            previousTupleElements = ctx.TupleTargetElements;
            previousOperand = ctx.IsOperand;
            ctx.TargetType = type;
            ctx.TargetTypeIsFailed = isFailed;
            ctx.TupleTargetElements = tupleElements;
            ctx.IsOperand = false;
        }

        public void Dispose()
        {
            ctx.TargetType = previous;
            ctx.TargetTypeIsFailed = previousFailure;
            ctx.TupleTargetElements = previousTupleElements;
            ctx.IsOperand = previousOperand;
        }
    }

    internal struct OperandScope : IDisposable
    {
        private readonly BindingContext ctx;
        private readonly bool previous;

        public OperandScope(BindingContext ctx, bool isOperand)
        {
            this.ctx = ctx;
            previous = ctx.IsOperand;
            ctx.IsOperand = previous || isOperand;
        }

        public void Dispose()
        {
            ctx.IsOperand = previous;
        }
    }

    internal struct MethodGroupSettlementScope : IDisposable
    {
        private readonly BindingContext ctx;
        private readonly PostfixNode? previous;

        public MethodGroupSettlementScope(BindingContext ctx, PostfixNode? settled)
        {
            this.ctx = ctx;
            previous = ctx.SettledMethodGroup;
            ctx.SettledMethodGroup = settled;
        }

        public void Dispose()
        {
            ctx.SettledMethodGroup = previous;
        }
    }
}