using Mist.Generated;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;

namespace Mist.ProgramModel.Construction.Scaffolding;

internal interface IExtensionBlockSite
{
    ExtensionBlockDeclarationNode Declaration();
    void Open(string receiverName);
    void DeclareParameters(TypeParameterListNode parameters);
    IMistType ResolveReceiver();
    void BindReceiver(string receiverName, IMistType receiver);
    ICompilationUnit? Unit();
    int UnitExtensions();
    void NameCarrier(string name);
    void AddToUnit();
    void Method(MethodDeclarationNode node);
    void Property(PropertyDeclarationNode node);
    void Unrecognized(ExtensionMemberDeclarationNode member);
    void OpenNamespace();
    bool HasReceiver(IMistType receiver);
    void AddReceiver(IMistType receiver);
    void Register(IMistType receiver);
}

internal static class ExtensionRegistration
{
    public static void BuildAll(IEnumerable<IExtensionBlockSite> sites, ISourcePaths paths)
    {
        foreach(var site in sites)
        {
            Build(site, paths);
        }
    }

    public static void Build(IExtensionBlockSite site, ISourcePaths paths)
    {
        var declaration = site.Declaration();
        var receiverName = declaration.ReceiverName.Lexeme;
        site.Open(receiverName);
        if(declaration.TypeParams is TypeParameterListNode parameters)
        {
            site.DeclareParameters(parameters);
        }

        var receiver = site.ResolveReceiver();
        site.BindReceiver(receiverName, receiver);
        if(site.Unit() is ICompilationUnit unit)
        {
            site.NameCarrier(CarrierName.For(receiver, unit.SourcePath, site.UnitExtensions(), paths));
            site.AddToUnit();
        }
        else
        {
            site.NameCarrier(CarrierName.For(receiver, null, 0, paths));
        }

        for(var i = 0; i < declaration.Members.Length; i++)
        {
            Resolve(declaration.Members[i], site);
        }

        site.OpenNamespace();
        if(!site.HasReceiver(receiver))
        {
            site.AddReceiver(receiver);
        }

        site.Register(receiver);
    }

    private static void Resolve(ExtensionMemberDeclarationNode member, IExtensionBlockSite site)
    {
        if(member is ExtensionMethodMemberExtensionMemberDeclarationNode method)
        {
            site.Method(method.Method);
        }
        else if(member is ExtensionPropertyMemberExtensionMemberDeclarationNode property)
        {
            site.Property(property.Property);
        }
        else
        {
            site.Unrecognized(member);
        }
    }
}