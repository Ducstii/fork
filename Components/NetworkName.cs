using UnityEngine;

namespace Mirror
{
    [DisallowMultipleComponent]
    public class NetworkName : NetworkBehaviour
    {
        public override void OnSerialize(NetworkWriter writer, bool initialState) =>
            writer.WriteString(name);

        public override void OnDeserialize(NetworkReader reader, bool initialState) =>
            name = reader.ReadString();
    }
}
