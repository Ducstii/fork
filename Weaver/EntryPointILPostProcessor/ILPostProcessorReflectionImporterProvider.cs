using Mono.CecilX;

namespace Mirror.Weaver
{
    internal class ILPostProcessorReflectionImporterProvider : IReflectionImporterProvider
    {
        public IReflectionImporter GetReflectionImporter(ModuleDefinition module) =>
            new ILPostProcessorReflectionImporter(module);
    }
}
