// Weaves an assembly outside Unity, the way ILPostProcessorHook does inside it:
//   Mirror.Weaver <assembly.dll> <folder with its references> [<more folders>]
using System;
using System.IO;
using System.Linq;
using System.Runtime.Loader;
using Mono.CecilX;

namespace Mirror.Weaver
{
    static class Program
    {
        static int Main(string[] args)
        {
            string path = args[0];
            string[] folders = args.Skip(1).ToArray();

            // WeaverTypes uses typeof() on Mirror and UnityEngine types, which
            // loads those assemblies into this process. loaded from memory so
            // that the file we are about to overwrite is not locked.
            AssemblyLoadContext.Default.Resolving += (context, name) =>
            {
                string file = Path.GetFileNameWithoutExtension(path) == name.Name
                    ? path
                    : folders.Select(folder => Path.Combine(folder, name.Name + ".dll")).FirstOrDefault(File.Exists);
                return file != null ? context.LoadFromStream(new MemoryStream(File.ReadAllBytes(file))) : null;
            };

            using (StandaloneAssemblyResolver resolver = new StandaloneAssemblyResolver(folders))
            using (AssemblyDefinition assembly = AssemblyDefinition.ReadAssembly(new MemoryStream(File.ReadAllBytes(path)), new ReaderParameters
            {
                AssemblyResolver = resolver,
                // fixes typeof() references pointing at System.Private.CoreLib
                ReflectionImporterProvider = new ILPostProcessorReflectionImporterProvider()
            }))
            {
                // process Mirror, or anything that references Mirror
                if (assembly.Name.Name != Weaver.MirrorAssemblyName &&
                    assembly.MainModule.AssemblyReferences.All(reference => reference.Name != Weaver.MirrorAssemblyName))
                    return 0;

                // resolving a Mirror.dll type while weaving Mirror.dll needs
                // the AssemblyDefinition itself.
                resolver.Add(assembly);

                StandaloneLogger log = new StandaloneLogger();
                if (!new Weaver(log).Weave(assembly, resolver, out bool modified) || log.failed)
                    return 1;

                if (modified)
                {
                    // weaving Mirror.dll adds a reference to Mirror.dll itself
                    AssemblyNameReference self = assembly.MainModule.AssemblyReferences.FirstOrDefault(reference => reference.Name == assembly.Name.Name);
                    if (self != null)
                        assembly.MainModule.AssemblyReferences.Remove(self);

                    assembly.Write(path);
                }
                return 0;
            }
        }
    }

    class StandaloneAssemblyResolver : DefaultAssemblyResolver
    {
        public StandaloneAssemblyResolver(string[] folders)
        {
            // only look where we are told to
            foreach (string folder in GetSearchDirectories())
                RemoveSearchDirectory(folder);
            foreach (string folder in folders)
                AddSearchDirectory(folder);
        }

        public void Add(AssemblyDefinition assembly) => RegisterAssembly(assembly);
    }

    class StandaloneLogger : Logger
    {
        public bool failed;

        public void Warning(string message) => Warning(message, null);
        public void Warning(string message, MemberReference mr) => Console.WriteLine($"warning MIRROR: {Describe(message, mr)}");

        public void Error(string message) => Error(message, null);
        public void Error(string message, MemberReference mr)
        {
            failed = true;
            Console.WriteLine($"error MIRROR: {Describe(message, mr)}");
        }

        static string Describe(string message, MemberReference mr) =>
            mr != null ? $"{message} (at {mr})" : message;
    }
}
