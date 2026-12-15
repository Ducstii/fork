using UnityEngine;

namespace Mirror
{
    [AddComponentMenu("Network/Network Rigidbody 2D (Unreliable)")]
    public class NetworkRigidbodyUnreliable2D : NetworkTransformUnreliable
    {
        bool clientAuthority => syncDirection == SyncDirection.ClientToServer;

        Rigidbody2D rb;
        bool wasKinematic;

        protected override void OnValidate()
        {
            if (Application.isPlaying) return;

            base.OnValidate();

            if (target.GetComponent<Rigidbody2D>() == null)
            {
                Debug.LogWarning($"{name}'s NetworkRigidbody2D.target {target.name} is missing a Rigidbody2D", this);
            }
        }

        protected override void Awake()
        {
            rb = target.GetComponent<Rigidbody2D>();
            if (rb == null)
            {
                Debug.LogError($"{name}'s NetworkRigidbody2D.target {target.name} is missing a Rigidbody2D", this);
                return;
            }

#if UNITY_6000_0_OR_NEWER
            wasKinematic = rb.bodyType.HasFlag(RigidbodyType2D.Kinematic);
#else
            wasKinematic = rb.isKinematic;
#endif
            base.Awake();
        }

#if UNITY_6000_0_OR_NEWER
        public override void OnStopServer() => rb.bodyType = wasKinematic ? RigidbodyType2D.Kinematic : RigidbodyType2D.Dynamic;
        public override void OnStopClient() => rb.bodyType = wasKinematic ? RigidbodyType2D.Kinematic : RigidbodyType2D.Dynamic;
#else
        public override void OnStopServer() => rb.isKinematic = wasKinematic;
        public override void OnStopClient() => rb.isKinematic = wasKinematic;
#endif

        protected override void FixedUpdate()
        {
            if (isServer && isClient)
            {
                bool owned = !clientAuthority || IsClientWithAuthority;

#if UNITY_6000_0_OR_NEWER
                if (!owned) rb.bodyType = RigidbodyType2D.Kinematic;
#else
                if (!owned) rb.isKinematic = true;
#endif
            }
            else if (isClient)
            {
                bool owned = IsClientWithAuthority;

#if UNITY_6000_0_OR_NEWER
                if (!owned) rb.bodyType = RigidbodyType2D.Kinematic;
#else
                if (!owned) rb.isKinematic = true;
#endif
            }
            else if (isServer)
            {
                bool owned = !clientAuthority;

#if UNITY_6000_0_OR_NEWER
                if (!owned) rb.bodyType = RigidbodyType2D.Kinematic;
#else
                if (!owned) rb.isKinematic = true;
#endif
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
            rb.rotation = transform.rotation.eulerAngles.z;
        }
    }
}
