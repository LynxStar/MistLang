using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.Tests.Helpers;

internal sealed partial class PuritySoundnessFragments
{
    private static readonly MemberModifiers Public = new() { Accessibility = Accessibility.Public };
    private static readonly MemberModifiers Pure = Public with { IsPure = true, IsReadonly = true };
    public static readonly MemberModifiers PureStatic = Pure with { IsStatic = true };
    private static readonly MemberModifiers Local = Public with { IsLocal = true };
    private static readonly MemberModifiers LocalReadonly = Local with { IsReadonly = true };
    private static readonly MemberModifiers Readonly = Public with { IsReadonly = true };
    public static readonly MemberModifiers ReadonlyStatic = Readonly with { IsStatic = true };
    private static readonly MemberModifiers Static = Public with { IsStatic = true };

    private readonly HandBuiltModel model = new();

    public ClassType Integer { get; }

    public ClassType Text { get; }
    private readonly ClassType boolean;
    private readonly ClassType unit;
    private readonly Operator plus;
    private readonly ClassType probe = HandBuiltModel.Class("Probe");
    private readonly ClassType clock = HandBuiltModel.Class("Clock");

    public Field Ticks { get; }
    private readonly ClassType bag = HandBuiltModel.Class("Bag");
    private readonly Field count;
    private readonly Constructor bagConstructor;
    private readonly ClassType box = HandBuiltModel.Class("Box");
    private readonly Field n;
    private readonly Constructor boxConstructor;
    private readonly StructType pt = HandBuiltModel.Struct("Pt");
    private readonly Field x;
    private readonly Constructor ptConstructor;

    public PuritySoundnessFragments()
    {
        Integer = Primitive("Int32");
        Text = Primitive("String");
        boolean = Primitive("Boolean");
        unit = Primitive("Void");
        plus = new Operator(OperatorKind.Plus, Integer, [new Parameter("a", Integer), new Parameter("b", Integer)], Pure with { IsStatic = true, IsIntrinsic = true })
        {
            DeclaringType = Integer,
        };
        Integer.OperatorsList.Add(plus);
        Ticks = Field(clock, "Ticks", Integer, Static);
        count = Field(bag, "Count", Integer, Public);
        bagConstructor = Constructor(bag, Pure);
        n = Field(box, "N", Integer, Public);
        boxConstructor = Constructor(box, Pure);
        x = Field(pt, "X", Integer, Public);
        var start = Input("x", Integer);
        ptConstructor = Constructor(pt, Public, HandBuiltModel.Block(Set(Bare(x), Ref(start))), start);
    }

    public IReadOnlyList<Diagnostic> PureMethodWritesThroughAnOwnedFieldOfAStructParameter()
    {
        var wrap = HandBuiltModel.Struct("Wrap");
        var inner = Field(wrap, "Inner", bag, Public, OwnershipKind.Owned);
        var w = Input("w", wrap);
        var m = Method(probe, "M", Integer, Pure, HandBuiltModel.Block(Set(Access(Access(Ref(w), inner), count), Lit(1)), Return(Lit(1))), w);
        return Judge(new PurityAnalyzer(), m);
    }

    public IReadOnlyList<Diagnostic> PureMethodWritesTheResultOfACloneReturningThis()
    {
        var twin = HandBuiltModel.Class("Twin");
        var stored = Field(twin, "N", Integer, Public);
        var clone = Method(twin, "Clone", twin, Public, Returning(new ThisExpression(Node(), twin)));
        var t = Input("t", twin);
        var c = new LocalVariable("c", twin);
        var m = Method(probe, "M", Integer, Pure, HandBuiltModel.Block(Declare(c, Call(clone, Ref(t))), Set(Access(Ref(c), stored), Lit(1)), Return(Lit(1))), t);
        return Judge(new PurityAnalyzer(), m);
    }

    public IReadOnlyList<Diagnostic> FieldInitializerJudgedUnderAPureConstructor()
    {
        var holder = Seeded("Box", StaticRead(Ticks));
        var constructor = Constructor(holder, Pure, null, Input("k", Integer));
        return model.Analyze(new PurityAnalyzer(), constructor.Body, [holder], holder, constructor);
    }

