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

public enum PurityPromise
{
    Pure,
    Local,
    LocalReadonly,
}

public abstract class PurityJudgeFixture
{
    private protected const string Writes = "MIST0137";
    private protected const string ReadsMutable = "MIST0138";
    private protected const string CallsImpure = "MIST0139";
    private protected const string ReadsArgument = "MIST0140";
    private protected const string StoresUnowned = "MIST0141";

    private static readonly MemberModifiers Public = new() { Accessibility = Accessibility.Public };
    private static readonly MemberModifiers Pure = Public with { IsPure = true, IsReadonly = true };
    private static readonly MemberModifiers Local = Public with { IsLocal = true };
    private static readonly MemberModifiers LocalReadonly = Local with { IsReadonly = true };
    private static readonly MemberModifiers Readonly = Public with { IsReadonly = true };
    private static readonly MemberModifiers Static = Public with { IsStatic = true };

    private readonly HandBuiltModel model = new();
    private protected readonly ClassType integer;
    private protected readonly ClassType text;
    private protected readonly ClassType unit;
    private protected readonly ConstructedType integers;
    private readonly Operator plus;
    private protected readonly ClassType host = HandBuiltModel.Class("Host");
    private protected readonly ClassType bag = HandBuiltModel.Class("Bag");
    private protected readonly ClassType hoard = Owned("Hoard");
    private protected readonly ClassType keeper = Owned("Keeper");
    private protected readonly ClassType vault = Owned("Vault");
    private protected readonly ClassType vec = HandBuiltModel.Class("Vec");
    private protected readonly StructType pt = HandBuiltModel.Struct("Pt");
    private protected readonly ClassType holder = HandBuiltModel.Class("Holder");
    private protected readonly ClassType loud = HandBuiltModel.Class("Loud");
    private protected readonly ClassType res = HandBuiltModel.Class("Res");
    private readonly ClassType globals = HandBuiltModel.Class("Globals");
    private protected readonly Field count;
    private protected readonly Field seed;
    private protected readonly Field mine;
    private protected readonly Field shared;
    private protected readonly Field stored;
    private protected readonly Field axis;
    private protected readonly Field coordinate;
    private protected readonly Field item;
    private protected readonly Field hoarded;
    private protected readonly Field vaulted;
    private protected readonly Field caption;
    private protected readonly Field point;
    private protected readonly Field holderNumber;
    private protected readonly Field volume;
    private protected readonly Field counter;
    private protected readonly Field limit;
    private protected readonly Field pool;
    private readonly Constructor bagConstructor;
    private protected readonly Constructor hoardConstructor;
    private protected readonly Constructor vecConstructor;
    private protected readonly Constructor loudConstructor;
    private protected readonly Method bagAdd;
    private protected readonly Method bagSize;
    private protected readonly Method bagPeek;
    private protected readonly Method bagPoke;
    private protected readonly Method hoardAdd;
    private protected readonly Method hoardSize;
    private protected readonly Method hoardPeek;
    private protected readonly Method hoardPoke;
    private protected readonly Method hostAdd;
    private protected readonly Method hostSize;
    private protected readonly Method hostPeek;
    private protected readonly Method hostPoke;
    private protected readonly Method doubled;
    private protected readonly Method stash;
    private protected readonly Method label;

