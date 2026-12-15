using UnityEngine;

namespace Mirror
{
    [AddComponentMenu("Network/Network Rigidbody (Unreliable)")]
    public class NetworkRigidbodyUnreliable : NetworkTransformUnreliable
    {
        bool clientAuthority => syncDirection == SyncDirection.ClientToServer;

        Rigidbody rb;
        bool wasKinematic;

        protected override void OnValidate()
        {
            if (Application.isPlaying) return;

            base.OnValidate();

            if (target.GetComponent<Rigidbody>() == null)
            {
                Debug.LogWarning($"{name}'s NetworkRigidbody.target {target.name} is missing a Rigidbody", this);
            }
        }

        protected override void Awake()
        {
            rb = target.GetComponent<Rigidbody>();
            if (rb == null)
            {
                Debug.LogError($"{name}'s NetworkRigidbody.target {target.name} is missing a Rigidbody", this);
                return;
            }
            wasKinematic = rb.isKinematic;
            base.Awake();
        }

        public override void OnStopServer() => rb.isKinematic = wasKinematic;
        public override void OnStopClient() => rb.isKinematic = wasKinematic;

        protected override void FixedUpdate()
        {
            if (isServer && isClient)
            {
                bool owned = !clientAuthority || IsClientWithAuthority;

                if (!owned) rb.isKinematic = true;
            }
            else if (isClient)
            {
                bool owned = IsClientWithAuthority;

                if (!owned) rb.isKinematic = true;
            }
            else if (isServer)
            {
                bool owned = !clientAuthority;

                if (!owned) rb.isKinematic = true;
            }

            base.FixedUpdate();
        }

        protected override void OnTeleport(Vector3 destination)
        {
            base.OnTeleport(destination);

            rb.position = transform.position;
        }

        protected override void OnTeleport(Vector3 destination, Quaternion rotation)
        {
            base.OnTeleport(destination, rotation);

            rb.position = transform.position;
            rb.rotation = transform.rotation;
        }
    }
}