    public IReadOnlyList<Diagnostic> PureMethodAllocatesThroughAnUnmarkedConstructorWithAnImpureInitializer()
    {
        var holder = Seeded("Box", StaticRead(Ticks));
        var constructor = Constructor(holder, Public, null, Input("k", Integer));
        var b = new LocalVariable("b", holder);
        var make = Method(probe, "Make", Integer, PureStatic, HandBuiltModel.Block(Declare(b, New(holder, constructor, Lit(1))), Return(Access(Ref(b), holder.FieldsList[0]))));
        return Judge(new PurityAnalyzer(), make);
    }

    public IReadOnlyList<Diagnostic> PureLocalFunctionReadsACapturedMutableObject()
    {
        var b = new LocalVariable("b", bag);
        var function = new Method("F", Integer, [], Pure) { Body = Returning(Access(Ref(b), count)) };
        var m = Method(probe, "M", Integer, Public, HandBuiltModel.Block(FreshBag(b), new LocalFunctionStatement(function, []), Return(Call(function, null))));
        return Judge(new PurityAnalyzer(), m);
    }

    public IReadOnlyList<Diagnostic> LocalFunctionReadingACapturedMutableObjectToPureFunc()
    {
        var b = new LocalVariable("b", bag);
        var function = new Method("F", Integer, [], Public) { Body = Returning(Access(Ref(b), count)) };
        var g = new LocalVariable("g", Function(pure: true, Integer));
        var m = Method(probe, "M", Integer, Public, HandBuiltModel.Block(
            FreshBag(b),
            new LocalFunctionStatement(function, []),
            Declare(g, new FunctionReferenceExpression(Node(), null, function, g.Type)),
            Return(Invoke(g))));
        return Judge(new PurityAnalyzer(), m);
    }

    public IReadOnlyList<Diagnostic> PureLambdaCapturesAStruct(bool assignedBefore, bool assignedAfter)
    {
        var p = new LocalVariable("p", pt);
        var reader = Function(pure: true, Integer);
        var f = new LocalVariable("f", reader);
        var statements = new List<Statement> { Declare(p, New(pt, ptConstructor, Lit(1))) };

        if(assignedBefore)
        {
            statements.Add(Set(Access(Ref(p), x), Lit(5)));
        }

        statements.Add(Declare(f, new LambdaExpression(Node(), [], Access(Ref(p), x), null, false, reader)));

        if(assignedAfter)
        {
            statements.Add(Set(Access(Ref(p), x), Lit(5)));
        }

        var run = Method(probe, "Run", unit, Static, HandBuiltModel.Block([.. statements]));
        return Judge(new PurityAnalyzer(), run);
    }

    public IReadOnlyList<Diagnostic> PureMethodSetsAnExtensionPropertyWhoseSetterWritesAStatic()
    {
        var self = new LocalVariable("self", bag);
        var level = new Property("Level", Integer, Public)
        {
            Getter = new PropertyAccessor { Body = Returning(Access(Ref(self), count)) },
            Setter = new PropertyAccessor { Body = HandBuiltModel.Block(Set(StaticRead(Ticks), Lit(1))) },
        };
        var b = new LocalVariable("b", bag);
        var m = Method(probe, "M", Integer, Pure, HandBuiltModel.Block(
            FreshBag(b),
            Set(new ExtensionPropertyAccessExpression(Node(), Ref(b), level, "BagExtensions", Integer), Lit(1)),
            Return(Lit(1))));
        return Judge(new PurityAnalyzer(), m);
    }

    public IReadOnlyList<Diagnostic> PureMethodAllocatesThroughAnImplicitConstructor(ClassType allocated)
    {
        var b = new LocalVariable("b", allocated);
        var direct = Method(probe, "Direct", Integer, PureStatic, HandBuiltModel.Block(Declare(b, New(allocated, null)), Return(Access(Ref(b), allocated.FieldsList[0]))));
        return Judge(new PurityAnalyzer(), direct);
    }

