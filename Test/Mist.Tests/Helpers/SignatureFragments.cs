using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Helpers;

// A whole program made by hand for the signature pass: every member added here is a body of the scope the pass is
// handed, and a promise is what the test says purity inferred, so no other analysis runs.
internal sealed class SignatureFragments
{
    private readonly List<MistType> types = [];
    private readonly List<SourceRoot> bodies = [];
    private readonly Dictionary<object, Promise> promised = new(ReferenceEqualityComparer.Instance);

    public SignatureFragments()
    {
        types.AddRange([.. U.F.Types, U.Gauge, U.Meter, U.Blade, N.Conn]);
        Fetch = Reader("Fetch", Run(OwnedSlotFragments.Access(UsesFragments.Ref(Held(out var read)), N.Conn.FieldsList[0])), read);
        Bump = Reader("Bump", Run(StoreFragments.Assign(OwnedSlotFragments.Access(UsesFragments.Ref(Held(out var written)), N.Conn.FieldsList[0]), HandBuiltModel.Literal(U.F.Int32, 1L))), written);
        Look = Static("Look", HandBuiltModel.Block(), UsesFragments.Taking("frozen", U.F.Engine));
        Sink = Static("Sink", HandBuiltModel.Block(), UsesFragments.Taking("owned", U.Gauge));
    }

    public NestedFragments N { get; } = new();

    public UsesFragments U => N.U;

    public Method Fetch { get; }

    public Method Bump { get; }

    public Method Look { get; }

    public Method Sink { get; }

    public ThisExpression This => new(HandBuiltModel.Node(), U.Gauge);

    public static ExpressionStatement Run(Expression expression)
    {
        return new ExpressionStatement(expression);
    }

    public static ExpressionStatement Reads(Field field)
    {
        return Run(OwnedSlotFragments.Access(new ThisExpression(HandBuiltModel.Node(), field.DeclaringType!), field));
    }

    public ExpressionStatement Writes(Field field)
    {
        return Run(StoreFragments.Assign(OwnedSlotFragments.Access(new ThisExpression(HandBuiltModel.Node(), field.DeclaringType!), field), HandBuiltModel.Literal(U.F.Int32, 1L)));
    }

    public static ExpressionStatement Calls(Method method, Expression? receiver = null, params Expression[] arguments)
    {
        return Run(UsesFragments.Call(method, receiver, arguments));
    }

    public T Typed<T>(T type)
        where T : MistType
    {
        types.Add(type);
        return type;
    }

    public ClassType Owned(string name, MistType? baseType = null)
    {
        var type = Typed(OwnedSlotFragments.Class(name, new MemberModifiers { IsOwned = true }));
        type.BaseType = baseType;
        return type;
    }

    public Method Method(MemberType owner, string name, IMistType returns, Block? body, MemberModifiers modifiers = default, params Parameter[] parameters)
    {
        var method = new Method(name, returns, [.. parameters], modifiers) { DeclaringType = owner, Body = body };
        owner.MethodsList.Add(method);
        Rooted(body, owner, method);
        return method;
    }

    public Method On(string name, params Statement[] body)
    {
        return Method(U.Gauge, name, U.F.Int32, HandBuiltModel.Block(body));
    }

    public Method Static(string name, Block body, params Parameter[] parameters)
    {
        return Method(U.Gauge, name, U.F.Int32, body, new MemberModifiers { IsStatic = true }, parameters);
    }

    public Constructor Constructor(ConcreteType owner, params Statement[] body)
    {
        var constructor = new Constructor(owner.Name, owner, [], DeclarationFragments.Public) { DeclaringType = owner, Body = HandBuiltModel.Block(body) };
        owner.ConstructorsList.Add(constructor);
        Rooted(constructor.Body, owner, constructor);
        return constructor;
    }

    public Property Property(MemberType owner, string name, object? getter, object? setter = null, MemberModifiers modifiers = default)
    {
        var property = new Property(name, U.F.Int32, modifiers) { DeclaringType = owner, Getter = Accessor(getter), Setter = setter is null ? null : Accessor(setter) };
        owner.PropertiesList.Add(property);
        Rooted((object?)property.Getter?.Body ?? property.Getter?.ExpressionBody, owner, property);
        Rooted((object?)property.Setter?.Body ?? property.Setter?.ExpressionBody, owner, property);
        return property;
    }

    public Field Initialized(ConcreteType owner, string name, Expression initializer)
    {
        var field = OwnedSlotFragments.Hold(owner, name, initializer.Type);
        field.Initializer = initializer;
        Rooted(initializer, owner, field);
        return field;
    }

    public void Promises(object member, Promise promise)
    {
        promised[member] = promise;
    }

    public SignaturePass Solve()
    {
        return SignaturePass.Solve(new AnalysisScope(types, bodies, [], []), U.F.Model.Interner, new CloneDerivation(types), member => promised.GetValueOrDefault(member));
    }

    private static PropertyAccessor Accessor(object? body)
    {
        return body switch
        {
            Block block => new PropertyAccessor { Body = block },
            Expression expression => new PropertyAccessor { ExpressionBody = expression },
            _ => new PropertyAccessor { IsAuto = true },
        };
    }

    private Method Reader(string name, Statement reads, LocalVariable clause)
    {
        var method = Static(name, HandBuiltModel.Block(reads));
        method.ContextBindingsList.Add(new ContextBinding(clause.Type, clause.Name));
        return method;
    }

    private LocalVariable Held(out LocalVariable clause)
    {
        return clause = new LocalVariable("conn", N.Conn) { IsContextBound = true, IsClauseBound = true };
    }

    private void Rooted(object? root, MemberType owner, object member)
    {
        if(root is not null)
        {
            bodies.Add(new SourceRoot(root, owner, MistAssembly.Synthetic, member));
        }
    }
}