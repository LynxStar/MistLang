using Mist.Backends.CSharpTranspiler.AmbientProvider.Conversions;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Tests.Helpers;

internal sealed class StandardInteropAmbient(IAmbientTypeProvider? inner = null) : IAmbientTypeProvider
{
    public void BuildAndRegister(ProgramModelClass programModel)
    {
        if(inner is null)
        {
            programModel.TypeInterner.RegisterConversions(new CSharpConversions());
        }
        else
        {
            inner.BuildAndRegister(programModel);
        }

        Register(programModel);
    }

    public static void Register(ProgramModelClass programModel)
    {
        RegisterException(programModel);
        RegisterPredicate(programModel);
    }

    private static void RegisterException(ProgramModelClass programModel)
    {
        if(programModel.FindQualifiedType("System.Exception") is not null
            || programModel.FindQualifiedType("Standard.String") is not { } text)
        {
            return;
        }

        var exception = new ClassType("Exception", "System", null, null, null)
        { Assembly = MistAssembly.Ambient, ClrMetadataName = "System.Exception" };
        // A CLR constructor supplies no Mist semantic default; an empty shell would admit a nonexistent default factory.
        exception.ConstructorsList.Add(new Constructor("Exception", exception, [], new MemberModifiers { Accessibility = Accessibility.Public, IsClrProjected = true })
        { DeclaringType = exception });
        exception.PropertiesList.Add(new Property("Message", text, new MemberModifiers { Accessibility = Accessibility.Public, IsClrProjected = true, ClrResultIsNonNull = true })
        {
            DeclaringType = exception,
            Getter = new PropertyAccessor { IsAuto = true },
        });
        _ = programModel.RegisterType(exception);
        _ = programModel.GetOrAddNamespace("System");
    }

    private static void RegisterPredicate(ProgramModelClass programModel)
    {
        if(programModel.FindQualifiedType("Standard.Boolean") is not { } answer)
        {
            return;
        }

        var predicate = new ClassType("Predicate<>", "System", null, null, null)
        {
            Assembly = MistAssembly.Ambient,
            ClrMetadataName = "System.Predicate`1",
            BaseType = new ClassType("MulticastDelegate", "System", null, null, null) { Assembly = MistAssembly.Ambient },
        };
        var element = new TypeParameter("T", 0, new Scope(null), predicate);
        predicate.TypeParametersList.Add(element);
        predicate.MethodsList.Add(new Method("Invoke", answer, [new Parameter("obj", element)], new MemberModifiers { Accessibility = Accessibility.Public, IsClrProjected = true })
        { DeclaringType = predicate });
        _ = programModel.RegisterType(predicate);
        _ = programModel.GetOrAddNamespace("System");
    }
}