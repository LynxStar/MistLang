using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Facts;
using Mist.Backends.CSharpTranspiler.Emitter.Requests;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter.Steps;

internal sealed partial class BodyLowering
{
    internal sealed record StepScope(IMistType Result, List<LoweredLocal> Bindings, bool Varying = false, Action? OnClosedTest = null, bool Entry = false, LoanSubject? Loan = null, bool Quoted = false, bool FreshElement = false)
    {
        public (Operand Value, bool Closed) Evaluate(Func<StepScope, Operand> test)
        {
            var closed = false;
            var value = test(this with { OnClosedTest = OnClosedTest + (() => closed = true) });
            return (value, closed);
        }
    }

    private readonly Method method;

    private readonly BodyRequest facts;

    private readonly OrderedDictionary<object, LoweredLocal> locals = new(ReferenceEqualityComparer.Instance);

    private readonly ReleaseDuties duties;

    private readonly LoweredLocal? receiverLocal;

    private readonly Parameter? implicitReceiver;

    private LoweredLocal? Self => implicitReceiver is null ? receiverLocal : locals[implicitReceiver];

    private readonly StatementWriter output = new();

    private int temporaries;

    private BodyLowering(BodyRequest facts, BodyRefusals? refusals)
    {
        method = facts.Method;
        implicitReceiver = ProgramFacts.ImplicitReceiver(method);
        duties = facts.Duties;
        this.facts = facts;
        this.refusals = refusals;
        visited = refusals is null ? null : new(ReferenceEqualityComparer.Instance);

        if(method is { Modifiers.IsStatic: false, DeclaringType: { } owner, DeclaringBlock: null })
        {
            var receiver = facts.Receiver ?? Holder(owner);
            receiverLocal = new LoweredLocal("this", receiver, LoweredLocalKind.Self, owner)
            {
                Passing = ProgramFacts.ReceiverPassing(receiver),
            };
        }
    }

    public static LoweredBody Lower(BodyRequest request)
    {
        return Lower(request, null);
    }

    private static LoweredBody Lower(BodyRequest request, BodyRefusals? refusals)
    {
        var lowering = new BodyLowering(request, refusals);
        var method = request.Method;
        var body = request.Body;
        var frame = new StepScope(lowering.Delivered(method), [], Entry: method.IsTopLevelProgram);
        lowering.Check(lowering.CheckMember);
        var parameters = new List<LoweredLocal>();
        if(ProgramFacts.ExtensionReceiver(method) is { } receiver)
        {
            var type = lowering.Close(receiver.Type);
            if(lowering.Owned(type))
            {
                lowering.Refuse("extension on an owned receiver");
            }

            var local = new LoweredLocal(receiver.Name, type, LoweredLocalKind.Parameter, receiver);
            lowering.locals.Add(receiver, local);
            parameters.Add(local);
        }

        foreach(var parameter in method.ParametersList)
        {
            lowering.Check(() => lowering.CheckParameter(parameter));
            var type = parameter.Type;
            lowering.Check(() => type = lowering.Close(parameter.Type));
            var passing = ProgramFacts.Written(parameter);
            lowering.Check(() => passing = ProgramFacts.Passing(parameter, type));
            var local = new LoweredLocal(parameter.Name, type, LoweredLocalKind.Parameter, parameter) { Passing = passing };
            lowering.locals[parameter] = local;
            parameters.Add(local);
        }

        if(method is MemberBody { SetterValue: { } value })
        {
            lowering.locals[value] = parameters[^1];
        }

        foreach(var slot in ProgramFacts.ValueParameters(method, request.Closing))
        {
            var local = new LoweredLocal(slot.Name, ProgramFacts.Domain(slot), LoweredLocalKind.ValueParameter, slot);
            lowering.locals.Add(slot, local);
            parameters.Add(local);
        }

        var block = lowering.Scope(body, () =>
        {
            lowering.Check(() => lowering.HoldParameters(frame));
            void statements()
            {
                if(method is Constructor initializing)
                {
                    lowering.Check(() => lowering.InstallFields(initializing));
                }

                lowering.Check(() => lowering.HoldStorage(frame));
                lowering.Check(() => lowering.BindContexts(method));
                lowering.LowerStatements(frame, body.Statements);
            }

            if(request.ForwardTo is { } forward)
            {
                lowering.Forward(forward.Target, forward.Receiver, parameters, frame.Result);
            }
            else if(method is MemberBody { Origin: TypeParameter slot })
            {
                lowering.Emit(new Return(method, lowering.Hold(lowering.ReadParameter(method, slot))));
            }
            else if(method is CastOperator { CopiesClone: true } conversion)
            {
                lowering.CopyStorage(conversion, parameters[0], frame.Result);
            }
            else if(method.IsDerivedClone)
            {
                lowering.DerivedCopy(method, frame.Result);
            }
            else if(method is Constructor constructor)
            {
                request.Content.Of(constructor).Enter(
                    (chain, sibling) => lowering.Check(() => lowering.LowerChain(frame, chain, sibling)), statements);
            }
            else
            {
                statements();
            }

            if(lowering.output.Current is not [.., Return or Unreachable])
            {
                lowering.Deliver(body);
                if(frame.Entry)
                {
                    lowering.Emit(new Return(body, new Constant(body, 0, request.Integer)));
                }
            }

            if(method is MemberBody { Origin: MemberType })
            {
                lowering.EndSteps(frame, method, lowering.SelfHolder(method), routine: true);
            }
        });

        lowering.CheckBody(block);
        var references = new BodyReferences(
            [.. lowering.types.Select(pair => (pair.Key, pair.Value))],
            [.. lowering.calls.Select(pair => (pair.Key, pair.Value))],
            [.. lowering.fields.Items]);
        return new LoweredBody(body, parameters, lowering.receiverLocal, block, references);
    }

