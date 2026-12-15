using Mono.CecilX;
using Mono.CecilX.Cil;

namespace Mirror.Weaver
{
    public static class SyncObjectInitializer
    {
        public static void GenerateSyncObjectInitializer(ILProcessor worker, WeaverTypes weaverTypes, FieldDefinition fd)
        {
            worker.Emit(OpCodes.Ldarg_0);
            worker.Emit(OpCodes.Ldarg_0);
            worker.Emit(OpCodes.Ldfld, fd);
            worker.Emit(OpCodes.Call, weaverTypes.InitSyncObjectReference);
        }

        public static bool ImplementsSyncObject(TypeReference typeRef)
        {
            try
            {
                if (typeRef.IsValueType)
                {
                    return false;
                }

                return typeRef.Resolve().IsDerivedFrom<SyncObject>();
            }
            catch
            {
            }

            return false;
        }
    }
}
