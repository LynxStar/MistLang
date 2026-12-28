using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Helpers;

internal sealed partial class PuritySpecFragments
{
    public IReadOnlyList<Diagnostic> Initialized(ConcreteType box, string name, Expression initializer, bool isStatic = false, bool constructed = false)
    {
        var field = Field(box, name, initializer.Type, isStatic: isStatic);
        field.Initializer = initializer;

        if(constructed)
        {
            _ = Constructor(box, Public, HandBuiltModel.Block(), Input("n", Integer));
        }

        return model.Analyze(new PurityAnalyzer(), types: [box]);
    }

    public IReadOnlyList<Diagnostic> Defaulted(string name, Expression value)
    {
        var box = Box();
        _ = Field(box, name, value.Type);
        _ = Constructor(box, Public, HandBuiltModel.Block(), Input("n", Integer));
        box.DefaultBlock = new DefaultBlock([new DefaultValueEntry(name, value)], new DefaultBlockDeclarationNode());
        return model.Analyze(new PurityAnalyzer(), types: [box]);
    }

    public IReadOnlyList<Diagnostic> PropertyInitialized(Expression initializer)
    {
        var box = Box();
        var property = AutoProperty(box, "N", Integer, settable: true);
        property.Initializer = initializer;
        return model.Analyze(new PurityAnalyzer(), types: [box]);
    }

    public NewExpression Vec()
    {
        var vec = HandBuiltModel.Class("Vec");
        vec.Modifiers = Pure;
        var x = Field(vec, "X", Integer, isReadonly: true);
        var seed = Input("x", Integer);
        var constructor = Constructor(vec, Pure, HandBuiltModel.Block(Set(Own(x), Ref(seed))), seed);
        return Alloc(vec, constructor, 37, Number(7));
    }

    public NewExpression Bag()
    {
        var bag = HandBuiltModel.Class("Bag");
        _ = Field(bag, "Count", Integer);
        return Alloc(bag, Constructor(bag, Pure, HandBuiltModel.Block()), 37);
    }

    public NewExpression Quiet()
    {
        var quiet = HandBuiltModel.Class("Quiet");
        var v = Field(quiet, "V", Integer);
        var seed = Input("v", Integer);
        var constructor = Constructor(quiet, Public, HandBuiltModel.Block(Set(Own(v), Ref(seed))), seed);
        return Alloc(quiet, constructor, 37, Number(7));
    }

    public NewExpression Loud()
    {
        var loud = HandBuiltModel.Class("Loud");
        _ = Field(loud, "V", Integer);
        return Alloc(loud, Constructor(loud, Public, HandBuiltModel.Block(Set(StaticRead(Counter), Number(1)))), 37);
    }

    public static ConcreteType Box(bool isStruct = false)
    {
        return isStruct ? HandBuiltModel.Struct("Box") : HandBuiltModel.Class("Box");
    }
}