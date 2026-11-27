using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Helpers;

internal sealed class CloneFragments
{
    public static readonly MemberModifiers Public = new() { Accessibility = Accessibility.Public };

    public CloneFragments()
    {
        Clonable = new AbstractType("IClonable<>", "Standard", new Scope(null), null, null);
        var t = new TypeParameter("T", 0, Clonable.Scope, Clonable);
        Clonable.TypeParametersList.Add(t);
        Slot = new Method("Clone", t, [], Public) { DeclaringType = Clonable };
        Clonable.MethodsList.Add(Slot);
        Int = new StructType("Int32", "Standard", new Scope(null), null, null);
        Probe = HandBuiltModel.Class("Probe");
    }

    public HandBuiltModel Model { get; } = new();

    public AbstractType Clonable { get; }

    public Method Slot { get; }

    public StructType Int { get; }

    public ClassType Probe { get; }

    public IMistType Bool => Model.Type("Boolean");

    public IMistType Unit => Model.Type("Void");

    public static ClassType Class(string name, bool owned = false, SubstructuralDiscipline discipline = SubstructuralDiscipline.None)
    {
        var type = new ClassType(name, "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>(37))
        {
            Modifiers = Public with { IsOwned = owned, Discipline = discipline },
        };
        _ = Constructor(type);
        return type;
    }

    public static StructType Struct(string name)
    {
        var type = new StructType(name, "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>(37)) { Modifiers = Public };
        _ = Constructor(type);
        return type;
    }

    public ConstructedType ClonableOf(IMistType type)
    {
        return Model.Interner.GetOrCreateConstructedType(Clonable, [type]);
    }

    public void Conform(ConcreteType type)
    {
        type.BaseAbstractTypes.Add(ClonableOf(type));
    }

    public static Field Field(ConcreteType owner, string name, IMistType type, bool isStatic = false)
    {
        var field = new Field(name, type, OwnershipKind.Unrestricted, Public with { IsStatic = isStatic }) { DeclaringType = owner };
        owner.FieldsList.Add(field);
        return field;
    }

    public static Constructor Constructor(ConcreteType owner, Block? body = null)
    {
        var constructor = new Constructor(owner.Name, owner, [], Public) { DeclaringType = owner, Body = body ?? HandBuiltModel.Block() };
        owner.ConstructorsList.Add(constructor);
        return constructor;
    }

    public static Method Method(MemberType owner, string name, IMistType returns, Block? body, MemberModifiers? modifiers = null, params Parameter[] parameters)
    {
        var method = new Method(name, returns, [.. parameters], modifiers ?? Public) { DeclaringType = owner, Body = body };
        owner.MethodsList.Add(method);
        return method;
    }

    public static Method Clone(ConcreteType owner, params Statement[] body)
    {
        return Method(owner, "Clone", owner, HandBuiltModel.Block(body));
    }

    public static Method Static(MemberType owner, string name, IMistType returns, params Statement[] body)
    {
        return Method(owner, name, returns, HandBuiltModel.Block(body), Public with { IsStatic = true });
    }

    public static NewExpression New(ConcreteType type, int offset = 0)
    {
        return new NewExpression(HandBuiltModel.Node(offset), type, [], type.ConstructorsList[0], [], []);
    }

    public static ThisExpression This(IMistType type, int offset = 0)
    {
        return new ThisExpression(HandBuiltModel.Node(offset), type);
    }

    public static MemberAccessExpression Get(Expression receiver, Field field, int offset = 0)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(offset), receiver, field.Name, field.Type, member: new FieldResult(field, receiver.Type, []));
    }

    public static MemberAccessExpression Get(Expression receiver, Property property, int offset = 0)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(offset), receiver, property.Name, property.Type, member: new PropertyResult(property, receiver.Type, []));
    }

    public static FieldReferenceExpression Static(Field field, int offset = 0)
    {
        return new FieldReferenceExpression(HandBuiltModel.Node(offset), field);
    }

    public static LocalReferenceExpression Ref(LocalVariable local, int offset = 0)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(offset), local);
    }

    public static InvocationExpression Call(Method method, Expression? receiver, int offset, params Expression[] arguments)
    {
        Expression callee = receiver is null
            ? new MethodReferenceExpression(HandBuiltModel.Node(), method)
            : new MemberAccessExpression(HandBuiltModel.Node(), receiver, method.Name, method.ReturnType);
        return new InvocationExpression(HandBuiltModel.Node(offset), callee, arguments, method.ReturnType, method, [.. method.ParametersList.Select(parameter => parameter.Type)]);
    }

    public static LocalVariable Input(string name, IMistType type, OwnershipKind ownership = OwnershipKind.Unrestricted, bool isRef = false, bool isReadonly = false)
    {
        return new LocalVariable(name, type) { Parameter = new Parameter(name, type, new ParameterModifier(isReadonly, isRef, ownership)) };
    }

    public static ReturnStatement Return(Expression value)
    {
        return new ReturnStatement(value, value.Type);
    }

    public static LocalDeclarationStatement Declare(LocalVariable local, Expression initializer)
    {
        return new LocalDeclarationStatement(local, initializer);
    }

    public static ExpressionStatement Run(Expression expression)
    {
        return new ExpressionStatement(expression);
    }

    public static AssignmentExpression Assign(Expression target, Expression value)
    {
        return new AssignmentExpression(HandBuiltModel.Node(), target, value, target.Type);
    }

    public static IfStatement If(Expression condition, params Statement[] then)
    {
        return new IfStatement(condition, HandBuiltModel.Block(then), null);
    }

    public Expression Condition()
    {
        return HandBuiltModel.Literal(Bool);
    }

    public IsPatternExpression Is(Expression scrutinee, LocalVariable binding)
    {
        return new IsPatternExpression(HandBuiltModel.Node(), scrutinee, new TypeTestPattern(HandBuiltModel.Node(), binding.Type, binding), Bool);
    }

    public FunctionReferenceExpression Group(Expression receiver, Method method)
    {
        return new FunctionReferenceExpression(HandBuiltModel.Node(), receiver, method, Model.Interner.GetOrCreateFunctionType([], method.ReturnType));
    }

    public IReadOnlyList<Diagnostic> Analyze(IProgramAnalyzer analyzer, Method member, IReadOnlyList<MistType>? types = null)
    {
        return Model.Analyze(analyzer, member.Body, types, member.DeclaringType, member);
    }
}