    private IMistType Delivered(Method declaration)
    {
        var result = Close(declaration.ReturnType);
        return declaration.Modifiers.IsAsync ? TypeClasses.Awaited(result) ?? result : result;
    }

    private void CheckMember()
    {
        if(method is Constructor { Modifiers.IsStatic: true } && !ValueClosings.Fields(facts.Receiver!).Any())
        {
            Refuse("member: static constructor");
        }

        if(method.SourceDeclaration is not null || method.TypeParametersList.Exists(Open))
        {
            Refuse("member: open generic method");
        }

        if(method.DeclaringBlock is { } block)
        {
            if(block.TypeParametersList.Exists(Open))
            {
                Refuse("member: extension block member");
            }
        }
        else if(method is { DeclaringType: null } and not MemberBody { Origin: EnumMember })
        {
            Refuse("member: local function");
        }
        else if(method.DeclaringType is AbstractType && facts.Writer is null)
        {
            Refuse("member: declared on an abstract");
        }
        else if(method.DeclaringType is { } declaring && Enclosing(declaring).Exists(Open))
        {
            Refuse("member: declared in an open generic type");
        }
        else if(receiverLocal is not null)
        {
            _ = Supported(receiverLocal.Type, "receiver");
        }

        if(method is not Constructor && !OptionalUnionIsUnit(Close(method.ReturnType)))
        {
            _ = Supported(Close(method.ReturnType), "result");
        }
    }

    private void CheckParameter(Parameter parameter)
    {
        if(parameter.Modifier.Direction == ByRefDirection.Out)
        {
            Refuse("parameter: output reference");
        }

        _ = Supported(Close(parameter.Type), "parameter");
    }

    private static List<TypeParameter> Enclosing(MemberType type)
    {
        var parameters = new List<TypeParameter>();
        for(IMistType? outer = type; outer is not null; outer = outer.DeclaringType)
        {
            if(outer is MemberType generic)
            {
                parameters.AddRange(generic.TypeParametersList);
            }
        }

        return parameters;
    }

    private bool Open(TypeParameter parameter)
    {
        return TypeParameterOccurrences.In(Close(parameter)).Count > 0;
    }

    private IMistType Close(IMistType type)
    {
        var closed = facts.Values.Canonical(facts.Closing.Apply(type, interner: null));
        return TypeClasses.Unconstructed(closed) is { } definition ? Holder(definition) : closed;
    }

    private IMistType Holder(MemberType declaring)
    {
        return facts.Closing.EnclosingInstantiation(declaring, interner: null) ?? (IMistType)declaring;
    }

    private IMistType TypeOf(Expression expression)
    {
        if(expression is MemberAccessExpression access && (facts.Content.PackLength(access) is not null || (!access.IsConditional && IsSequenceLength(access))))
        {
            return facts.Integer;
        }

        var type = expression is ThisExpression && Self is not null ? Self.Type : Close(expression.Type);
        return facts.Values.ValueType(type);
    }

