// ReSharper disable InconsistentNaming
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Spring-bone physics for the bone chains under <see cref="m_Root"/> (hair, cloth, chains, tassels), as legacy .saber
/// files expect from the original CustomSaber assembly. Field names match those files, so their settings load.
/// Each bone is a verlet particle, pulled back towards its rest pose (elasticity), held within a distance of it
/// (stiffness), kept at its bone length, and pushed out of <see cref="m_Colliders"/>. The simulation runs at
/// <see cref="m_UpdateRate"/> steps per second, so the per-step settings behave the same at any frame rate.
/// </summary>
public class DynamicBone : MonoBehaviour
{
    public enum UpdateMode { Normal, AnimatePhysics, UnscaledTime, Default }

    public enum FreezeAxis { None, X, Y, Z }

    public Transform m_Root;
    public float m_UpdateRate = 60f;
    public UpdateMode m_UpdateMode = UpdateMode.Default;
    [Range(0, 1)] public float m_Damping = 0.1f;
    public AnimationCurve m_DampingDistrib;
    [Range(0, 1)] public float m_Elasticity = 0.1f;
    public AnimationCurve m_ElasticityDistrib;
    [Range(0, 1)] public float m_Stiffness = 0.1f;
    public AnimationCurve m_StiffnessDistrib;
    [Range(0, 1)] public float m_Inert;
    public AnimationCurve m_InertDistrib;
    public float m_Radius;
    public AnimationCurve m_RadiusDistrib;
    public float m_EndLength;
    public Vector3 m_EndOffset = Vector3.zero;
    public Vector3 m_Gravity = Vector3.zero;
    public Vector3 m_Force = Vector3.zero;
    public List<DynamicBoneColliderBase> m_Colliders;
    public List<Transform> m_Exclusions;
    public FreezeAxis m_FreezeAxis = FreezeAxis.None;
    public bool m_DistantDisable;
    public Transform m_ReferenceObject;
    public float m_DistanceToObject = 20f;

    // At most this many simulation steps per frame; on a long frame the rest of the time is dropped
    private const int MaxStepsPerFrame = 3;
    // Moving further than this (times the object's scale) in one frame is a teleport: restart from the rest pose
    private const float TeleportDistance = 2f;

    private class Particle
    {
        public Transform Transform; // null for the extra end particle past a leaf bone
        public int ParentIndex;
        public float Damping, Elasticity, Stiffness, Inert, Radius;
        public float BoneLength; // distance from the root along the chain
        public Vector3 Position, PrevPosition;
        public Vector3 EndOffset; // the end particle's position in its parent's space
        public Vector3 InitLocalPosition;
        public Quaternion InitLocalRotation;
    }

    private readonly List<Particle> particles = new();
    private bool isSetUp;
    private bool distantDisabled;
    private float boneTotalLength;
    private float objectScale = 1f;
    private Vector3 objectPrevPosition;
    private Vector3 localGravity;
    private float timeAccumulator;

    private void OnEnable()
    {
        if (!isSetUp) SetUp();
        else ResetParticles();
    }

    private void OnDisable() => RestoreRestPose();

    private void Update()
    {
        // Back to the rest pose before animation runs, so the simulation starts from the animated pose
        if (m_UpdateMode != UpdateMode.AnimatePhysics) RestoreRestPose();
    }

    private void FixedUpdate()
    {
        if (m_UpdateMode == UpdateMode.AnimatePhysics) RestoreRestPose();
    }

    private void LateUpdate()
    {
        if (particles.Count == 0) return;
        if (IsDistantDisabled()) return;

        var deltaTime = m_UpdateMode == UpdateMode.UnscaledTime ? Time.unscaledDeltaTime : Time.deltaTime;
        objectScale = Mathf.Abs(transform.lossyScale.x);
        var objectMove = transform.position - objectPrevPosition;
        objectPrevPosition = transform.position;
        if (objectMove.sqrMagnitude > Square(TeleportDistance * Mathf.Max(objectScale, 0.01f)))
        {
            ResetParticles();
            return;
        }

        int steps;
        if (m_UpdateRate > 0f)
        {
            var stepTime = 1f / m_UpdateRate;
            timeAccumulator += deltaTime;
            steps = 0;
            while (timeAccumulator >= stepTime && steps < MaxStepsPerFrame)
            {
                timeAccumulator -= stepTime;
                steps++;
            }
            if (timeAccumulator >= stepTime) timeAccumulator = 0f;
        }
        else
        {
            steps = 1;
        }

        if (steps > 0)
        {
            for (int i = 0; i < steps; i++)
            {
                Integrate(objectMove);
                ApplyConstraints();
                objectMove = Vector3.zero;
            }
        }
        else
        {
            FollowWithoutStep(objectMove);
        }

        ApplyToTransforms();
    }

