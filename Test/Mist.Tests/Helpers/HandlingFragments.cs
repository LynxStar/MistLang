using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.Helpers;

internal sealed class HandlingFragments
{
    private readonly HandBuiltModel model = new();
    private readonly List<Method> methods = [];

    public HandlingFragments()
    {
        Int32 = new StructType("Int32", "Standard", new Scope(null), null, null) { Modifiers = DeclarationFragments.Public with { IsIntrinsic = true, IsReadonly = true } };
        Void = new StructType("Void", "Standard", new Scope(null), null, null) { Modifiers = DeclarationFragments.Public with { IsIntrinsic = true, IsReadonly = true } };
        Box = OwnedSlotFragments.Class("Box", default);
        Items = OwnedSlotFragments.Hold(Box, "Items", Int32);
        Holder = OwnedSlotFragments.Class("Holder", default);
        Kept = OwnedSlotFragments.Hold(Holder, "Kept", Box);
        Host = OwnedSlotFragments.Class("Host", default);
        Saved = new Field("Saved", Box, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true, Accessibility = Accessibility.Public }) { DeclaringType = Host };
        Host.FieldsList.Add(Saved);
        Pair = new StructType("Pair", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>()) { Modifiers = DeclarationFragments.Public };
        A = OwnedSlotFragments.Hold(Pair, "A", Int32);
        Clear = Define(Box, "Clear", Void, isStatic: false, [], _ => [Set(Field(new ThisExpression(Node(), Box), Items), Number(0))]);
        Wipe = Define(Host, "Wipe", Void, isStatic: true, [Box], p => [Do(Clearing(p[0]))]);
        Show = Define(Host, "Show", Int32, isStatic: true, [Box], p => [Give(Field(p[0], Items))]);
        Same = Define(Host, "Same", Box, isStatic: true, [Box], p => [Give(p[0])]);
        Keep = Define(Host, "Keep", Void, isStatic: true, [Box], p => [Set(Static(Saved), p[0])]);
        BuildHolder = Building(Holder, [Box], p => [Set(Static(Kept), p[0])]);
        Slot = new StructType("Slot", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>()) { Modifiers = DeclarationFragments.Public };
        Held = OwnedSlotFragments.Hold(Slot, "Held", Box);
        At = OwnedSlotFragments.Hold(Slot, "At", Int32);
        BuildSlot = Building(Slot, [Box], p => [Set(Static(Held), p[0]), Set(Static(At), Number(0))]);
        Put = Define(Slot, "Put", Void, isStatic: false, [Box], p => [Set(Static(Held), p[0])]);
        Accept = Define(Slot, "Accept", Void, isStatic: false, [Box], p => [Set(Static(Held), p[0])], isReadonly: true);
        Step = Define(Slot, "Step", Void, isStatic: false, [], _ => [Set(Static(At), Number(1))]);
        Replace = Define(Holder, "Replace", Void, isStatic: false, [Box], p => [Set(Static(Kept), p[0])]);
        Wrap = Define(Box, "Wrap", Holder, isStatic: false, [], _ => [Give(New(BuildHolder, new ThisExpression(Node(), Box)))]);
        Shelf = OwnedSlotFragments.Class("Shelf", default);
        Own = OwnedSlotFragments.Hold(Shelf, "Own", Slot);
        Twice = Define(Host, "Twice", Void, isStatic: true, [Box], p => [Do(Calling(Wipe, p[0]))]);
    }

    public StructType Int32 { get; }

    public StructType Void { get; }

    public ClassType Box { get; }

    public Field Items { get; }

    public ClassType Holder { get; }

    public Field Kept { get; }

    public ClassType Host { get; }

    public Field Saved { get; }

    public StructType Pair { get; }

    public Field A { get; }

    public Constructor BuildHolder { get; }

    public StructType Slot { get; }

    public Field Held { get; }

    public Field At { get; }

    public Constructor BuildSlot { get; }

    public Method Put { get; }

    public Method Accept { get; }

    public Method Step { get; }

    public ClassType Shelf { get; }

    public Field Own { get; }

    public Method Replace { get; }

    public Method Wrap { get; }

    public Method Clear { get; }

    public Method Wipe { get; }

    public Method Show { get; }

    public Method Same { get; }

    public Method Keep { get; }

    public Method Twice { get; }

    public IReadOnlyList<MistType> Types => [Box, Holder, Host, Pair, Slot, Shelf];

    public Method Define(
        MemberType owner, string name, IMistType returns, bool isStatic, IReadOnlyList<IMistType> takes, Func<IReadOnlyList<Expression>, Statement[]> body, bool isReadonly = false)
    {
        var inputs = Inputs(takes, isReadonly);
        var method = new Method(name, returns, [.. inputs.Select(input => input.Parameter!)], new MemberModifiers { IsStatic = isStatic, Accessibility = Accessibility.Public })
        {
            DeclaringType = owner,
            Body = Block(body([.. inputs.Select(Use)])),
        };
        owner.MethodsList.Add(method);
        methods.Add(method);
        return method;
    }

    public Constructor Building(ConcreteType owner, IReadOnlyList<IMistType> takes, Func<IReadOnlyList<Expression>, Statement[]> body, bool isReadonly = false)
    {
        var inputs = Inputs(takes, isReadonly);
        var constructor = new Constructor(owner.Name, owner, [.. inputs.Select(input => input.Parameter!)], DeclarationFragments.Public)
        {
            DeclaringType = owner,
            Body = Block(body([.. inputs.Select(Use)])),
        };
        owner.ConstructorsList.Add(constructor);
        methods.Add(constructor);
        return constructor;
    }

    private static IReadOnlyList<LocalVariable> Inputs(IReadOnlyList<IMistType> takes, bool isReadonly)
    {
        return [.. takes.Select((type, index) =>
        {
            var parameter = new Parameter($"p{index}", type, new ParameterModifier(isReadonly, IsRef: false, OwnershipKind.Unrestricted)) { DeclarationNode = DeclarationFragments.At<ParameterNode>(80) };
            return new LocalVariable(parameter.Name, type) { Parameter = parameter };
        })];
    }

    public IReadOnlyList<Diagnostic> Refusals(IMistType takes, Func<Expression, Statement[]> body, bool isReadonly = true, params MistType[] also)
    {
        _ = Define(Host, "Read", Void, isStatic: true, [takes], p => body(p[0]), isReadonly);

        return Analyze(also);
    }

    public IReadOnlyList<Diagnostic> Analyze(params MistType[] also)
    {
        return model.Analyze(new ReadonlyAnalyzer(), [.. methods.Where(method => method.Body is not null)
            .Select(method => new SourceRoot(method.Body!, method.DeclaringType, MistAssembly.Synthetic, method))], [.. Types, .. also]);
    }

    public static Expression Use(LocalVariable local)
    {
        return new LocalReferenceExpression(Node(), local);
    }

    public Expression Number(int value)
    {
        return Literal(Int32, value);
    }

    public static Expression Field(Expression receiver, Field field)
    {
        return OwnedSlotFragments.Access(receiver, field);
    }

    public static Expression Static(Field field)
    {
        return new FieldReferenceExpression(Node(), field);
    }

    public Expression Clearing(Expression receiver)
    {
        return On(receiver, Clear);
    }

    public static Expression On(Expression receiver, Method method, params Expression[] arguments)
    {
        return new InvocationExpression(
            Node(), new MemberAccessExpression(Node(), receiver, method.Name, method.ReturnType), arguments, method.ReturnType, method, [.. method.ParametersList.Select(parameter => parameter.Type)]);
    }

    public static Expression Calling(Method method, params Expression[] arguments)
    {
        return OwnedSlotFragments.Call(method, arguments);
    }

    public static Expression New(ClassType type)
    {
        return new NewExpression(Node(), type, [], null, [], null);
    }

    public static Expression New(Constructor constructor, params Expression[] arguments)
    {
        return new NewExpression(Node(), constructor.DeclaringType!, arguments, constructor, [], [.. constructor.ParametersList.Select(parameter => parameter.Type)]);
    }

    public Expression NewHolderKeeping(Expression value)
    {
        return new NewExpression(Node(), Holder, [], null, [new ObjectInitializerAssignment(Node(), "Kept", value, Box, member: new FieldResult(Kept, Holder, []))], null);
    }

    public static Statement Do(Expression expression)
    {
        return new ExpressionStatement(expression);
    }

    public static Statement Set(Expression target, Expression value)
    {
        return Do(OwnedSlotFragments.Assign(target, value));
    }

    public static Statement Give(Expression value)
    {
        return new ReturnStatement(value, value.Type);
    }

    public static LocalVariable Named(string name, IMistType type, bool isReadonly = false, bool isRef = false)
    {
        return new LocalVariable(name, type) { IsReadonly = isReadonly, IsRef = isRef };
    }

    public static Statement Let(LocalVariable local, Expression value)
    {
        return new LocalDeclarationStatement(local, value);
    }

    public Expression Either(Expression first, Expression second)
    {
        return new SwitchExpression(Node(), Number(2),
            [new SwitchArm(Node(), new ComparisonPattern(Node(), Int32, ComparisonKind.Equal, Number(2)), null, first), new SwitchArm(Node(), new CatchAllPattern(Node(), Int32, null), null, second)], first.Type);
    }
}