    public IReadOnlyList<Diagnostic> PureCallerOfAnUnmarkedMethodAllocatingThroughAnImplicitConstructor(ClassType allocated)
    {
        var b = new LocalVariable("b", allocated);
        var viaImplicit = Method(probe, "ViaImplicit", Integer, Static, HandBuiltModel.Block(Declare(b, New(allocated, null)), Return(Access(Ref(b), allocated.FieldsList[0]))));
        var use = Method(probe, "Use", Integer, PureStatic, Returning(Call(viaImplicit, null)));
        return Judge(new PurityAnalyzer(), use);
    }

    public IReadOnlyList<Diagnostic> ReadonlyBlockInsideAPureBody(IProgramAnalyzer analyzer)
    {
        var nested = HandBuiltModel.Block(Set(StaticRead(Ticks), Lit(1)));
        nested.IsReadonly = true;
        var m = Method(probe, "M", Integer, Pure, HandBuiltModel.Block(nested, Return(Lit(0))));
        return Judge(analyzer, m);
    }

    public IReadOnlyList<Diagnostic> StaticPropertyInitializerLambda(Func<FunctionType, LambdaExpression> lambda)
    {
        var holder = HandBuiltModel.Class("Holder");
        var reader = Function(pure: true, Integer);
        var initializer = lambda(reader);
        var stored = new Property("R", reader, Static) { DeclaringType = holder, Getter = new PropertyAccessor { IsAuto = true }, Initializer = initializer };
        holder.PropertiesList.Add(stored);
        return model.Analyze(new PurityAnalyzer(), initializer, [holder], holder, stored);
    }

    public IReadOnlyList<Diagnostic> SettablePropertyInitializerLambda(Func<FunctionType, LambdaExpression> lambda)
    {
        var holder = HandBuiltModel.Class("Holder");
        var reader = Function(pure: true, Integer);
        var initializer = lambda(reader);
        var stored = new Property("R", reader, Public)
        {
            DeclaringType = holder,
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = new PropertyAccessor { IsAuto = true },
            Initializer = initializer,
        };
        holder.PropertiesList.Add(stored);
        _ = Constructor(holder, Public, null, Input("x", Integer));
        return model.Analyze(new PurityAnalyzer(), initializer, [holder], holder, stored);
    }

    public IReadOnlyList<Diagnostic> StaticFieldInitializerLambda(Func<FunctionType, LambdaExpression> lambda)
    {
        var holder = HandBuiltModel.Class("Holder");
        var reader = Function(pure: true, Integer);
        var initializer = lambda(reader);
        var stored = Field(holder, "R", reader, Static with { IsReadonly = true });
        stored.Initializer = initializer;
        return model.Analyze(new PurityAnalyzer(), initializer, [holder], holder, stored);
    }

    public IReadOnlyList<Diagnostic> InstanceFieldInitializerLambda(Func<FunctionType, LambdaExpression> lambda)
    {
        var holder = HandBuiltModel.Class("Holder");
        var reader = Function(pure: true, Integer);
        var initializer = lambda(reader);
        var stored = Field(holder, "R", reader, Readonly);
        stored.Initializer = initializer;
        _ = Constructor(holder, Public, null, Input("x", Integer));
        return model.Analyze(new PurityAnalyzer(), initializer, [holder], holder, stored);
    }

    public IReadOnlyList<Diagnostic> LambdasPassedThroughAParamsParameter(Func<FunctionType, LambdaExpression> first)
    {
        var reader = Function(pure: true, Integer);
        var rs = Input("rs", Array(reader));
        rs.Parameter!.IsFlattened = true;
        var pick = Method(probe, "Pick", reader, Static, Returning(HandBuiltModel.Literal(reader)), rs);
        var r = new LocalVariable("r", reader);
        var run = Method(probe, "Run", unit, Static, HandBuiltModel.Block(Declare(r, Call(pick, null, first(reader), QuietLambda(reader)))));
        return Judge(new PurityAnalyzer(), run);
    }

    public IReadOnlyList<Diagnostic> PureMethodIteratesAnArrayParameter(bool flattened)
    {
        var reader = Function(pure: true, Integer);
        var rs = Input("rs", Array(reader));
        rs.Parameter!.IsFlattened = flattened;
        var total = new LocalVariable("total", Integer);
        var r = new LocalVariable("r", reader);
        var sum = Method(probe, "Sum", Integer, PureStatic, HandBuiltModel.Block(
            Declare(total, Lit(0)),
            new ForEachStatement(r, Ref(rs), HandBuiltModel.Block(Set(Ref(total), Sum(Ref(total), Invoke(r))))),
            Return(Ref(total))), rs);
        return Judge(new PurityAnalyzer(), sum);
    }