    private void SetUp()
    {
        isSetUp = true;
        particles.Clear();
        boneTotalLength = 0f;
        objectPrevPosition = transform.position;
        objectScale = Mathf.Abs(transform.lossyScale.x);
        if (m_Root == null) return;

        localGravity = m_Root.InverseTransformDirection(m_Gravity);
        AddParticles(m_Root, -1, 0f);

        foreach (var p in particles)
        {
            var t = boneTotalLength > 0f ? p.BoneLength / boneTotalLength : 0f;
            p.Damping = Mathf.Clamp01(m_Damping * Distribution(m_DampingDistrib, t));
            p.Elasticity = Mathf.Clamp01(m_Elasticity * Distribution(m_ElasticityDistrib, t));
            p.Stiffness = Mathf.Clamp01(m_Stiffness * Distribution(m_StiffnessDistrib, t));
            p.Inert = Mathf.Clamp01(m_Inert * Distribution(m_InertDistrib, t));
            p.Radius = Mathf.Max(m_Radius * Distribution(m_RadiusDistrib, t), 0f);
        }
    }

    private void AddParticles(Transform bone, int parentIndex, float boneLength)
    {
        var p = new Particle { Transform = bone, ParentIndex = parentIndex };
        if (bone != null)
        {
            p.Position = p.PrevPosition = bone.position;
            p.InitLocalPosition = bone.localPosition;
            p.InitLocalRotation = bone.localRotation;
        }
        else
        {
            // An extra particle past a leaf bone, so the leaf itself can swing
            var parentBone = particles[parentIndex].Transform;
            if (m_EndLength > 0f)
            {
                var grandParent = parentBone.parent;
                p.EndOffset = grandParent != null
                    ? parentBone.InverseTransformPoint(parentBone.position * 2f - grandParent.position) * m_EndLength
                    : new Vector3(m_EndLength, 0f, 0f);
            }
            else
            {
                p.EndOffset = parentBone.InverseTransformPoint(m_Root.TransformDirection(m_EndOffset) + parentBone.position);
            }
            p.Position = p.PrevPosition = parentBone.TransformPoint(p.EndOffset);
        }

        if (parentIndex >= 0)
        {
            boneLength += (particles[parentIndex].Position - p.Position).magnitude;
            p.BoneLength = boneLength;
            boneTotalLength = Mathf.Max(boneTotalLength, boneLength);
        }

        var index = particles.Count;
        particles.Add(p);
        if (bone == null) return;

        var addedChild = false;
        for (int i = 0; i < bone.childCount; i++)
        {
            var child = bone.GetChild(i);
            if (m_Exclusions != null && m_Exclusions.Contains(child)) continue;
            AddParticles(child, index, boneLength);
            addedChild = true;
        }
        if (!addedChild && (m_EndLength > 0f || m_EndOffset != Vector3.zero))
            AddParticles(null, index, boneLength);
    }

    private static float Distribution(AnimationCurve curve, float t) =>
        curve != null && curve.length > 0 ? curve.Evaluate(t) : 1f;

    /// <summary>
    /// Verlet step: carry each particle's velocity (less damping), add the forces, and move it with the object by
    /// its inertia. The part of gravity the rest pose already points along is removed, so a chain hanging
    /// straight in its rest pose doesn't sag further.
    /// </summary>
    private void Integrate(Vector3 objectMove)
    {
        var force = m_Gravity;
        var gravityDirection = m_Gravity.normalized;
        var restGravity = m_Root.TransformDirection(localGravity);
        force -= gravityDirection * Mathf.Max(Vector3.Dot(restGravity, gravityDirection), 0f);
        force = (force + m_Force) * objectScale;

        foreach (var p in particles)
        {
            if (p.ParentIndex < 0)
            {
                p.PrevPosition = p.Position;
                p.Position = p.Transform.position;
                continue;
            }
            var velocity = p.Position - p.PrevPosition;
            var carried = objectMove * p.Inert;
            p.PrevPosition = p.Position + carried;
            p.Position += velocity * (1f - p.Damping) + force + carried;
        }
    }

