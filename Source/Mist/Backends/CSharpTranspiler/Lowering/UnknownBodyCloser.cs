using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// Closes a bound body with <c>unknown</c> for every type parameter in reach, and names the receiver by a parameter. It closes only
/// what means the same there. A body that stores a value where the object behind a view keeps its own type, asks what type a
/// parameter stands for, or holds a node with no row here is not closed.
/// </summary>
internal sealed class UnknownBodyCloser
{
    private readonly Method method;
    private readonly TypeInterner interner;
    private readonly HashSet<TypeParameter> parameters;
    private readonly TypeSubstitution closing;
    private readonly Dictionary<LocalVariable, LocalVariable> locals = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Parameter, LocalVariable> taken = new(ReferenceEqualityComparer.Instance);
    private readonly LocalVariable? receiver;

    private UnknownBodyCloser(Method method, List<TypeParameter> reached, TypeInterner interner)
    {
        this.method = method;
        this.interner = interner;
        parameters = [.. reached];
        closing = TypeSubstitution.ForParameters(reached, [.. reached.Select(_ => (IMistType)UnknownType.Instance)]);
        foreach(var parameter in method.ParametersList)
        {
            var closed = new Parameter(parameter.Name, Closed(parameter.Type), parameter.Modifier);
            taken.Add(parameter, new LocalVariable(parameter.Name, closed.Type) { Parameter = closed });
        }

        if(method.DeclaringBlock is { ResolvedReceiverType: { } extended } block)
        {
            receiver = new LocalVariable(block.ReceiverParameterName, Closed(extended)) { IsReceiver = true };
            if(block.Receiver is { } written)
            {
                locals.Add(written, receiver);
            }
        }
        else if(!method.Modifiers.IsStatic)
        {
            var self = new Parameter("ǀself", Closed(new ConstructedType(method.DeclaringType!, [.. method.DeclaringType!.TypeParametersList])));
            receiver = new LocalVariable(self.Name, self.Type) { Parameter = self };
        }
    }

    public static Method? Close(Method method, string name, TypeInterner interner)
    {
        if(method is not { Body: { } body, ImplementedClosing: null, IsSupplied: false }
            || method.Modifiers is { IsRef: true } or { IsIntrinsic: true } or { IsOwned: true }
            || method.ReturnOwnership != OwnershipKind.Unrestricted || method.ContextBindingsList.Count > 0 || method.EnclosingConditions.Count > 0
            || !IsReached(method)
            || method.ParametersList.Exists(parameter => parameter.IsFlattened || parameter.Modifier != default))
        {
            return null;
        }

        var extended = method.DeclaringBlock;
        List<TypeParameter> reached = [.. extended?.TypeParametersList ?? (method.Modifiers.IsStatic ? [] : method.DeclaringType!.TypeParametersList), .. method.TypeParametersList];
        if(reached.Exists(parameter => parameter is { IsDependent: true } or { IsPack: true } or { ConstraintsList.Count: > 0 }))
        {
            return null;
        }

        var closer = new UnknownBodyCloser(method, reached, interner);
        if((extended is not null && !closer.Admits(extended.ResolvedReceiverType!)) || !closer.Admits(method.ReturnType) || !method.ParametersList.TrueForAll(parameter => closer.Admits(parameter.Type)) || closer.Closed(body) is not Block closed)
        {
            return null;
        }

        var block = extended is null ? null
            : new ExtensionBlock(extended.ReceiverParameterName, extended.NamespaceName, extended.Scope, extended.DeclarationNode)
            {
                Assembly = extended.Assembly,
                ResolvedReceiverType = closer.receiver!.Type,
                Receiver = closer.receiver,
                CarrierName = name,
            };
        return new Method(block is null ? name : method.Name, closer.Closed(method.ReturnType), [.. closer.Taken()], new MemberModifiers { IsStatic = block is null, IsAsync = method.Modifiers.IsAsync, Accessibility = method.Modifiers.Accessibility })
        {
            Body = closed,
            DeclaringType = method.DeclaringType,
            DeclaringBlock = block,
            DeclarationNode = method.DeclarationNode,
            Scope = method.Scope,
        };
    }

    private static bool IsReached(Method method)
    {
        return method.DeclaringBlock is { } block ? block is { DeclarationNode: not null, ResolvedReceiverType: ConstructedType } && !method.Modifiers.IsStatic
            : method.DeclaringType is { DeclaringType: null, Assembly.HasMistSource: true } declaring && (method.Modifiers.IsStatic
                ? declaring is ConcreteType { TypeParametersList.Count: 0 } : declaring is ClassType);
    }