    private protected PurityJudgeFixture()
    {
        integer = Primitive("Int32");
        text = Primitive("String");
        unit = Primitive("Void");
        integers = model.Interner.GetOrCreateConstructedType(model.Type("Array<,>"), [integer, model.Interner.GetOrCreateUnknownValue(integer)]);
        plus = new Operator(OperatorKind.Plus, integer, [new Parameter("a", integer), new Parameter("b", integer)], Pure with { IsStatic = true, IsIntrinsic = true })
        {
            DeclaringType = integer,
        };
        integer.OperatorsList.Add(plus);
        counter = Field(globals, "Counter", integer, Static);
        limit = Field(globals, "Limit", integer, Static with { IsReadonly = true });
        pool = Field(globals, "Pool", bag, Static with { IsReadonly = true });
        stored = Field(bag, "Count", integer, Public);
        bagConstructor = Constructor(bag, Pure);
        (bagAdd, bagSize, bagPeek, bagPoke) = Counting(bag, stored);
        hoarded = Field(hoard, "Count", integer, Public);
        hoardConstructor = Constructor(hoard, Pure);
        (hoardAdd, hoardSize, hoardPeek, hoardPoke) = Counting(hoard, hoarded);
        axis = Field(vec, "X", integer, Readonly);
        vec.Modifiers = Pure;
        var start = Input("x", integer);
        vecConstructor = Constructor(vec, Pure, HandBuiltModel.Block(Set(Bare(axis), Ref(start))), start);
        doubled = Method(vec, "Doubled", integer, Pure, Returning(Sum(Bare(axis), Bare(axis))));
        coordinate = Field(pt, "X", integer, Public);
        item = Field(holder, "Item", bag, Public);
        caption = Field(holder, "Text", text, Public);
        point = Field(holder, "P", pt, Public);
        holderNumber = Field(holder, "N", integer, Public);
        vaulted = Field(vault, "Item", hoard, Public);
        var lent = Input("b", hoard, OwnershipKind.Borrowed);
        stash = Method(vault, "Keep", unit, Local, HandBuiltModel.Block(Set(Bare(vaulted), Ref(lent))), lent);
        var labelled = Input("s", text);
        label = Method(holder, "Label", unit, Local, HandBuiltModel.Block(Set(Bare(caption), Ref(labelled))), labelled);
        volume = Field(loud, "V", integer, Public);
        loudConstructor = Constructor(loud, Public, HandBuiltModel.Block(Set(StaticRead(counter), Lit(1))));
        _ = Method(res, "Drop", unit, Public, HandBuiltModel.Block(Set(StaticRead(counter), Lit(1))));
        count = Field(host, "Count", integer, Public);
        seed = Field(host, "Fixed", integer, Readonly);
        mine = Field(keeper, "Mine", hoard, Public);
        shared = Field(host, "Shared", bag, Public);
        (hostAdd, hostSize, hostPeek, hostPoke) = Counting(host, count);
    }

    private protected void Judge(
        PurityPromise promise, string? expected, ClassType owner, IMistType returns,
        Block body, LocalVariable[] inputs, string? receiverNeeded = null)
    {
        var modifiers = promise switch
        {
            PurityPromise.Pure => Pure,
            PurityPromise.Local => Local,
            PurityPromise.LocalReadonly => LocalReadonly,
            _ => throw new ArgumentOutOfRangeException(nameof(promise)),
        };
        var method = Method(owner, "M", returns, modifiers, body, inputs);
        var findings = model.Analyze(new PurityAnalyzer(), body, [host, bag, hoard, keeper, vault, vec, pt, holder, loud, res, globals], owner, method);

        if(expected is null)
        {
            Assert.Empty(findings);
            return;
        }

        var finding = Assert.Single(findings);
        Assert.Equal(expected, finding.Number.Value);
        Assert.Contains(receiverNeeded ?? "'M'", finding.Message, StringComparison.Ordinal);
    }

    private (Method Add, Method Size, Method Peek, Method Poke) Counting(ClassType owner, Field tally)
    {
        var amount = Input("x", integer);
        var add = Method(owner, "Add", unit, Local, HandBuiltModel.Block(Set(Bare(tally), Sum(Bare(tally), Lit(1)))), amount);
        var size = Method(owner, "Size", integer, LocalReadonly, Returning(Bare(tally)));
        var peek = Method(owner, "Peek", integer, Readonly, Returning(Sum(Bare(tally), StaticRead(counter))));
        var poke = Method(owner, "Poke", unit, Public, HandBuiltModel.Block(Set(Bare(tally), Lit(0)), Set(StaticRead(counter), Lit(1))));
        return (add, size, peek, poke);
    }

    private static ClassType Owned(string name)
    {
        var type = HandBuiltModel.Class(name);
        type.Modifiers = new MemberModifiers { IsOwned = true };
        return type;
    }

    private ClassType Primitive(string name)
    {
        var type = model.Type(name);
        type.Modifiers = new MemberModifiers { IsReadonly = true, IsIntrinsic = true };
        return type;
    }

    private protected FunctionType Function(bool pure)
    {
        return model.Interner.GetOrCreateFunctionType([integer], integer, pure);
    }