    private void ApplyConstraints()
    {
        for (int i = 1; i < particles.Count; i++)
        {
            var p = particles[i];
            var parent = particles[p.ParentIndex];
            var restLength = p.Transform != null
                ? (parent.Transform.position - p.Transform.position).magnitude
                : parent.Transform.localToWorldMatrix.MultiplyVector(p.EndOffset).magnitude;

            if (p.Elasticity > 0f || p.Stiffness > 0f)
            {
                // Where the rest pose puts this particle, from where its parent is now
                var parentMatrix = parent.Transform.localToWorldMatrix;
                parentMatrix.SetColumn(3, new Vector4(parent.Position.x, parent.Position.y, parent.Position.z, 1f));
                var restPosition = parentMatrix.MultiplyPoint3x4(p.Transform != null ? p.Transform.localPosition : p.EndOffset);

                p.Position += (restPosition - p.Position) * p.Elasticity;
                if (p.Stiffness > 0f)
                {
                    var toRest = restPosition - p.Position;
                    var distance = toRest.magnitude;
                    var maxDistance = restLength * (1f - p.Stiffness) * 2f;
                    if (distance > maxDistance) p.Position += toRest * ((distance - maxDistance) / distance);
                }
            }

            if (m_Colliders != null)
            {
                var radius = p.Radius * objectScale;
                foreach (var collider in m_Colliders)
                {
                    if (collider != null && collider.enabled) collider.Collide(ref p.Position, radius);
                }
            }

            if (m_FreezeAxis != FreezeAxis.None)
            {
                var normal = m_FreezeAxis switch
                {
                    FreezeAxis.X => parent.Transform.right,
                    FreezeAxis.Y => parent.Transform.up,
                    _ => parent.Transform.forward
                };
                p.Position -= normal * Vector3.Dot(p.Position - parent.Position, normal);
            }

            // Keep the bone length
            var toParent = parent.Position - p.Position;
            var length = toParent.magnitude;
            if (length > 0f) p.Position += toParent * ((length - restLength) / length);
        }
    }

    /// <summary>
    /// A frame with no simulation step: move with the object and keep the bone lengths, so nothing lags behind.
    /// </summary>
    private void FollowWithoutStep(Vector3 objectMove)
    {
        foreach (var p in particles)
        {
            if (p.ParentIndex < 0)
            {
                p.PrevPosition += p.Transform.position - p.Position;
                p.Position = p.Transform.position;
                continue;
            }
            p.PrevPosition += objectMove;
            p.Position += objectMove;
        }
        for (int i = 1; i < particles.Count; i++)
        {
            var p = particles[i];
            var parent = particles[p.ParentIndex];
            var restLength = p.Transform != null
                ? (parent.Transform.position - p.Transform.position).magnitude
                : parent.Transform.localToWorldMatrix.MultiplyVector(p.EndOffset).magnitude;
            var toParent = parent.Position - p.Position;
            var length = toParent.magnitude;
            if (length > 0f) p.Position += toParent * ((length - restLength) / length);
        }
    }

    /// <summary>
    /// Turns each bone towards its simulated child (only bones with a single child, since one rotation can't aim at
    /// several) and moves the bones to their particles.
    /// </summary>
    private void ApplyToTransforms()
    {
        for (int i = 1; i < particles.Count; i++)
        {
            var p = particles[i];
            var parent = particles[p.ParentIndex];
            if (parent.Transform.childCount <= 1)
            {
                var restDirection = parent.Transform.TransformDirection(p.Transform != null ? p.Transform.localPosition : p.EndOffset);
                var simulatedDirection = p.Position - parent.Position;
                if (restDirection.sqrMagnitude > 0f && simulatedDirection.sqrMagnitude > 0f)
                    parent.Transform.rotation = Quaternion.FromToRotation(restDirection, simulatedDirection) * parent.Transform.rotation;
            }
            if (p.Transform != null) p.Transform.position = p.Position;
        }
    }

    private void RestoreRestPose()
    {
        foreach (var p in particles)
        {
            if (p.Transform == null) continue;
            p.Transform.localPosition = p.InitLocalPosition;
            p.Transform.localRotation = p.InitLocalRotation;
        }
    }

    private void ResetParticles()
    {
        RestoreRestPose();
        foreach (var p in particles)
        {
            p.Position = p.PrevPosition = p.Transform != null
                ? p.Transform.position
                : particles[p.ParentIndex].Transform.TransformPoint(p.EndOffset);
        }
        objectPrevPosition = transform.position;
        timeAccumulator = 0f;
    }

    private bool IsDistantDisabled()
    {
        if (!m_DistantDisable) return false;
        var reference = m_ReferenceObject != null ? m_ReferenceObject : Camera.main != null ? Camera.main.transform : null;
        if (reference == null) return false;
        var far = (reference.position - transform.position).sqrMagnitude > Square(m_DistanceToObject);
        if (far != distantDisabled)
        {
            distantDisabled = far;
            if (!far) ResetParticles();
        }
        return far;
    }

    private static float Square(float value) => value * value;
}
