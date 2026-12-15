using System.Collections.Generic;
using Mono.CecilX;

namespace Mirror.Weaver
{
    public class SyncVarAccessLists
    {
        public Dictionary<FieldDefinition, MethodDefinition> replacementSetterProperties =
            new Dictionary<FieldDefinition, MethodDefinition>();

        public Dictionary<FieldDefinition, MethodDefinition> replacementGetterProperties =
            new Dictionary<FieldDefinition, MethodDefinition>();

        public Dictionary<string, int> numSyncVars = new Dictionary<string, int>();

        public int GetSyncVarStart(string className) =>
            numSyncVars.TryGetValue(className, out int value) ? value : 0;

        public void SetNumSyncVars(string className, int num)
        {
            numSyncVars[className] = num;
        }
    }
}