    public IReadOnlyList<Diagnostic> ImplicitCloneOfAnExternalObject()
    {
        var (quiet, stored) = Quiet();
        var pool = HandBuiltModel.Class("Pool");
        var sharedQuiet = Field(pool, "Shared", quiet, Static with { IsReadonly = true });
        var c = new LocalVariable("c", quiet) { Ownership = OwnershipKind.Owned };
        var peek = Method(probe, "Peek", Integer, PureStatic, HandBuiltModel.Block(Declare(c, new CloneExpression(Node(), StaticRead(sharedQuiet))), Return(Access(Ref(c), stored))));
        return Judge(new PurityAnalyzer(), peek);
    }

    public IReadOnlyList<Diagnostic> ImplicitCloneOfAFrozenInputThroughACloneReadingOnlyItsSource()
    {
        var (quiet, stored) = Quiet();
        var b = Input("b", quiet, OwnershipKind.Frozen);
        var c = new LocalVariable("c", quiet) { Ownership = OwnershipKind.Owned };
        var take = Method(probe, "Take", Integer, PureStatic, HandBuiltModel.Block(
            Declare(c, new CloneExpression(Node(), Ref(b))),
            Set(Access(Ref(c), stored), Lit(5)),
            Return(Access(Ref(c), stored))), b);
        return Judge(new PurityAnalyzer(), take);
    }

    public LambdaExpression WritingLambda(FunctionType type)
    {
        return new LambdaExpression(Node(), [], null, HandBuiltModel.Block(Set(StaticRead(Ticks), Lit(1)), Return(Lit(1))), false, type);
    }

    public LambdaExpression QuietLambda(FunctionType type)
    {
        return new LambdaExpression(Node(), [], Lit(1), null, false, type);
    }

    public ClassType Plain()
    {
        var plain = HandBuiltModel.Class("Plain");
        _ = Field(plain, "V", Integer, Public);
        return plain;
    }

    public ClassType Seeded(string name, Expression initializer)
    {
        var seeded = HandBuiltModel.Class(name);
        var stored = Field(seeded, "N", Integer, Public);
        stored.Initializer = initializer;
        _ = Field(seeded, "P", pt, Public);
        return seeded;
    }

    private (ClassType Type, Field N) Quiet()
    {
        var quiet = HandBuiltModel.Class("Quiet");
        var stored = Field(quiet, "N", Integer, Public);
        _ = Constructor(quiet, Pure);
        var seed = Input("n", Integer);
        var seeding = Constructor(quiet, Pure, HandBuiltModel.Block(Set(Bare(stored), Ref(seed))), seed);
        quiet.MethodsList.Add(new Method("Clone", quiet, [], Public)
        {
            DeclaringType = quiet,
            ReturnOwnership = OwnershipKind.Owned,
            Body = Returning(New(quiet, seeding, Bare(stored))),
        });
        return (quiet, stored);
    }

    private ConstructedType Array(IMistType element)
    {
        return model.Interner.GetOrCreateConstructedType(model.Type("Array<,>"), [element, model.Interner.GetOrCreateUnknownValue(Integer)]);
    }

    private ClassType Primitive(string name)
    {
        var type = model.Type(name);
        type.Modifiers = new MemberModifiers { IsReadonly = true, IsIntrinsic = true };
        return type;
    }

    public FunctionType Function(bool pure, IMistType returns, params IMistType[] parameters)
    {
        return model.Interner.GetOrCreateFunctionType(parameters, returns, pure);
    }

    public IReadOnlyList<Diagnostic> Judge(IProgramAnalyzer analyzer, Method member, params MistType[] types)
    {
        return model.Analyze(analyzer, member.Body, types, member.DeclaringType, member);
    }

    private static Field Field(ConcreteType owner, string name, IMistType type, MemberModifiers modifiers, OwnershipKind ownership = OwnershipKind.Unrestricted)
    {
        var field = new Field(name, type, ownership, modifiers) { DeclaringType = owner };
        owner.FieldsList.Add(field);
        return field;
    }