    private IEnumerable<Parameter> Taken()
    {
        return method.ParametersList.Select(parameter => taken[parameter].Parameter!).Prepend(receiver?.Parameter).OfType<Parameter>();
    }

    private IMistType Closed(IMistType type)
    {
        return closing.Apply(type, interner);
    }

    private bool Mentions(IMistType? type)
    {
        return type is not null && TypeParameterOccurrences.In(type).Any(parameters.Contains);
    }

    private bool Admits(IMistType type)
    {
        return !Mentions(type) || type is TypeParameter
            || (type is ConstructedType { Definition: ClassType, Enclosing: null } constructed && constructed.TypeArguments.All(Admits));
    }

    private Statement? Closed(Statement statement)
    {
        switch(statement)
        {
            case Block block:
                var statements = block.Statements.Select(Closed).ToList();
                return statements.Contains(null) ? null : new Block(block.Node) { Statements = [.. statements.OfType<Statement>()], IsReadonly = block.IsReadonly };

            case ExpressionStatement { Expression: var run } expression:
                return Closed(run) is { } ran ? new ExpressionStatement(ran) { IsExplicitDiscard = expression.IsExplicitDiscard } : null;

            case LocalDeclarationStatement { Captures.Count: 0, Local: var local, Initializer: var initializer }:
                return All([initializer], out var stored) && Declared(local) is { } declared ? new LocalDeclarationStatement(declared, stored[0]) : null;

            case ReturnStatement { IsRef: false } returned:
                return All([returned.Value], out var value) && (returned.TargetType is null || Admits(returned.TargetType))
                    ? new ReturnStatement(value[0], returned.TargetType is { } target ? Closed(target) : null) { IsExitCode = returned.IsExitCode, Node = returned.Node } : null;

            case IfStatement branch:
                return Closed(branch.Condition) is { } condition && Closed(branch.ThenBranch) is Block then
                    && (branch.ElseBranch is null ? null : Closed(branch.ElseBranch)) is var otherwise && (otherwise is null) == (branch.ElseBranch is null)
                    ? new IfStatement(condition, then, otherwise, branch.ConditionBinds) : null;

            case WhileStatement loop:
                return Closed(loop.Condition) is { } repeated && Closed(loop.Body) is Block body ? new WhileStatement(repeated, body, loop.ConditionBinds) : null;

            case ForStatement loop:
                var first = loop.Initializer is null ? null : Closed(loop.Initializer);
                return (first is null) == (loop.Initializer is null) && All([loop.Condition, loop.Iterator], out var steps) && Closed(loop.Body) is Block repeats
                    ? new ForStatement(first, steps[0], steps[1], repeats) : null;

            case BreakStatement stop:
                return new BreakStatement { Node = stop.Node };

            default:
                return null;
        }
    }

    private LocalVariable? Declared(LocalVariable local)
    {
        if(local.IsRef || local.IsContextBound || local.NarrowedPack is not null || local.Referent is not null || !Admits(local.Type))
        {
            return null;
        }

        var closed = new LocalVariable(local.Name, Closed(local.Type))
        {
            IsKnownResultError = local.IsKnownResultError,
            IsDiscard = local.IsDiscard,
            InfersOwnership = local.InfersOwnership,
            IsIterationVariable = local.IsIterationVariable,
            IsPatternBound = local.IsPatternBound,
            Ownership = local.Ownership,
            WrittenOwnership = local.WrittenOwnership,
            DeclarationNode = local.DeclarationNode,
            IsReadonly = local.IsReadonly,
        };
        locals[local] = closed;
        return closed;
    }

    private bool All(IReadOnlyList<Expression?> written, out List<Expression?> closed)
    {
        closed = [.. written.Select(each => each is null ? null : Closed(each))];
        return closed.Zip(written).All(pair => (pair.First is null) == (pair.Second is null));
    }