    private bool IsSequenceLength(MemberAccessExpression access)
    {
        if(access.MemberName != "Length")
        {
            return false;
        }

        var receiver = TypeOf(access.Receiver);
        return TypeClasses.SequenceElement(access.IsConditional ? TypeClasses.Payload(receiver) ?? receiver : receiver) is not null;
    }

    private static bool OptionalUnionIsUnit(IMistType type)
    {
        return ProgramModel.OptionalUnion.IsVoid(TypeClasses.Unaliased(type));
    }

    private bool Owned(IMistType type)
    {
        return ProgramFacts.IsOwned(type, facts.Clones);
    }

    private TypeClass Supported(IMistType type, string role)
    {
        var holds = Owned(type);
        var (found, refusal) = TypeClasses.Of(type, facts.Clones, owned: holds);
        if(refusal is not null)
        {
            Refuse($"{refusal} ({role})");
        }

        return found;
    }

    private TypeClass ClassOf(IMistType type)
    {
        return TypeClasses.Of(type, facts.Clones, owned: true).Class;
    }

    private static bool Same(IMistType left, IMistType right)
    {
        return ReferenceEquals(left, right) || TypeIdentity.Same(left, right);
    }

    private void Emit(LoweredStatement statement)
    {
        output.Current.Add(statement);
    }

    private LoweredBlock Scope(object? origin, Action fill)
    {
        return output.Scope(origin, fill);
    }

    internal sealed class StatementWriter
    {
        private readonly Stack<LoweredBlock> blocks = new();

        public List<LoweredStatement> Current => blocks.Peek().Statements;

        public LoweredBlock Scope(object? origin, Action fill)
        {
            var block = new LoweredBlock(origin);
            var depth = blocks.Count;
            blocks.Push(block);
            try
            {
                fill();
                return block;
            }
            finally
            {
                while(blocks.Count > depth)
                {
                    _ = blocks.Pop();
                }
            }
        }

        public void Protect(object origin, LoweredBlock cleanup)
        {
            var during = new LoweredBlock(origin);
            Current.Add(new OnExit(origin, during, cleanup));
            blocks.Push(during);
        }
    }

    private LoweredLocal Temporary(IMistType type, object? origin)
    {
        return new LoweredLocal($"t{++temporaries}", type, LoweredLocalKind.Temporary, origin);
    }

    private Operand Hold(Operation operation)
    {
        if(operation is Copy copy)
        {
            return copy.Value;
        }

        if(OptionalUnionIsUnit(operation.Type))
        {
            Emit(new Evaluate(operation.Origin, operation));
            return new Constant(operation.Origin, null, operation.Type, ConstantKind.Unit);
        }

        var temporary = Temporary(operation.Type, operation.Origin);
        Emit(new Declare(operation.Origin, temporary, operation));
        return new LocalValue(operation.Origin, temporary);
    }

    private LoweredLocal LocalOf(LocalVariable local, bool patternBinding = false)
    {
        if(local.Parameter is { } parameter && locals.TryGetValue(parameter, out var declared))
        {
            return declared;
        }

        if(!locals.TryGetValue(local, out var found))
        {
            if(local.IsClauseBound && contexts.TryGetValue(local.Name, out var context))
            {
                return context;
            }

            if(local.IsReceiver || local.IsContextBound)
            {
                throw new UnsupportedConstructException("local: receiver or context binding");
            }

            var type = facts.Values.ValueType(Close(local.Type));
            _ = Supported(type, "local");
            found = new LoweredLocal(local.Name, type, LoweredLocalKind.Declared, local)
            {
                Passing = local switch
                {
                    { IsRef: false } => ArgumentPassing.Value,
                    { IsReadonly: true } => ArgumentPassing.ReadonlyReference,
                    _ => ArgumentPassing.Reference,
                },
                Scoped = local.IsRef && facts.Content.Scoped(facts.Body, local),
                Assignment = facts.Content.StorageOf(local),
                PatternBinding = patternBinding,
            };
            locals[local] = found;
        }

        return found;
    }

    private Operand Snapshot(Operand value)
    {
        return facts.Content.Settle(value, read => Capture(new Copy(read.Origin, read)));
    }
}