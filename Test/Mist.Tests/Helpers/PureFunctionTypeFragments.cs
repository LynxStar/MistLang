using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Helpers;

internal static class PureFunctionTypeFragments
{
    public static IReadOnlyList<Diagnostic> CastToPureFunctionType()
    {
        var model = new HandBuiltModel();
        var (plain, promised) = Signatures(model);
        var held = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("h", plain));
        var cast = new CastExpression(HandBuiltModel.Node(37), held, promised, [], promised);
        return model.Analyze(new CastAnalyzer(), new LocalDeclarationStatement(new LocalVariable("k", promised), cast));
    }

    public static IReadOnlyList<Diagnostic> OverloadsDifferingOnlyInPurity()
    {
        var fragments = new DeclarationFragments();
        var (plain, promised) = Signatures(fragments.Built);
        var integer = fragments.Built.Type("Int32");
        var twice = fragments.Class("Twice");
        _ = DeclarationFragments.Method(twice, "A", integer, promised);
        _ = DeclarationFragments.Method(twice, "A", integer, plain);
        return fragments.Run(new DeclarationShapeAnalyzer());
    }

    private static (FunctionType Plain, FunctionType Promised) Signatures(HandBuiltModel model)
    {
        var integer = model.Type("Int32");
        return (model.Interner.GetOrCreateFunctionType([integer], integer),
            model.Interner.GetOrCreateFunctionType([integer], integer, isPure: true));
    }
}