    private Expression? Closed(Expression expression)
    {
        if(!Admits(expression.Type))
        {
            return null;
        }

        var type = Closed(expression.Type);
        return expression switch
        {
            LiteralExpression literal => new LiteralExpression(literal.Node, literal.Value, type),
            LocalReferenceExpression { IsNarrowed: false } read => Local(read.Local) is { } local ? new LocalReferenceExpression(read.Node, local) : null,
            ThisExpression self => Receiver(self.Node),
            FieldReferenceExpression { Through: null } field => field.Field.Modifiers.IsStatic ? new FieldReferenceExpression(field.Node, field.Field, type) : Member(field.Node, field.Field.Name, type, field.Field),
            PropertyReferenceExpression { Through: null, BaseConstructions.Count: 0 } property => property.Property.Modifiers.IsStatic ? new PropertyReferenceExpression(property.Node, property.Property, type)
                                : Member(property.Node, property.Property.Name, type, property.Property),
            TypeReferenceExpression reference when !Mentions(reference.ReferencedType) => new TypeReferenceExpression(reference.Node, reference.ReferencedType),
            MemberAccessExpression { Member: FieldResult or PropertyResult } access => Accessed(access, type),
            InvocationExpression { Arguments.Count: 0, Receiver: MemberAccessExpression { MemberName: "ToString", IsConditional: false, Receiver: { Type: TypeParameter } written } } call => Closed(written) is { } text ? new InterpolatedStringExpression(call.Node, [new InterpolatedStringHole(text)], type) : null,
            InvocationExpression call => Called(call, type),
            InterpolatedStringExpression interpolated => All([.. interpolated.Parts.OfType<InterpolatedStringHole>().Select(hole => hole.Expression)], out var holes)
                                ? new InterpolatedStringExpression(interpolated.Node, Filled(interpolated.Parts, holes), type) : null,
            BinaryExpression { AmbiguousOperators.Count: 0 } binary when !Mentions(binary.Left.Type) && !Mentions(binary.Right.Type) => All([binary.Left, binary.Right], out var sides)
                                ? new BinaryExpression(binary.Node, sides[0]!, binary.OperatorKind, sides[1]!, type)
                                {
                                    Operator = binary.Operator,
                                    OperatorClosing = binary.OperatorClosing,
                                    ParameterTypes = binary.ParameterTypes,
                                }
                                : null,
            UnaryExpression { AmbiguousOperators.Count: 0 } unary when !Mentions(unary.Operand.Type) => Closed(unary.Operand) is { } operand ? new UnaryExpression(unary.Node, unary.OperatorKind, operand, type)
            {
                Operator = unary.Operator,
                OperatorClosing = unary.OperatorClosing,
                ParameterTypes = unary.ParameterTypes,
            }
                            : null,
            ImplicitConversionExpression { Operator: null, AmbiguousOperators.Count: 0 } conversion when Admits(conversion.TargetType) => Closed(conversion.Operand) is { } converted ? new ImplicitConversionExpression(conversion.Node, converted, Closed(conversion.TargetType), []) : null,
            AssignmentExpression { IsCoalescing: false, Target: LocalReferenceExpression or FieldReferenceExpression { Field.Modifiers.IsStatic: true } } assignment => All([assignment.Target, assignment.Value], out var assigned) ? new AssignmentExpression(assignment.Node, assigned[0]!, assigned[1]!, type) : null,
            CompoundAssignmentExpression { AmbiguousOperators.Count: 0, Target: LocalReferenceExpression or FieldReferenceExpression { Field.Modifiers.IsStatic: true } } compound
                            when ReferenceEquals(compound.Target, compound.TargetRead) && !Mentions(compound.Target.Type) && !Mentions(compound.Value.Type) => All([compound.Target, compound.Value], out var changed)
                                ? new CompoundAssignmentExpression(compound.Node, changed[0]!, compound.OperatorKind, changed[1]!, type, compound.Operator, compound.IncrementForm)
                                {
                                    ResultType = compound.ResultType,
                                    OperatorClosing = compound.OperatorClosing,
                                    ParameterTypes = compound.ParameterTypes,
                                    GuardsRemainder = compound.GuardsRemainder,
                                }
                                : null,
            IsPatternExpression
            {
                Pattern: TypeTestPattern { Refinement: null, UnionInput: null, TestsAbsence: false, Captures.Count: 0, TupleSlotConstituents.Count: 0, MovesScrutinee: false, IsFailed: false } test
            } asked
                            when !Mentions(test.NarrowedType) && !Mentions(test.Constituent) => Closed(asked.Scrutinee) is { } scrutinee && (test.Binding is null ? null : Declared(test.Binding)) is var bound && (bound is null) == (test.Binding is null)
                                ? new IsPatternExpression(asked.Node, scrutinee, new TypeTestPattern(test.Node, test.NarrowedType, bound, test.Constituent), type) : null,
            NewExpression { Captures.Count: 0, EmptySpreads.Count: 0, Initializer.Count: 0, ContextTypes.Count: 0, IsLeftToCSharp: false } creation when(creation.ParameterTypes ?? []).All(Admits) => All(creation.Arguments, out var built)
                                ? new NewExpression(creation.Node, type, [.. built.OfType<Expression>()], creation.Constructor, [], creation.ParameterTypes?.Select(Closed).ToList()) { WrittenRef = creation.WrittenRef } : null,
            _ => null,
        };
    }

