using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Helpers;

internal sealed partial class PuritySpecFragments
{
    public IReadOnlyList<Diagnostic> Refined(bool stable, Func<ClassType, Field, Expression> both)
    {
        var jar = HandBuiltModel.Class("Jar");
        var a = Field(jar, "A", Integer, isReadonly: stable);
        var property = new Property("Both", Integer, Public) { DeclaringType = jar, Getter = new PropertyAccessor { Body = Returning(both(jar, a)) } };
        jar.PropertiesList.Add(property);
        var predicate = new PropertyPattern(Node(), jar,
        [
            new PropertySubpattern(
                Node(37), "Both", new ComparisonPattern(Node(), Integer, ComparisonKind.GreaterThan, Number(1)), Integer, new PropertyResult(property, jar, [])),
        ]);
        var rich = new TypeAlias("Rich", "Probe", new Scope(null), null, DeclarationFragments.At<TypeAliasDeclarationNode>())
        {
            AliasedType = new RefinedType(jar, Node(), "Rich") { Predicate = predicate },
            Modifiers = Public,
        };
        return model.Analyze(new DeclarationShapeAnalyzer(), types: [jar, rich]);
    }

    public InvocationExpression Sum(ClassType jar, MemberModifiers modifiers, Expression value)
    {
        return Call(Method(jar, "Sum", Integer, modifiers, Returning(value)));
    }

    public Field B(ClassType jar)
    {
        return Field(jar, "B", Integer, isReadonly: true);
    }

    public Method Twice(ClassType jar)
    {
        var n = Input("n", Integer);
        return Method(jar, "Twice", Integer, Public, Returning(Arithmetic(Ref(n), BinaryOperatorKind.Multiply, Number(2))), n);
    }
}