    private static Constructor Constructor(ConcreteType owner, MemberModifiers modifiers, Block? body = null, params LocalVariable[] inputs)
    {
        var constructor = new Constructor(owner.Name, owner, [.. inputs.Select(input => input.Parameter!)], modifiers)
        {
            DeclaringType = owner,
            Body = body ?? HandBuiltModel.Block(),
        };
        owner.ConstructorsList.Add(constructor);
        return constructor;
    }

    private static Method Method(MemberType owner, string name, IMistType returns, MemberModifiers modifiers, Block? body, params LocalVariable[] inputs)
    {
        var method = new Method(name, returns, [.. inputs.Select(input => input.Parameter!)], modifiers) { DeclaringType = owner, Body = body };
        owner.MethodsList.Add(method);
        return method;
    }

    private static LocalVariable Input(string name, IMistType type, OwnershipKind ownership = OwnershipKind.Unrestricted)
    {
        return new LocalVariable(name, type) { Ownership = ownership, Parameter = new Parameter(name, type, new ParameterModifier(false, false, ownership)) };
    }

    private static SyntaxNode Node()
    {
        return HandBuiltModel.Node();
    }

    public LiteralExpression Lit(long value)
    {
        return HandBuiltModel.Literal(Integer, value);
    }

    private static LocalReferenceExpression Ref(LocalVariable local)
    {
        return new LocalReferenceExpression(Node(), local);
    }

    private static FieldReferenceExpression Bare(Field field)
    {
        return new FieldReferenceExpression(Node(), field);
    }

    private static MemberAccessExpression Access(Expression receiver, Field field)
    {
        return new MemberAccessExpression(Node(), receiver, field.Name, field.Type, member: new FieldResult(field, receiver.Type, []));
    }

    private static MemberAccessExpression AccessProperty(Expression receiver, Property property)
    {
        return new MemberAccessExpression(Node(), receiver, property.Name, property.Type, member: new PropertyResult(property, receiver.Type, []));
    }

    public static MemberAccessExpression StaticRead(Field field)
    {
        var owner = field.DeclaringType!;
        return new MemberAccessExpression(Node(), new TypeReferenceExpression(Node(), owner), field.Name, field.Type, member: new FieldResult(field, owner, []));
    }

    public static ExpressionStatement Set(Expression target, Expression value)
    {
        return new ExpressionStatement(new AssignmentExpression(Node(), target, value, target.Type));
    }

    private static ExpressionStatement Statement(Expression expression)
    {
        return new ExpressionStatement(expression);
    }

    private static LocalDeclarationStatement Declare(LocalVariable local, Expression initializer)
    {
        return new LocalDeclarationStatement(local, initializer);
    }

    private LocalDeclarationStatement FreshBag(LocalVariable local)
    {
        return Declare(local, New(bag, bagConstructor));
    }

    private static ReturnStatement Return(Expression value)
    {
        return new ReturnStatement(value, value.Type);
    }

    private static Block Returning(Expression value)
    {
        return HandBuiltModel.Block(Return(value));
    }

    private BinaryExpression Sum(Expression left, Expression right)
    {
        return new BinaryExpression(Node(), left, BinaryOperatorKind.Add, right, Integer) { Operator = plus };
    }

    private static NewExpression New(ConcreteType type, Constructor? constructor, params Expression[] arguments)
    {
        return new NewExpression(Node(), type, arguments, constructor, [], constructor is null ? null : [.. constructor.ParametersList.Select(parameter => parameter.Type)]);
    }

    private static InvocationExpression Call(Method method, Expression? receiver, params Expression[] arguments)
    {
        Expression callee = receiver is null
            ? new MethodReferenceExpression(Node(), method)
            : new MemberAccessExpression(Node(), receiver, method.Name, method.ReturnType);
        return new InvocationExpression(Node(), callee, arguments, method.ReturnType, method, [.. method.ParametersList.Select(parameter => parameter.Type)]);
    }

    private InvocationExpression Invoke(LocalVariable function)
    {
        return new InvocationExpression(Node(), Ref(function), [], Integer, null, []);
    }
}