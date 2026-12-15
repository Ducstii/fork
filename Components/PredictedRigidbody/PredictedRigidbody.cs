using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Mirror
{
    public enum PredictionMode { Smooth, Fast }

    public class PredictedRigidbody : NetworkBehaviour
    {
        Transform tf;

        public Rigidbody predictedRigidbody;
        Transform predictedRigidbodyTransform;

        Vector3 lastPosition;

        [Header("Motion Smoothing")]
        [Tooltip("Prediction supports two different modes: Smooth and Fast:\n\nSmooth: Physics are separated from the GameObject & applied in the background. Rendering smoothly follows the physics for perfectly smooth interpolation results. Much softer, can be even too soft where sharp collisions won't look as sharp (i.e. Billiard balls avoid the wall before even hitting it).\n\nFast: Physics remain on the GameObject and corrections are applied hard. Much faster since we don't need to update a separate GameObject, a bit harsher, more precise.")]
        public PredictionMode mode = PredictionMode.Smooth;
        [Tooltip("Smoothing via Ghost-following only happens on demand, while moving with a minimum velocity.")]
        public float motionSmoothingVelocityThreshold = 0.1f;
        float motionSmoothingVelocityThresholdSqr;
        public float motionSmoothingAngularVelocityThreshold = 5.0f;
        float motionSmoothingAngularVelocityThresholdSqr;
        public float motionSmoothingTimeTolerance = 0.5f;
        double motionSmoothingLastMovedTime;

        [Header("State History")]
        public int stateHistoryLimit = 32;
        readonly SortedList<double, RigidbodyState> stateHistory = new SortedList<double, RigidbodyState>();
        public float recordInterval = 0.050f;

        [Tooltip("(Optional) performance optimization where FixedUpdate.RecordState() only inserts state into history if the state actually changed.\nThis is generally a good idea.")]
        public bool onlyRecordChanges = true;

        [Tooltip("(Optional) performance optimization where received state is compared to the LAST recorded state first, before sampling the whole history.\n\nThis can save significant traversal overhead for idle objects with a tiny chance of missing corrections for objects which revisisted the same position in the recent history twice.")]
        public bool compareLastFirst = true;

        [Header("Reconciliation")]
        [Tooltip("Correction threshold in meters. For example, 0.1 means that if the client is off by more than 10cm, it gets corrected.")]
        public double positionCorrectionThreshold = 0.10;
        double positionCorrectionThresholdSqr;
        [Tooltip("Correction threshold in degrees. For example, 5 means that if the client is off by more than 5 degrees, it gets corrected.")]
        public double rotationCorrectionThreshold = 5;

        [Tooltip("Applying server corrections one frame ahead gives much better results. We don't know why yet, so this is an option for now.")]
        public bool oneFrameAhead = true;

        [Header("Smoothing")]
        [Tooltip("Snap to the server state directly when velocity is < threshold. This is useful to reduce jitter/fighting effects before coming to rest.\nNote this applies position, rotation and velocity(!) so it's still smooth.")]
        public float snapThreshold = 2;

        [Header("Visual Interpolation")]
        [Tooltip("After creating the visual interpolation object, keep showing the original Rigidbody with a ghost (transparent) material for debugging.")]
        public bool showGhost = true;
        [Tooltip("Physics components are moved onto a ghost object beyond this threshold. Main object visually interpolates to it.")]
        public float ghostVelocityThreshold = 0.1f;

        [Tooltip("After creating the visual interpolation object, replace this object's renderer materials with the ghost (ideally transparent) material.")]
        public Material localGhostMaterial;
        public Material remoteGhostMaterial;

        [Tooltip("Performance optimization: only create/destroy ghosts every n-th frame is enough.")]
        public int checkGhostsEveryNthFrame = 4;

        [Tooltip("How fast to interpolate to the target position, relative to how far we are away from it.\nHigher value will be more jitter but sharper moves, lower value will be less jitter but a little too smooth / rounded moves.")]
        public float positionInterpolationSpeed = 15;
        public float rotationInterpolationSpeed = 10;

        [Tooltip("Teleport if we are further than 'multiplier x collider size' behind.")]
        public float teleportDistanceMultiplier = 10;

        [Header("Bandwidth")]
        [Tooltip("Reduce sends while velocity==0. Client's objects may slightly move due to gravity/physics, so we still want to send corrections occasionally even if an object is idle on the server the whole time.")]
        public bool reduceSendsWhileIdle = true;

        protected GameObject physicsCopy;
        float smoothFollowThreshold;
        float smoothFollowThresholdSqr;

        protected GameObject remoteCopy;

        Vector3 initialPosition;
        Quaternion initialRotation;

        Color originalColor;

        protected virtual void Awake()
        {
            tf = transform;
            predictedRigidbody = GetComponent<Rigidbody>();
            if (predictedRigidbody == null) throw new InvalidOperationException($"Prediction: {name} is missing a Rigidbody component.");
            predictedRigidbodyTransform = predictedRigidbody.transform;

            if (mode == PredictionMode.Fast)
            {
                predictedRigidbody.interpolation = RigidbodyInterpolation.Interpolate;
            }

            float colliderSize = GetComponentInChildren<Collider>().bounds.size.magnitude;
            smoothFollowThreshold = colliderSize * teleportDistanceMultiplier;
            smoothFollowThresholdSqr = smoothFollowThreshold * smoothFollowThreshold;

            initialPosition = tf.position;
            initialRotation = tf.rotation;

            motionSmoothingVelocityThresholdSqr = motionSmoothingVelocityThreshold * motionSmoothingVelocityThreshold;
            motionSmoothingAngularVelocityThresholdSqr = motionSmoothingAngularVelocityThreshold * motionSmoothingAngularVelocityThreshold;
            positionCorrectionThresholdSqr = positionCorrectionThreshold * positionCorrectionThreshold;
        }

        protected virtual void CopyRenderersAsGhost(GameObject destination, Material material)
        {
            MeshRenderer originalMeshRenderer = GetComponentInChildren<MeshRenderer>(true);
            MeshFilter originalMeshFilter = GetComponentInChildren<MeshFilter>(true);
            if (originalMeshRenderer != null && originalMeshFilter != null)
            {
                MeshFilter meshFilter = destination.AddComponent<MeshFilter>();
                meshFilter.mesh = originalMeshFilter.mesh;

                MeshRenderer meshRenderer = destination.AddComponent<MeshRenderer>();
                meshRenderer.material = originalMeshRenderer.material;

                if (originalMeshRenderer.materials != null)
                {
                    Material[] materials = new Material[originalMeshRenderer.materials.Length];
                    for (int i = 0; i < materials.Length; ++i)
                    {
                        materials[i] = material;
                    }
                    meshRenderer.materials = materials;
                }
            }
            else Debug.LogWarning($"PredictedRigidbody: {name} found no renderer to copy onto the visual object. If you are using a custom setup, please overwrite PredictedRigidbody.CreateVisualCopy().");
        }

        protected virtual void CreateGhosts()
        {
            if (isServer || physicsCopy != null) return;

            physicsCopy = new GameObject($"{name}_Physical");

            physicsCopy.layer = gameObject.layer;

            PredictedRigidbodyPhysicsGhost physicsGhostRigidbody = physicsCopy.AddComponent<PredictedRigidbodyPhysicsGhost>();
            physicsGhostRigidbody.target = tf;

            Vector3 position = tf.position;
            Quaternion rotation = tf.rotation;
            physicsGhostRigidbody.transform.position = tf.position;
            physicsGhostRigidbody.transform.rotation = tf.rotation;
            physicsGhostRigidbody.transform.localScale = tf.lossyScale;
            PredictionUtils.MovePhysicsComponents(gameObject, physicsCopy);
            physicsGhostRigidbody.transform.position = tf.position = position;
            physicsGhostRigidbody.transform.rotation = tf.rotation = rotation;

            if (showGhost)
            {
                CopyRenderersAsGhost(physicsCopy, localGhostMaterial);

                remoteCopy = new GameObject($"{name}_Remote");
                remoteCopy.transform.position = tf.position;
                remoteCopy.transform.rotation = tf.rotation;
                remoteCopy.transform.localScale = tf.lossyScale;
                CopyRenderersAsGhost(remoteCopy, remoteGhostMaterial);
            }

            predictedRigidbody = physicsCopy.GetComponent<Rigidbody>();
            predictedRigidbodyTransform = predictedRigidbody.transform;
        }

        protected virtual void DestroyGhosts()
        {
            if (physicsCopy != null)
            {
                Vector3 position = tf.position;
                Quaternion rotation = tf.rotation;
                Vector3 scale = tf.localScale;
                physicsCopy.transform.position = tf.position;
                physicsCopy.transform.rotation = tf.rotation;
                physicsCopy.transform.localScale = tf.lossyScale;
                PredictionUtils.MovePhysicsComponents(physicsCopy, gameObject);
                tf.position = position;
                tf.rotation = rotation;
                tf.localScale = scale;

                Destroy(physicsCopy);

                predictedRigidbody = GetComponent<Rigidbody>();
                predictedRigidbodyTransform = predictedRigidbody.transform;
            }

            if (remoteCopy != null) Destroy(remoteCopy);
        }

        protected virtual void SmoothFollowPhysicsCopy()
        {
            tf.GetPositionAndRotation(out Vector3 currentPosition, out Quaternion currentRotation);
            predictedRigidbodyTransform.GetPositionAndRotation(out Vector3 physicsPosition, out Quaternion physicsRotation);
            float deltaTime = Time.deltaTime;

            Vector3 delta = physicsPosition - currentPosition;
            float sqrDistance = Vector3.SqrMagnitude(delta);
            float distance = Mathf.Sqrt(sqrDistance);
            if (sqrDistance > smoothFollowThresholdSqr)
            {
                tf.SetPositionAndRotation(physicsPosition, physicsRotation);
                Debug.Log($"[PredictedRigidbody] Teleported because distance to physics copy = {distance:F2} > threshold {smoothFollowThreshold:F2}");
                return;
            }

            float positionStep = distance * positionInterpolationSpeed;

            Vector3 newPosition = MoveTowardsCustom(currentPosition, physicsPosition, delta, sqrDistance, distance, positionStep * deltaTime);

            Quaternion newRotation = Quaternion.Slerp(currentRotation, physicsRotation, rotationInterpolationSpeed * deltaTime).normalized;

            tf.SetPositionAndRotation(newPosition, newRotation);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static Vector3 MoveTowardsCustom(
            Vector3 current,
            Vector3 target,
            Vector3 _delta,
            float _sqrDistance,
            float _distance,
            float maxDistanceDelta)
        {
            if (_sqrDistance == 0.0 || maxDistanceDelta >= 0.0 && _sqrDistance <= maxDistanceDelta * maxDistanceDelta)
                return target;

            float distFactor = maxDistanceDelta / _distance;
            return new Vector3(
                current.x + _delta.x * distFactor,
                current.y + _delta.y * distFactor,
                current.z + _delta.z * distFactor);
        }

        public override void OnStopClient()
        {
            DestroyGhosts();
        }

        void UpdateServer()
        {
            if (reduceSendsWhileIdle)
            {
                syncInterval = IsMoving() ? 0 : 1;
            }

            SetDirty();
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        protected virtual bool IsMoving() =>
#if UNITY_6000_0_OR_NEWER
            predictedRigidbody.linearVelocity.sqrMagnitude >= motionSmoothingVelocityThresholdSqr ||
#else
            predictedRigidbody.velocity.sqrMagnitude >= motionSmoothingVelocityThresholdSqr ||
#endif
            predictedRigidbody.angularVelocity.sqrMagnitude >= motionSmoothingAngularVelocityThresholdSqr;
        void UpdateGhosting()
        {
            if (Time.frameCount % checkGhostsEveryNthFrame != 0) return;

            if (physicsCopy == null)
            {
                if (IsMoving())
                {
                    CreateGhosts();
                    OnBeginPrediction();
                }
            }
            else
            {
                if (IsMoving())
                {
                    motionSmoothingLastMovedTime = NetworkTime.unscaledTime;
                }
                else
                {
                    if (NetworkTime.unscaledTime >= motionSmoothingLastMovedTime + motionSmoothingTimeTolerance)
                    {
                        DestroyGhosts();
                        OnEndPrediction();
                        physicsCopy = null;
                    }
                }
            }
        }

        bool lastMoving = false;
        void UpdateState()
        {
            if (Time.frameCount % checkGhostsEveryNthFrame != 0) return;

            bool moving = IsMoving();

            if (moving && !lastMoving)
            {
                OnBeginPrediction();
                lastMoving = true;
            }
            else if (!moving && lastMoving)
            {
                if (NetworkTime.unscaledTime >= motionSmoothingLastMovedTime + motionSmoothingTimeTolerance)
                {
                    OnEndPrediction();
                    lastMoving = false;
                }
            }
        }

        void Update()
        {
            if (isServer) UpdateServer();
            if (isClientOnly)
            {
                 if (mode == PredictionMode.Smooth)
                    UpdateGhosting();
                 else if (mode == PredictionMode.Fast)
                    UpdateState();
            }
        }

        void LateUpdate()
        {
            if (isClientOnly && mode == PredictionMode.Smooth && physicsCopy) SmoothFollowPhysicsCopy();
        }

        void FixedUpdate()
        {
            if (!isClientOnly) return;

            if (onlyRecordChanges)
            {
                tf.GetPositionAndRotation(out Vector3 position, out Quaternion rotation);
                if ((lastRecorded.position - position).sqrMagnitude < positionCorrectionThresholdSqr &&
                    Quaternion.Angle(lastRecorded.rotation, rotation) < rotationCorrectionThreshold)
                {
                    return;
                }
            }

            RecordState();
        }

        RigidbodyState lastRecorded;
        double lastRecordTime;
        void RecordState()
        {
            double networkTime = NetworkTime.unscaledTime;

            if (networkTime < lastRecordTime + recordInterval) return;
            lastRecordTime = networkTime;

            double predictedTime = NetworkTime.predictedTime;

            if (predictedTime == lastRecorded.timestamp) return;

            if (stateHistory.Count >= stateHistoryLimit)
                stateHistory.RemoveAt(0);

            tf.GetPositionAndRotation(out Vector3 currentPosition, out Quaternion currentRotation);
#if UNITY_6000_0_OR_NEWER
            Vector3 currentVelocity = predictedRigidbody.linearVelocity;
#else
            Vector3 currentVelocity = predictedRigidbody.velocity;
#endif
            Vector3 currentAngularVelocity = predictedRigidbody.angularVelocity;

            Vector3 positionDelta = Vector3.zero;
            Vector3 velocityDelta = Vector3.zero;
            Vector3 angularVelocityDelta = Vector3.zero;
            Quaternion rotationDelta = Quaternion.identity;
            int stateHistoryCount = stateHistory.Count;
            if (stateHistoryCount > 0)
            {
                RigidbodyState last = stateHistory.Values[stateHistoryCount - 1];
                positionDelta = currentPosition - last.position;
                velocityDelta = currentVelocity - last.velocity;
                rotationDelta = (currentRotation * Quaternion.Inverse(last.rotation)).normalized;
                angularVelocityDelta = currentAngularVelocity - last.angularVelocity;
            }

            RigidbodyState state = new RigidbodyState(
                predictedTime,
                positionDelta,
                currentPosition,
                rotationDelta,
                currentRotation,
                velocityDelta,
                currentVelocity,
                angularVelocityDelta,
                currentAngularVelocity
            );

            stateHistory.Add(predictedTime, state);

            lastRecorded = state;
        }

        protected virtual void OnSnappedIntoPlace() {}
        protected virtual void OnBeforeApplyState() {}
        protected virtual void OnCorrected() {}
        protected virtual void OnBeginPrediction() {}
        protected virtual void OnEndPrediction() {}

        void ApplyState(double timestamp, Vector3 position, Quaternion rotation, Vector3 velocity, Vector3 angularVelocity)
        {
#if UNITY_6000_0_OR_NEWER
            if (predictedRigidbody.linearVelocity.magnitude <= snapThreshold &&
                predictedRigidbody.angularVelocity.magnitude <= snapThreshold)
#else
                if (predictedRigidbody.velocity.magnitude <= snapThreshold &&
                predictedRigidbody.angularVelocity.magnitude <= snapThreshold)
#endif
            {
                predictedRigidbody.position = position;
                predictedRigidbody.rotation = rotation;
                if (!predictedRigidbody.isKinematic)
                {
#if UNITY_6000_0_OR_NEWER
                    predictedRigidbody.linearVelocity = velocity;
#else
                    predictedRigidbody.velocity = velocity;
#endif
                    predictedRigidbody.angularVelocity = angularVelocity;
                }

                stateHistory.Clear();
                stateHistory.Add(timestamp, new RigidbodyState(
                    timestamp,
                    Vector3.zero,
                    position,
                    Quaternion.identity,
                    rotation,
                    Vector3.zero,
                    velocity,
                    Vector3.zero,
                    angularVelocity
                ));

                OnSnappedIntoPlace();
                return;
            }

            OnBeforeApplyState();

            if (mode == PredictionMode.Smooth)
            {
                predictedRigidbody.position = position;
                predictedRigidbody.rotation = rotation;
            }
            else if (mode == PredictionMode.Fast)
            {
                predictedRigidbody.MovePosition(position);
                predictedRigidbody.MoveRotation(rotation);
            }

            if (!predictedRigidbody.isKinematic)
            {
#if UNITY_6000_0_OR_NEWER
                predictedRigidbody.linearVelocity = velocity;
#else
                predictedRigidbody.velocity = velocity;
#endif
                predictedRigidbody.angularVelocity = angularVelocity;
            }
        }

        void OnReceivedState(double timestamp, RigidbodyState state)
        {
            if (remoteCopy != null)
            {
                Transform remoteCopyTransform = remoteCopy.transform;
                remoteCopyTransform.SetPositionAndRotation(state.position, state.rotation);
                remoteCopyTransform.localScale = tf.lossyScale;
            }


            predictedRigidbodyTransform.GetPositionAndRotation(out Vector3 physicsPosition, out Quaternion physicsRotation);

            float positionToStateDistanceSqr = Vector3.SqrMagnitude(state.position - physicsPosition);
            if (compareLastFirst &&
                positionToStateDistanceSqr < positionCorrectionThresholdSqr &&
                Quaternion.Angle(state.rotation, physicsRotation) < rotationCorrectionThreshold)
            {
                return;
            }

            RecordState();

            if (stateHistory.Count < 2) return;

            RigidbodyState oldest = stateHistory.Values[0];
            RigidbodyState newest = stateHistory.Values[stateHistory.Count - 1];

            if (state.timestamp < oldest.timestamp)
            {
                if (stateHistory.Count >= stateHistoryLimit)
                    Debug.LogWarning($"Hard correcting client object {name} because the client is too far behind the server. History of size={stateHistory.Count} @ t={timestamp:F3} oldest={oldest.timestamp:F3} newest={newest.timestamp:F3}. This would cause the client to be out of sync as long as it's behind.");

                ApplyState(state.timestamp, state.position, state.rotation, state.velocity, state.angularVelocity);
                return;
            }

            if (newest.timestamp < state.timestamp)
            {
                if (positionToStateDistanceSqr >= positionCorrectionThresholdSqr)
                {
                    ApplyState(state.timestamp, state.position, state.rotation, state.velocity, state.angularVelocity);
                }
                return;
            }

            if (!Prediction.Sample(stateHistory, timestamp, out RigidbodyState before, out RigidbodyState after, out int afterIndex, out double t))
            {
                Debug.LogError($"Failed to sample history of size={stateHistory.Count} @ t={timestamp:F3} oldest={oldest.timestamp:F3} newest={newest.timestamp:F3}. This should never happen because the timestamp is within history.");
                ApplyState(state.timestamp, state.position, state.rotation, state.velocity, state.angularVelocity);
                return;
            }

            RigidbodyState interpolated = RigidbodyState.Interpolate(before, after, (float)t);

            float positionToInterpolatedDistanceSqr = Vector3.SqrMagnitude(state.position - interpolated.position);
            float rotationToInterpolatedDistance = Quaternion.Angle(state.rotation, interpolated.rotation);

            if (positionToInterpolatedDistanceSqr >= positionCorrectionThresholdSqr ||
                rotationToInterpolatedDistance >= rotationCorrectionThreshold)
            {
                RigidbodyState recomputed = Prediction.CorrectHistory(stateHistory, stateHistoryLimit, state, before, after, afterIndex);

                ApplyState(recomputed.timestamp, recomputed.position, recomputed.rotation, recomputed.velocity, recomputed.angularVelocity);

                OnCorrected();
            }
        }

        public override void OnSerialize(NetworkWriter writer, bool initialState)
        {
            tf.GetPositionAndRotation(out Vector3 position, out Quaternion rotation);

            PredictedSyncData data = new PredictedSyncData(
                Time.deltaTime,
                position,
                rotation,
#if UNITY_6000_0_OR_NEWER
                predictedRigidbody.linearVelocity,
#else
                predictedRigidbody.velocity,
#endif
                predictedRigidbody.angularVelocity);
            writer.WritePredictedSyncData(data);
        }

        public override void OnDeserialize(NetworkReader reader, bool initialState)
        {
            double timestamp = NetworkClient.connection.remoteTimeStamp;

            PredictedSyncData data = reader.ReadPredictedSyncData();
            double serverDeltaTime = data.deltaTime;
            Vector3 position = data.position;
            Quaternion rotation = data.rotation;
            Vector3 velocity = data.velocity;
            Vector3 angularVelocity = data.angularVelocity;

            timestamp += serverDeltaTime;

            if (oneFrameAhead) timestamp += serverDeltaTime;

            OnReceivedState(timestamp, new RigidbodyState(timestamp, Vector3.zero, position, Quaternion.identity, rotation, Vector3.zero, velocity, Vector3.zero, angularVelocity));
        }

        protected override void OnValidate()
        {
            base.OnValidate();

            syncDirection = SyncDirection.ServerToClient;

            syncInterval = 0;
        }

        public static bool IsPredicted(Rigidbody rb, out PredictedRigidbody predictedRigidbody)
        {
            if (rb.TryGetComponent(out predictedRigidbody))
                return true;

            if (rb.TryGetComponent(out PredictedRigidbodyPhysicsGhost ghost))
            {
                predictedRigidbody = ghost.target.GetComponent<PredictedRigidbody>();
                return true;
            }

            predictedRigidbody = null;
            return false;
        }

        public static bool IsPredicted(Collider co, out PredictedRigidbody predictedRigidbody)
        {
            predictedRigidbody = co.GetComponentInParent<PredictedRigidbody>();
            if (predictedRigidbody != null)
                return true;

            PredictedRigidbodyPhysicsGhost ghost = co.GetComponentInParent<PredictedRigidbodyPhysicsGhost>();
            if (ghost != null && ghost.target != null && ghost.target.TryGetComponent(out predictedRigidbody))
                return true;

            predictedRigidbody = null;
            return false;
        }
    }
}
