using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

internal sealed class OptionalLambdaFragments
{
    public BindingFragments Binding { get; } = new();

    public FunctionType Signature { get; }

    public IMistType Target { get; }

    private string TargetText { get; }

    public OptionalLambdaFragments(string spelling = "suffix", bool pure = false)
    {
        Signature = Binding.Built.Interner.GetOrCreateFunctionType([Binding.Built.Type("String")], Binding.Built.Type("String"), pure);
        var optional = Binding.Built.Interner.GetOrCreateUnionType([Signature, Binding.Built.Type("Void")]);
        RegisterAlias("Transform", Signature);
        RegisterAlias("MaybeTransform", optional);
        var alias = new TypeAlias("Optional<>", "Probe", Binding.Types, null, new TypeAliasDeclarationNode());
        var parameter = new TypeParameter("T", 0, alias.Scope, null);
        alias.TypeParametersList.Add(parameter);
        alias.AliasedType = new UnionType([parameter, Binding.Built.Type("Void")]);
        Binding.Register(alias);

        var function = pure ? "pure func<String, String>" : "func<String, String>";
        TargetText = spelling switch
        {
            "union" => $"{function} | void",
            "alias" => "MaybeTransform",
            "optional-alias" => "Optional<Transform>",
            "suffix" => $"{function}?",
            _ => function,
        };
        Target = Binding.Builder.Resolver.Resolve(ParsedSyntax.Parse(TargetText, MistParser.WithPositions.ParseTypeReference), Binding.Scope);
    }

    private void RegisterAlias(string name, IMistType type)
    {
        Binding.Register(new TypeAlias(name, "Probe", Binding.Types, null, new TypeAliasDeclarationNode()) { AliasedType = type });
    }

    public static string LambdaText(bool block, string result = "x", string head = "x")
    {
        return block ? $"{head} => {{ return {result}; }}" : $"{head} => {result}";
    }

    public static LambdaFormExpressionNode Lambda(bool block, ExpressionNode? result = null, bool local = false)
    {
        var syntax = (LambdaFormExpressionNode)ParsedSyntax.Expression(LambdaText(block, head: local ? "local x" : "x"));
        if(result is not null && syntax.Lambda is BlockLambdaLambdaExpressionNode body)
        {
            ((ReturnStatementStatementNode)body.Body.Statements[0]).ReturnStatement.Value = result;
        }
        else if(result is not null)
        {
            ((ExpressionLambdaLambdaExpressionNode)syntax.Lambda).Body = result;
        }

        return syntax;
    }

    public Expression BindAt(string site, string lambda)
    {
        var f = Binding;
        switch(site)
        {
            case "local":
                var statement = StatementBinder.BindStatement(ParsedSyntax.Statement($"{TargetText} transform = {lambda};"), f.Binding, f.Builder);
                var declaration = (LocalDeclarationStatement)statement;
                return declaration.Initializer!;

            case "assignment":
                _ = f.Local("transform", Target);
                var assignment = ParsedSyntax.Expression($"transform = {lambda}");
                return ((AssignmentExpression)ExpressionBinder.BindExpression(assignment, f.Binding, f.Builder)).Value;

            case "field":
                var owner = HandBuiltModel.Class("Holder");
                var field = new Field("transform", Target, OwnershipKind.Unrestricted, new MemberModifiers())
                {
                    DeclaringType = owner,
                    Initializer = new UnresolvedExpression(ParsedSyntax.Expression(lambda)),
                };
                field.Initializer = BodyBinder.BindInitializer(field.Initializer, field.Type, owner.Scope, f.Builder);
                return field.Initializer!;

            case "return":
                var body = new Block(ParsedSyntax.Block($"{{ return {lambda}; }}"));
                var method = new Method("MakeTransform", Target, [], new MemberModifiers()) { Scope = f.Scope, Body = body };
                BodyBinder.BindDelegate(method, f.Builder);
                return ((ReturnStatement)body.Statements[0]).Value!;

            case "argument":
                var api = HandBuiltModel.Class("Api");
                _ = BindingFragments.Member(api, "Apply", f.Built.Type("String"), Target);
                _ = f.Local("api", api);
                var call = PostfixBinder.BindPostfix(ParsedSyntax.Postfix($"api.Apply({lambda})"), f.Binding, f.Builder);
                return ((InvocationExpression)call).Arguments[0];

            default:
                throw new ArgumentOutOfRangeException(nameof(site));
        }
    }
}