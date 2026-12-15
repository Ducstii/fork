using System.Linq;
using System.Reflection;
using Mono.CecilX;

namespace Mirror.Weaver
{
    internal class ILPostProcessorReflectionImporter : DefaultReflectionImporter
    {
        const string SystemPrivateCoreLib = "System.Private.CoreLib";
        readonly AssemblyNameReference fixedCoreLib;

        public ILPostProcessorReflectionImporter(ModuleDefinition module) : base(module)
        {
            fixedCoreLib = module.AssemblyReferences.FirstOrDefault(a => a.Name == "mscorlib" || a.Name == "netstandard" || a.Name == SystemPrivateCoreLib);
        }

        public override AssemblyNameReference ImportReference(AssemblyName name)
        {
            if (name.Name == SystemPrivateCoreLib && fixedCoreLib != null)
                return fixedCoreLib;

            return base.ImportReference(name);
        }
    }
}