    private static Field Field(ConcreteType owner, string name, IMistType type, MemberModifiers modifiers)
    {
        var field = new Field(name, type, OwnershipKind.Unrestricted, modifiers) { DeclaringType = owner };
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

    private protected static LocalVariable Input(string name, IMistType type, OwnershipKind ownership = OwnershipKind.Unrestricted)
    {
        return new LocalVariable(name, type) { Ownership = ownership, Parameter = new Parameter(name, type, new ParameterModifier(false, false, ownership)) };
    }

    private protected static SyntaxNode Node()
    {
        return HandBuiltModel.Node();
    }

    private protected LiteralExpression Lit(long value)
    {
        return HandBuiltModel.Literal(integer, value);
    }

    private protected static LocalReferenceExpression Ref(LocalVariable local)
    {
        return new LocalReferenceExpression(Node(), local);
    }

    private protected static FieldReferenceExpression Bare(Field field)
    {
        return new FieldReferenceExpression(Node(), field);
    }

    private protected static MemberAccessExpression Access(Expression receiver, Field field)
    {
        return new MemberAccessExpression(Node(), receiver, field.Name, field.Type, member: new FieldResult(field, receiver.Type, []));
    }

    private protected static MemberAccessExpression StaticRead(Field field)
    {
        var owner = field.DeclaringType!;
        return new MemberAccessExpression(Node(), new TypeReferenceExpression(Node(), owner), field.Name, field.Type, member: new FieldResult(field, owner, []));
    }

    private protected static ExpressionStatement Set(Expression target, Expression value)
    {
        return new ExpressionStatement(new AssignmentExpression(Node(), target, value, target.Type));
    }

    private protected static ExpressionStatement Statement(Expression expression)
    {
        return new ExpressionStatement(expression);
    }

    private protected static LocalDeclarationStatement Declare(LocalVariable local, Expression initializer)
    {
        return new LocalDeclarationStatement(local, initializer);
    }

    private protected LocalDeclarationStatement FreshBag(LocalVariable local)
    {
        return Declare(local, New(bag, bagConstructor));
    }

    private protected static ReturnStatement Return(Expression value)
    {
        return new ReturnStatement(value, value.Type);
    }

    private static Block Returning(Expression value)
    {
        return HandBuiltModel.Block(Return(value));
    }

    private protected BinaryExpression Sum(Expression left, Expression right)
    {
        return new BinaryExpression(Node(), left, BinaryOperatorKind.Add, right, integer) { Operator = plus };
    }

    private protected static NewExpression New(ConcreteType type, Constructor? constructor, params Expression[] arguments)
    {
        return new NewExpression(Node(), type, arguments, constructor, [], constructor is null ? null : [.. constructor.ParametersList.Select(parameter => parameter.Type)]);
    }

    private protected static InvocationExpression Call(Method method, Expression? receiver, params Expression[] arguments)
    {
        Expression callee = receiver is null
            ? new MethodReferenceExpression(Node(), method)
            : new MemberAccessExpression(Node(), receiver, method.Name, method.ReturnType);
        return new InvocationExpression(Node(), callee, arguments, method.ReturnType, method, [.. method.ParametersList.Select(parameter => parameter.Type)]);
    }

    private protected InvocationExpression Invoke(LocalVariable function, params Expression[] arguments)
    {
        return new InvocationExpression(Node(), Ref(function), arguments, integer, null, [integer]);
    }

    private protected IndexExpression Index(LocalVariable array)
    {
        return new IndexExpression(Node(), Ref(array), Lit(0), integer);
    }

    private protected ArrayLiteralExpression Elements(params long[] values)
    {
        return new ArrayLiteralExpression(Node(), integer, [.. values.Select(Lit)], integers);
    }

    private protected ForEachStatement Loop(LocalVariable element, LocalVariable collection, LocalVariable total)
    {
        return new ForEachStatement(element, Ref(collection), HandBuiltModel.Block(Set(Ref(total), Sum(Ref(total), Ref(element)))));
    }

    private protected InterpolatedStringExpression Interpolated(string prefix, Expression hole)
    {
        return new InterpolatedStringExpression(Node(), [new InterpolatedStringText(prefix), new InterpolatedStringHole(hole)], text);
    }
}