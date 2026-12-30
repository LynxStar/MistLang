using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Helpers;

internal sealed class CallFragments
{
    private static MemberModifiers Public => DeclarationFragments.Public;

    public BindingFragments Fragment { get; } = new();

    public IMistType Int => Type("Int32");

    public IMistType String => Type("String");

    public IMistType Void => Type("Void");

    public HandBuiltModel Built => Fragment.Built;

    public IMistType Type(string name)
    {
        return Built.Type(name);
    }

    public ClassType Class(string name, MistType? baseType = null)
    {
        var type = HandBuiltModel.Class(name, baseType);
        Fragment.Register(type);
        return type;
    }

    public static TypeParameter Parameter(MemberType owner, string name)
    {
        var parameter = new TypeParameter(name, owner.TypeParametersList.Count, owner.Scope, owner);
        owner.TypeParametersList.Add(parameter);
        return parameter;
    }

    public static Method Method(MemberType owner, string name, IMistType result, bool isStatic, params IMistType[] inputs)
    {
        var method = new Method(name, result, inputs.Select((type, index) => new Parameter($"p{index}", type)).ToList(),
            Public with { IsStatic = isStatic })
        {
            Scope = new MethodScope(owner.Scope),
            DeclaringType = owner,
            DeclarationNode = ParsedSyntax.Parse($"void {name}();", MistParser.WithPositions.ParseMethodDeclaration),
        };
        owner.MethodsList.Add(method);
        return method;
    }

    public static Method Generic(MemberType owner, string name, bool isStatic, string[] names,
        Func<TypeParameter[], IMistType> result, Func<TypeParameter[], IMistType[]> inputs)
    {
        var scope = new MethodScope(owner.Scope);
        var parameters = names.Select((parameter, index) => new TypeParameter(parameter, index, scope, null)).ToArray();
        var method = new Method(name, result(parameters), inputs(parameters).Select((type, index) => new Parameter($"p{index}", type)).ToList(),
            Public with { IsStatic = isStatic })
        {
            Scope = scope,
            DeclaringType = owner,
            DeclarationNode = ParsedSyntax.Parse($"void {name}();", MistParser.WithPositions.ParseMethodDeclaration),
        };
        method.TypeParametersList.AddRange(parameters);
        owner.MethodsList.Add(method);
        return method;
    }

    public static Constructor Constructor(ConcreteType owner, params IMistType[] inputs)
    {
        var name = owner.Name.Split('<')[0];
        var ctor = new Constructor(owner.Name, owner, inputs.Select((type, index) => new Parameter($"p{index}", type)).ToList(), Public)
        {
            DeclaringType = owner,
            DeclarationNode = ParsedSyntax.Parse($"{name}() {{ }}", MistParser.WithPositions.ParseConstructorDeclaration),
        };
        owner.ConstructorsList.Add(ctor);
        return ctor;
    }

    public static Indexer Indexer(MemberType owner, IMistType input, IMistType result, bool writable = false)
    {
        var indexer = new Indexer(result, [new Parameter("key", input)], Public)
        {
            DeclaringType = owner,
            DeclarationNode = ParsedSyntax.Parse("int this[int key] { get; }", MistParser.WithPositions.ParseIndexerDeclaration),
            Getter = new PropertyAccessor(),
            Setter = writable ? new PropertyAccessor() : null,
        };
        owner.IndexersList.Add(indexer);
        return indexer;
    }

    public static Property Property(MemberType owner, string name, IMistType type)
    {
        var property = new Property(name, type, Public) { DeclaringType = owner, Getter = new PropertyAccessor() };
        owner.PropertiesList.Add(property);
        return property;
    }

    public void Local(string name, IMistType type)
    {
        _ = Fragment.Local(name, type);
    }

    public T Bind<T>(string expression) where T : Expression
    {
        return Assert.IsType<T>(ExpressionBinder.BindExpression(ParsedSyntax.Expression(expression), Fragment.Binding, Fragment.Builder));
    }

    public Expression BindPostfix(string text)
    {
        return PostfixBinder.BindPostfix(ParsedSyntax.Postfix(text), Fragment.Binding, Fragment.Builder);
    }

    public LocalDeclarationStatement Declare(string text)
    {
        return Assert.IsType<LocalDeclarationStatement>(StatementBinder.BindStatement(ParsedSyntax.Statement(text), Fragment.Binding, Fragment.Builder));
    }

    public T Initializer<T>(string text) where T : Expression
    {
        return Assert.IsType<T>(Declare(text).Initializer);
    }

    public void BindStatements(string text)
    {
        var block = Assert.IsType<BlockStatementStatementNode>(ParsedSyntax.Statement($"{{ {text} }}")).BlockStatement;
        _ = BodyBinder.BindStatementList(block, block.Statements, Fragment.Scope, Fragment.Binding, Fragment.Builder);
    }

    public IEnumerable<Diagnostic> Errors(string? id = null)
    {
        return Fragment.Diagnostics.Admitted.Where(diagnostic =>
            diagnostic.Severity == DiagnosticSeverity.Error && (id is null || diagnostic.Number.Value == id));
    }

    public UnionType Optional(IMistType type)
    {
        return new UnionType([type, Void]);
    }

    public IMistType Array(IMistType type)
    {
        var array = Built.Type("Array<,>");
        Fragment.Register(array);
        return Built.Interner.GetOrCreateConstructedType(array, [type, Built.Interner.GetOrCreateUnknownValue(Int)]);
    }

    public static Parameter Ref(string name, IMistType type)
    {
        return new Parameter(name, type, new ParameterModifier(false, true, OwnershipKind.Unrestricted));
    }
}