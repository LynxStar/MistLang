using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class AbsentArgumentTests
{
    private readonly HandBuiltModel built = new();
    private readonly StructType number = HandBuiltModel.Struct("Number");
    private readonly ClassType text = HandBuiltModel.Class("Text");

    [Theory]
    [InlineData("Has<Number>(void)", true)]
    [InlineData("Has<Number>(maybe)", true)]
    [InlineData("Has<Number | Text>(void)", true)]
    [InlineData("Has<Number> as a function", true)]
    [InlineData("Has<Number>(number)", false)]
    [InlineData("Has<Text>(void)", false)]
    [InlineData("Has<Number?>(void)", false)]
    [InlineData("Has<Text> as a function", false)]
    public void AnExtensionMethodIsCopiedWhereAUseHandsItAnAbsenceItsClosingCannotHold(string use, bool isCopied)
    {
        var has = OptionalTaker();
        var maybe = Optional(number);
        var either = built.Interner.GetOrCreateUnionType([number, text]);
        Expression value = use switch
        {
            "Has<Number>(void)" => Call(has, number, Nothing(number)),
            "Has<Number>(maybe)" => Call(has, number, HandBuiltModel.Literal(maybe)),
            "Has<Number | Text>(void)" => Call(has, either, Nothing(either)),
            "Has<Number> as a function" => Group(has, number),
            "Has<Number>(number)" => Call(has, number, HandBuiltModel.Literal(number)),
            "Has<Text>(void)" => Call(has, text, Nothing(text)),
            "Has<Number?>(void)" => Call(has, maybe, Nothing(maybe)),
            _ => Group(has, text),
        };

        Assert.Equal(isCopied, Copies(has, Caller("Main", value)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AGenericCallerHandingOnAbsenceNeedsTheCopyWhateverClosesIt(bool closesAtValue)
    {
        var has = OptionalTaker();
        var relay = Caller("Relay");
        var own = new TypeParameter("V", 0, relay.Scope!, null) { DeclaringMethod = relay };
        relay.TypeParametersList.Add(own);
        relay.Body!.Statements = [Statement(Call(has, own, Nothing(own)))];
        built.Model.GenericCalls.Record(relay, [closesAtValue ? number : text]);

        Assert.True(Copies(has, relay));
    }

    private bool Copies(Method method, params Method[] callers)
    {
        var program = HandBuiltModel.Class("Program");
        program.MethodsList.AddRange(callers);
        var unit = new CompilationUnit { SourcePath = "hand-built.mist" };
        unit.Types.Add(program);
        unit.Extensions.Add(method.DeclaringBlock!);
        built.Model.AddSelfAssembly("Probe").CompilationUnits.Add(unit);

        using var specialization = UnionSpecialization.Enter(built.Model, new DiagnosticBag(PipelineStage.Backend));

        return UnionSpecialization.Specializes(method);
    }

    private Method OptionalTaker()
    {
        var block = new ExtensionBlock("self", "Probe", new Scope(null), null) { ResolvedReceiverType = text };
        var own = new TypeParameter("T", 0, block.Scope, null);
        var method = new Method("Has", text, [new Parameter("value", Optional(own))], DeclarationFragments.Public) { DeclaringBlock = block };
        own.DeclaringMethod = method;
        method.TypeParametersList.Add(own);
        block.MethodsList.Add(method);
        return method;
    }

    private Method Caller(string name, params Expression[] values)
    {
        return new Method(name, text, [], DeclarationFragments.Public with { IsStatic = true })
        {
            Scope = new MethodScope(new Scope(null)),
            Body = HandBuiltModel.Block([.. values.Select(Statement)]),
        };
    }

    private InvocationExpression Call(Method method, IMistType closing, Expression argument)
    {
        built.Model.GenericCalls.Record(method, [closing]);
        var access = new MemberAccessExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(text), method.Name, text, [closing]);
        return new InvocationExpression(HandBuiltModel.Node(), access, [argument], text, method, null);
    }

    private FunctionReferenceExpression Group(Method method, IMistType closing)
    {
        built.Model.GenericCalls.Record(method, [closing]);
        var type = built.Interner.GetOrCreateFunctionType([Optional(closing)], text);
        return new FunctionReferenceExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(text), method, type) { TypeArguments = [closing] };
    }

    private VoidLiteralExpression Nothing(IMistType closing)
    {
        return new VoidLiteralExpression(HandBuiltModel.Node(), VoidReading.Absence, Optional(closing));
    }

    private UnionType Optional(IMistType type)
    {
        return Assert.IsType<UnionType>(built.Interner.GetOrCreateUnionType([built.Type("Void"), type]));
    }

    private static ExpressionStatement Statement(Expression value)
    {
        return new ExpressionStatement(value);
    }
}