    private LocalVariable? Local(LocalVariable local)
    {
        return locals.GetValueOrDefault(local) ?? (local.Parameter is { } parameter ? taken.GetValueOrDefault(parameter) : null);
    }

    private LocalReferenceExpression? Receiver(Storm.Runtime.SyntaxNode node)
    {
        return receiver is null ? null : new LocalReferenceExpression(node, receiver);
    }

    private MemberAccessExpression? Member(Storm.Runtime.SyntaxNode node, string name, IMistType type, object member)
    {
        if(Receiver(node) is not { } self)
        {
            return null;
        }

        var found = Found(self.Type, name);
        return ReferenceEquals((found as FieldResult)?.Field ?? (object?)(found as PropertyResult)?.Property, member) ? new MemberAccessExpression(node, self, name, type, member: found) : null;
    }

    private static LookupResult Found(IMistType type, string name)
    {
        return TypeMemberLookup.Find(type, LookupRequest.Member(name, MemberVisibility.InstanceOnly, null));
    }

    private MemberAccessExpression? Accessed(MemberAccessExpression access, IMistType type)
    {
        return access is { IsConditional: false, MovesReceiver: false, IsFailed: false, Captures.Count: 0 } && access.Receiver.Type is not TypeParameter
            && Closed(access.Receiver) is { } holder
            ? new MemberAccessExpression(access.Node, holder, access.MemberName, type, member: access.Member)
            {
                BoundReceiverType = access.BoundReceiverType is { } bound ? Closed(bound) : null,
                PresentType = access.PresentType is { } present ? Closed(present) : null,
            }
            : null;
    }

    private InvocationExpression? Called(InvocationExpression call, IMistType type)
    {
        if(call is not { Method: { } called, DefaultClosing: null, CatchAdapter: null, Captures.Count: 0, EmptySpreads.Count: 0, ContextTypes.Count: 0 }
            || called.Modifiers.IsRef || (called.ReceiverBlock is not null && called.ClosedBlock is null)
            || called.ParametersList.Exists(parameter => parameter.IsFlattened || parameter.Modifier != default)
            || (call.ParameterTypes ?? []).Any(parameter => !Admits(parameter))
            || Callee(call.Receiver, type) is not { } callee || !All(call.Arguments, out var arguments))
        {
            return null;
        }

        var reached = called.ClosedBlock is { } block
            ? ExtensionSpecialization.Close(called, block, [.. block.TypeParametersList.Select(parameter => Closed(called.BlockClosing.Apply(parameter, interner)))], interner) : called;
        return new InvocationExpression(call.Node, callee, [.. arguments.OfType<Expression>()], type, reached, call.ParameterTypes?.Select(Closed).ToList())
        {
            ReceiverPath = [.. call.ReceiverPath.Select(step => (ConstructedType)Closed(step))],
            IsImplicit = call.IsImplicit,
            WrittenRef = call.WrittenRef,
            InAsyncContext = call.InAsyncContext,
        };
    }

    private Expression? Callee(Expression callee, IMistType type)
    {
        switch(callee)
        {
            case MethodReferenceExpression { DefaultClosing: null, Method: var called } reference when reference.TypeArguments.All(Admits):
                var arguments = reference.TypeArguments.Select(Closed).ToList();
                return called.Modifiers.IsStatic ? new MethodReferenceExpression(reference.Node, called, arguments)
                    : Receiver(reference.Node) is { } self && Found(self.Type, called.Name) is MethodGroupResult group && group.Methods.Contains(called)
                        ? new MemberAccessExpression(reference.Node, self, called.Name, type, arguments, member: group) : null;

            case MemberAccessExpression { IsConditional: false, MovesReceiver: false, IsFailed: false, Captures.Count: 0 } access
                when access.Receiver.Type is not TypeParameter && access.TypeArguments.All(Admits):
                return Closed(access.Receiver) is { } holder
                    ? new MemberAccessExpression(access.Node, holder, access.MemberName, type, [.. access.TypeArguments.Select(Closed)], member: access.Member) : null;

            default:
                return null;
        }
    }

    private static List<InterpolatedStringPart> Filled(IReadOnlyList<InterpolatedStringPart> parts, List<Expression?> holes)
    {
        var next = 0;
        return [.. parts.Select(part => part is InterpolatedStringHole ? new InterpolatedStringHole(holes[next++]!) : part)];
    }
}